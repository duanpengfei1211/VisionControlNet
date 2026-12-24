using Cognex.VisionPro;
using Common;
using MvCamCtrl.NET;
using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using VisionControlNet.Camera;
using VisionControlNet.Common;

namespace VisionControlNet
{
    /// <summary>
    /// 海康工业相机封装（MvCameraControl.Net 3.4.0.1，.NET Framework 4.8）
    ///
    /// 【工作模式】
    ///   - 单次（软触发）：AcquisitionMode=Continuous + TriggerMode=ON  + TriggerSource=Software
    ///   - 实时（连续）  ：AcquisitionMode=Continuous + TriggerMode=OFF（自由出图）
    ///   两种模式互斥，由 _liveMode 标记，通过 StartLive/StopLive 切换。
    ///
    /// 【线程模型（5 类线程，互不阻塞）】
    ///   1. SDK 取流线程   ：OnImageCallback（只做深拷贝+入队，严禁耗时/UI）
    ///   2. SDK 异常线程   ：OnExceptionCallback（只置状态+抛事件，严禁重连）
    ///   3. 消费线程       ：_consumeTask（从队列取帧 → 按模式路由到 FrameArrived/LiveFrameArrived）
    ///   4. 心跳线程       ：_heartbeatThread（每秒检查取流活性 + 网卡状态）
    ///   5. 调用方线程     ：Open/Close/Trigger/参数设置（_lifecycleLock 串行化）
    ///
    /// 【断线检测（5 级兜底，从快到慢）】
    ///   1) SDK 异常回调 0x8001：拔网线/掉电 立即通知（最及时）
    ///   2) 实时/软触发后 取流超时无帧（心跳线程）
    ///   3) 图像回调空数据/帧信息非法/回调异常 连续失败
    ///   4) TriggerSoftware 命令连续失败
    ///   5) 绑定网卡断开：SN→相机IP→同网段反查本机网卡，轮询 + NetworkChange 事件
    ///   空闲无产品时不判无帧超时，避免误报。
    ///
    /// 【返回码约定】
    ///   0    MV_OK 成功
    ///   -10  正在关闭中
    ///   -11  序列号为空
    ///   -12  未发现设备
    ///   -13  未找到指定 SN 的设备
    ///   -20  等待回调排空超时
    ///   -30  实时模式下不允许软触发
    ///   -99  内部异常（Open/Close/Recover 兜底）
    ///   -100 已在重连中（TryBeginReconnect 失败）
    ///   -101 重连被取消
    ///   -200 已标记掉线（CheckAlive）
    ///   -201 实时取流超时（CheckAlive）
    ///   -202 软触发后超时无帧（CheckAlive）
    ///   -203 绑定网卡异常（CheckAlive）
    ///   其余为海康 SDK 原生错误码。
    ///
    /// 【生命周期】
    ///   new HikCamera → ReadSN → Connect(=Open+StartGrab) → 使用 → Close → Dispose
    ///   断线后由外部（轮询线程）调 RecoverAsync 重连：Close → Open → 恢复曝光增益 → StartGrab
    /// </summary>
    public class HikCamera : BaseCamera, IDisposable
    {
        // ================= 常量 =================
        private const int DefaultDrainTimeoutMs = 3000;   // 关闭/停流时等回调排空超时
        private const int DefaultQueueCapacity = 2;       // 帧队列容量：上一帧 + 最新帧
        private const int GigEHeartbeatTimeoutMs = 4000;  // GigE 心跳超时（SDK 内部）
        private const int HeartbeatIntervalMs = 1000;     // 后台心跳轮询周期
        private const int FailThreshold = 3;              // 连续失败达此值判定异常
        private const int LiveFrameTimeoutMs = 3000;      // 实时模式无帧超时
        private const int TriggerFrameTimeoutMs = 3000;   // 软触发后无帧超时
        private const int NicCheckFailThreshold = 3;      // 网卡连续异常阈值

        // ================= 静态字段 =================
        // .NET Framework 4.8 无 Environment.TickCount64，用静态 Stopwatch 取单调毫秒
        private static readonly Stopwatch _clock = Stopwatch.StartNew();
        private static long NowMs() => _clock.ElapsedMilliseconds;

        // GVSP 像素格式（用 SDK 枚举，避免魔法数字）
        private static readonly uint Mono8PixelType =
            (uint)MyCamera.MvGvspPixelType.PixelType_Gvsp_Mono8;        // 0x01080001
        private static readonly uint Rgb8PackedPixelType =
            (uint)MyCamera.MvGvspPixelType.PixelType_Gvsp_RGB8_Packed;  // 0x02180014

        // 设备异常类型：设备断开（经反射确认 = 0x8001 = 32769）
        private static readonly uint DeviceDisconnectType =
            (uint)MyCamera.MV_EXCEPTION_DEV_DISCONNECT;

        // ================= 实例字段（按用途分组） =================

        // --- 模式与锁 ---
        private int _liveMode;                       // 0=单次软触发，1=实时连续（Volatile 读写）
        private readonly object _lifecycleLock = new object();  // 生命周期锁：串行化 Open/Close/Start/Stop/参数

        // --- SDK 对象 ---
        private MyCamera _camera;                             // 海康相机句柄（Close 后置 null）
        private MyCamera.cbOutputExdelegate _imageCallback;   // 图像回调委托（字段持有防 GC）
        private MyCamera.cbExceptiondelegate _exceptionCallback; // 设备异常回调委托（字段持有防 GC）

        // --- 帧队列与消费 ---
        private BlockingCollection<FrameData> _frameQueue;  // 有界队列：回调入队，消费线程出队
        private CancellationTokenSource _consumeCts;        // 消费线程取消源
        private Task _consumeTask;                          // 消费任务

        // --- 状态标记（跨线程用 Volatile / Interlocked）---
        private int _isOpened;          // 1=已打开
        private int _isGrabbing;        // 1=正在采集
        private int _closeIssued;       // 1=关闭已发起（回调快速退出用）
        private int _disposed;          // 1=已释放
        private int _callbackActive;    // 当前正在执行的图像回调数（关闭时排空）
        private long _droppedFrameCount;// 累计丢帧数

        // --- 心跳与掉线检测 ---
        private CancellationTokenSource _heartbeatCts;  // 心跳线程取消源
        private Thread _heartbeatThread;                // 心跳线程
        private int _frameFailCount;        // 取流/触发 连续无帧失败计数
        private int _callbackFailCount;     // 回调 连续失败计数
        private int _triggerFailCount;      // 软触发命令 连续失败计数
        private int _connectionLostNotified;// 掉线通知幂等标记（Open 时复位）
        private long _lastFrameTicks;       // 最近一次有效帧时间(ms)
        private long _lastTriggerTicks;     // 最近一次软触发时间(ms)
        private int _awaitingTrigger;       // 1=已发触发等待回帧

        // --- 网卡绑定与断链监控 ---
        private bool _networkEventSubscribed;   // 是否已订阅 NetworkChange 事件
        private string _boundNicId;             // 绑定网卡的 Name
        private string _boundNicDescription;    // 绑定网卡的 Description
        private int _nicCheckFailCount;         // 绑定网卡连续异常计数
        private uint _boundCameraIp;            // 绑定时记录的相机 IP（小端 uint32）

        // --- 参数缓存（重连后自动恢复）---
        private bool _isColor;        // 是否彩色
        private float _exposure = -1f;// 缓存的曝光时间
        private float _gain = -1f;    // 缓存的增益
        private bool _hasParamCache;  // 是否有参数缓存

        // --- 单拍同步等待（WaitSingleFrame 用）---
        private ManualResetEventSlim _singleFrameEvent;  // 等待单帧的事件
        private CameraFrameEventArgs _singleFrame;       // 单帧结果（独立拷贝）
        private int _singleFrameResult = -999;           // 单帧结果码

        // ================= 属性 =================
        public int ImageWidth { get; private set; }     // 图像宽（打开时读取）
        public int ImageHeight { get; private set; }    // 图像高（打开时读取）
        public uint CameraPixelFormat { get; private set; } // 当前像素格式（海康枚举值）
        public bool IsOpened => Volatile.Read(ref _isOpened) != 0;
        public bool IsGrabbing => Volatile.Read(ref _isGrabbing) != 0;
        public long DroppedFrameCount => Interlocked.Read(ref _droppedFrameCount);
        public override bool IsLive => Volatile.Read(ref _liveMode) != 0;

        // ================= 构造函数 =================
        /// <summary>构造相机对象。相机句柄在 Open 时才创建，这里只建队列。</summary>
        /// <param name="cameraIndex">相机序号</param>
        /// <param name="cameraName">相机名称（日志/界面显示）</param>
        /// <param name="queueCapacity">帧队列容量，默认 2</param>
        public HikCamera(int cameraIndex, string cameraName, int queueCapacity = DefaultQueueCapacity)
        {
            if (queueCapacity < 1) queueCapacity = 1;
            CameraIndex = cameraIndex;
            CameraName = cameraName;
            _frameQueue = new BlockingCollection<FrameData>(queueCapacity);
        }

        #region 枚举与打开

        /// <summary>枚举所有 GigE + USB 设备。</summary>
        /// <param name="deviceList">返回设备信息列表</param>
        /// <returns>海康错误码，MV_OK 成功</returns>
        public static int EnumDevices(out MyCamera.MV_CC_DEVICE_INFO_LIST deviceList)
        {
            deviceList = new MyCamera.MV_CC_DEVICE_INFO_LIST();
            return MyCamera.MV_CC_EnumDevices_NET(
                MyCamera.MV_GIGE_DEVICE | MyCamera.MV_USB_DEVICE, ref deviceList);
        }

        /// <summary>
        /// 连接相机 = Open + StartGrab。
        /// 成功后处于单次软触发模式，等 TriggerSoftware。
        /// 注意：此方法只用于「开机首次连接」；断线重连请用 RecoverAsync（因为 Open 在已打开时会短路）。
        /// </summary>
        public override int Connect(bool isColor = false)
        {
            _isColor = isColor;
            SetState(CameraConnState.Connecting);

            int ret = Open(isColor);
            if (ret != MyCamera.MV_OK)
            {
                SetState(CameraConnState.Fault);
                LogHelper.Error($"相机[{CameraName}] Open失败, SN={SerialNumber}, err={ret}",
                    module: LogHelper.LogModule.Camera);
                return ret;
            }

            ret = StartGrab();
            if (ret != MyCamera.MV_OK)
            {
                SetState(CameraConnState.Fault);
                LogHelper.Error($"相机[{CameraName}] StartGrab失败, err={ret}",
                    module: LogHelper.LogModule.Camera);
                Close();
                return ret;
            }

            SetState(CameraConnState.Online);
            UpdateHeartbeat();
            LogHelper.Info($"相机[{CameraName}] 连接成功, {ImageWidth}x{ImageHeight}",
                module: LogHelper.LogModule.Camera);
            return MyCamera.MV_OK;
        }

        /// <summary>
        /// 打开相机：枚举 → 建句柄 → 打开 → 配 GigE/USB → 配模式 → 设像素格式 →
        /// 注册图像回调 → 注册设备异常回调(0x8001) → 绑网卡 → 起消费/心跳/网卡监听。
        /// 成功返回 MV_OK；失败返回负错误码并清理临时句柄。
        /// </summary>
        public override int Open(bool isColor = false)
        {
            lock (_lifecycleLock)
            {
                if (_disposed != 0) throw new ObjectDisposedException(nameof(HikCamera));
                if (_closeIssued != 0) return -10;
                if (_isOpened != 0) return MyCamera.MV_OK;   // 幂等：已打开直接返回
                if (string.IsNullOrWhiteSpace(SerialNumber)) return -11;

                MyCamera currentCamera = null;                 // 局部句柄，全部成功后才发布到 _camera
                var deviceList = new MyCamera.MV_CC_DEVICE_INFO_LIST();

                try
                {
                    ResetFrameState();

                    // 1) 枚举设备
                    int ret = MyCamera.MV_CC_EnumDevices_NET(
                        MyCamera.MV_GIGE_DEVICE | MyCamera.MV_USB_DEVICE, ref deviceList);
                    if (ret != MyCamera.MV_OK) return ret;
                    if (deviceList.nDeviceNum < 1) return -12;

                    // 2) 按序列号匹配目标设备
                    MyCamera.MV_CC_DEVICE_INFO? target = null;
                    string wantedSn = SerialNumber.Trim();
                    for (int i = 0; i < deviceList.nDeviceNum; i++)
                    {
                        var dev = (MyCamera.MV_CC_DEVICE_INFO)Marshal.PtrToStructure(
                            deviceList.pDeviceInfo[i], typeof(MyCamera.MV_CC_DEVICE_INFO));
                        if (string.Equals(GetSerialNumber(dev), wantedSn, StringComparison.Ordinal))
                        { target = dev; break; }
                    }
                    if (!target.HasValue) return -13;

                    // 3) 创建句柄 + 打开设备
                    currentCamera = new MyCamera();
                    var deviceInfo = target.Value;
                    ret = currentCamera.MV_CC_CreateDevice_NET(ref deviceInfo);
                    if (ret != MyCamera.MV_OK) return ret;

                    ret = currentCamera.MV_CC_OpenDevice_NET();
                    if (ret != MyCamera.MV_OK)
                    {
                        currentCamera.MV_CC_DestroyDevice_NET();
                        return ret;
                    }

                    uint layer = target.Value.nTLayerType;

                    // 4) GigE：最优包大小 + 心跳超时；USB 跳过
                    if ((layer & MyCamera.MV_GIGE_DEVICE) != 0)
                    {
                        int packetSize = currentCamera.MV_CC_GetOptimalPacketSize_NET();
                        if (packetSize > 0)
                            currentCamera.MV_CC_SetIntValueEx_NET("GevSCPSPacketSize", (long)packetSize);
                        currentCamera.MV_CC_SetIntValue_NET("GevHeartbeatTimeout", GigEHeartbeatTimeoutMs);
                    }

                    // 5) 采集模式：Continuous + Trigger ON + Software（单次软触发）
                    ret = currentCamera.MV_CC_SetEnumValue_NET(
                        "AcquisitionMode",
                        (uint)MyCamera.MV_CAM_ACQUISITION_MODE.MV_ACQ_MODE_CONTINUOUS);
                    if (ret != MyCamera.MV_OK) { SafeCloseAndDestroy(currentCamera); return ret; }

                    ret = currentCamera.MV_CC_SetEnumValue_NET(
                        "TriggerMode",
                        (uint)MyCamera.MV_CAM_TRIGGER_MODE.MV_TRIGGER_MODE_ON);
                    if (ret != MyCamera.MV_OK) { SafeCloseAndDestroy(currentCamera); return ret; }

                    ret = currentCamera.MV_CC_SetEnumValue_NET(
                        "TriggerSource",
                        (uint)MyCamera.MV_CAM_TRIGGER_SOURCE.MV_TRIGGER_SOURCE_SOFTWARE);
                    if (ret != MyCamera.MV_OK) { SafeCloseAndDestroy(currentCamera); return ret; }

                    // 6) 像素格式：彩色 RGB8 / 灰度 Mono8
                    uint targetPixel = isColor ? Rgb8PackedPixelType : Mono8PixelType;
                    ret = currentCamera.MV_CC_SetEnumValue_NET("PixelFormat", targetPixel);
                    if (ret != MyCamera.MV_OK) { SafeCloseAndDestroy(currentCamera); return ret; }

                    ReadImageInfo(currentCamera);

                    // 7) 注册图像回调（委托保存到字段，防 GC）
                    var callback = new MyCamera.cbOutputExdelegate(OnImageCallback);
                    ret = currentCamera.MV_CC_RegisterImageCallBackEx_NET(callback, IntPtr.Zero);
                    if (ret != MyCamera.MV_OK) { SafeCloseAndDestroy(currentCamera); return ret; }

                    // 8) 注册设备异常回调（拔网线/掉电 → 0x8001 立即通知；失败则靠心跳/网卡兜底，不阻断打开）
                    var excCallback = new MyCamera.cbExceptiondelegate(OnExceptionCallback);
                    int excRet = currentCamera.MV_CC_RegisterExceptionCallBack_NET(excCallback, IntPtr.Zero);
                    if (excRet == MyCamera.MV_OK) _exceptionCallback = excCallback;
                    else LogHelper.Warn($"相机[{CameraName}] 注册设备异常回调失败, err={excRet}（靠心跳/网卡兜底）",
                        module: LogHelper.LogModule.Camera);

                    // 9) 全部成功，发布内部对象并复位状态标记
                    _camera = currentCamera;
                    _imageCallback = callback;
                    Volatile.Write(ref _isOpened, 1);
                    Volatile.Write(ref _liveMode, 0);
                    Interlocked.Exchange(ref _awaitingTrigger, 0);
                    Interlocked.Exchange(ref _lastFrameTicks, NowMs());
                    Interlocked.Exchange(ref _lastTriggerTicks, 0);
                    Interlocked.Exchange(ref _frameFailCount, 0);
                    Interlocked.Exchange(ref _callbackFailCount, 0);
                    Interlocked.Exchange(ref _triggerFailCount, 0);
                    Interlocked.Exchange(ref _nicCheckFailCount, 0);
                    Interlocked.Exchange(ref _connectionLostNotified, 0);

                    // 10) 绑网卡（SN→相机IP→本机同网段网卡） + 起后台线程
                    BindCameraNetworkInterface(target.Value);
                    StartConsumeLoop();
                    StartHeartbeat();
                    SubscribeNetworkEvents();

                    SetState(CameraConnState.Online);
                    UpdateHeartbeat();
                    LogHelper.Info($"相机[{CameraName}] Open成功, {ImageWidth}x{ImageHeight}",
                        module: LogHelper.LogModule.Camera);
                    return MyCamera.MV_OK;
                }
                catch (Exception ex)
                {
                    if (currentCamera != null) SafeCloseAndDestroy(currentCamera);
                    ResetFrameState();
                    SetState(CameraConnState.Fault);
                    LogHelper.Error($"相机[{CameraName}] Open异常", ex,
                        module: LogHelper.LogModule.Camera);
                    return -99;
                }
            }
        }

        /// <summary>从设备信息结构体解析序列号，兼容 GigE / USB。</summary>
        private static string GetSerialNumber(MyCamera.MV_CC_DEVICE_INFO device)
        {
            if (device.nTLayerType == MyCamera.MV_GIGE_DEVICE)
            {
                var gige = (MyCamera.MV_GIGE_DEVICE_INFO_EX)MyCamera.ByteToStruct(
                    device.SpecialInfo.stGigEInfo, typeof(MyCamera.MV_GIGE_DEVICE_INFO_EX));
                return gige.chSerialNumber.Trim();
            }
            if (device.nTLayerType == MyCamera.MV_USB_DEVICE)
            {
                var usb = (MyCamera.MV_USB3_DEVICE_INFO_EX)MyCamera.ByteToStruct(
                    device.SpecialInfo.stUsb3VInfo, typeof(MyCamera.MV_USB3_DEVICE_INFO_EX));
                return usb.chSerialNumber.Trim();
            }
            return string.Empty;
        }

        /// <summary>读取图像宽/高/像素格式（仅 Open 时用，不做心跳判据）。</summary>
        private void ReadImageInfo(MyCamera camera)
        {
            var width = new MyCamera.MVCC_INTVALUE();
            var height = new MyCamera.MVCC_INTVALUE();
            var pixel = new MyCamera.MVCC_ENUMVALUE();
            if (camera.MV_CC_GetIntValue_NET("Width", ref width) == MyCamera.MV_OK)
                ImageWidth = (int)width.nCurValue;
            if (camera.MV_CC_GetIntValue_NET("Height", ref height) == MyCamera.MV_OK)
                ImageHeight = (int)height.nCurValue;
            if (camera.MV_CC_GetEnumValue_NET("PixelFormat", ref pixel) == MyCamera.MV_OK)
                CameraPixelFormat = pixel.nCurValue;
        }

        #endregion

        #region 采集控制

        /// <summary>切到实时连续模式：停流 → 清队 → 关触发 → 起流。</summary>
        public override int StartLive(int drainTimeoutMs = DefaultDrainTimeoutMs)
        {
            lock (_lifecycleLock)
            {
                if (!IsReady()) return -1;
                if (Volatile.Read(ref _liveMode) != 0) return MyCamera.MV_OK;   // 已是实时

                int ret = StopGrabbingInternal(drainTimeoutMs);
                if (ret != MyCamera.MV_OK) return ret;

                ClearFrameQueue();
                Interlocked.Exchange(ref _awaitingTrigger, 0);

                ret = _camera.MV_CC_SetEnumValue_NET(
                    "AcquisitionMode",
                    (uint)MyCamera.MV_CAM_ACQUISITION_MODE.MV_ACQ_MODE_CONTINUOUS);
                if (ret != MyCamera.MV_OK) return ret;

                ret = _camera.MV_CC_SetEnumValue_NET(
                    "TriggerMode",
                    (uint)MyCamera.MV_CAM_TRIGGER_MODE.MV_TRIGGER_MODE_OFF);   // 关触发=自由出图
                if (ret != MyCamera.MV_OK) return ret;

                ret = _camera.MV_CC_StartGrabbing_NET();
                if (ret == MyCamera.MV_OK)
                {
                    Volatile.Write(ref _isGrabbing, 1);
                    Volatile.Write(ref _liveMode, 1);
                    Interlocked.Exchange(ref _lastFrameTicks, NowMs());
                    Interlocked.Exchange(ref _frameFailCount, 0);
                }
                return ret;
            }
        }

        /// <summary>停止实时，切回单次软触发：停流 → 清队 → 开触发+Software → 起流。</summary>
        public override int StopLive(int drainTimeoutMs = DefaultDrainTimeoutMs)
        {
            lock (_lifecycleLock)
            {
                if (!IsReady()) return -1;
                if (Volatile.Read(ref _liveMode) == 0) return MyCamera.MV_OK;   // 已是单次

                int ret = StopGrabbingInternal(drainTimeoutMs);
                if (ret != MyCamera.MV_OK) return ret;

                ClearFrameQueue();
                Volatile.Write(ref _liveMode, 0);
                Interlocked.Exchange(ref _awaitingTrigger, 0);

                ret = _camera.MV_CC_SetEnumValue_NET(
                    "AcquisitionMode",
                    (uint)MyCamera.MV_CAM_ACQUISITION_MODE.MV_ACQ_MODE_CONTINUOUS);
                if (ret == MyCamera.MV_OK)
                    ret = _camera.MV_CC_SetEnumValue_NET(
                        "TriggerMode",
                        (uint)MyCamera.MV_CAM_TRIGGER_MODE.MV_TRIGGER_MODE_ON);
                if (ret == MyCamera.MV_OK)
                    ret = _camera.MV_CC_SetEnumValue_NET(
                        "TriggerSource",
                        (uint)MyCamera.MV_CAM_TRIGGER_SOURCE.MV_TRIGGER_SOURCE_SOFTWARE);

                int grabRet = _camera.MV_CC_StartGrabbing_NET();
                if (grabRet == MyCamera.MV_OK)
                {
                    Volatile.Write(ref _isGrabbing, 1);
                    Interlocked.Exchange(ref _lastFrameTicks, NowMs());
                    Interlocked.Exchange(ref _frameFailCount, 0);
                }
                return ret != MyCamera.MV_OK ? ret : grabRet;
            }
        }

        /// <summary>开始采集（软触发模式下等待触发）。可重复调用。</summary>
        public override int StartGrab()
        {
            lock (_lifecycleLock)
            {
                if (!IsReady()) return -1;
                if (IsGrabbing) return MyCamera.MV_OK;
                int ret = _camera.MV_CC_StartGrabbing_NET();
                if (ret == MyCamera.MV_OK)
                {
                    Volatile.Write(ref _isGrabbing, 1);
                    Interlocked.Exchange(ref _lastFrameTicks, NowMs());
                    Interlocked.Exchange(ref _frameFailCount, 0);
                }
                return ret;
            }
        }

        /// <summary>停止采集（不关设备，不切模式）。</summary>
        public override int StopGrab(int drainTimeoutMs = DefaultDrainTimeoutMs)
        {
            lock (_lifecycleLock)
            {
                if (Volatile.Read(ref _isOpened) == 0) return -1;
                int ret = StopGrabbingInternal(drainTimeoutMs);
                Interlocked.Exchange(ref _awaitingTrigger, 0);
                return ret;
            }
        }

        /// <summary>软件触发一次。仅单次模式可用；实时模式返回 -30。</summary>
        public override int TriggerSoftware()
        {
            lock (_lifecycleLock)
            {
                if (!IsReady() || !IsGrabbing) return -1;
                if (Volatile.Read(ref _liveMode) != 0) return -30;

                int ret = _camera.MV_CC_SetCommandValue_NET("TriggerSoftware");
                if (ret == MyCamera.MV_OK)
                {
                    Interlocked.Exchange(ref _lastTriggerTicks, NowMs());
                    Interlocked.Exchange(ref _triggerFailCount, 0);
                    Volatile.Write(ref _awaitingTrigger, 1);   // 标记等待回帧
                    Interlocked.Exchange(ref _frameFailCount, 0);
                }
                else if (Interlocked.Increment(ref _triggerFailCount) >= FailThreshold)
                {
                    Interlocked.Exchange(ref _triggerFailCount, 0);
                    NotifyLostOnce($"软触发命令连续失败, err={ret}");
                }
                return ret;
            }
        }

        /// <summary>
        /// 同步等待单帧（禁止在 UI 线程调用，会阻塞）。
        /// 流程：清残留帧 → 设等待事件 → TriggerSoftware → 等帧 → 返回独立拷贝。
        /// </summary>
        public int WaitSingleFrame(int timeoutMs, out CameraFrameEventArgs frame)
        {
            frame = null;
            if (Volatile.Read(ref _liveMode) != 0) return -30;   // 实时模式不支持同步单帧

            var waitEvent = new ManualResetEventSlim(false);
            lock (_lifecycleLock)
            {
                ClearFrameQueue();          // 清上一次残留帧，避免拿到旧帧
                _singleFrameEvent = waitEvent;
                _singleFrame = null;
                _singleFrameResult = -999;
            }

            int triggerRet = TriggerSoftware();
            if (triggerRet != MyCamera.MV_OK)
            {
                lock (_lifecycleLock)
                {
                    if (ReferenceEquals(_singleFrameEvent, waitEvent)) _singleFrameEvent = null;
                }
                Volatile.Write(ref _awaitingTrigger, 0);
                waitEvent.Dispose();
                return triggerRet;
            }

            bool signaled = waitEvent.Wait(timeoutMs);
            if (!signaled)
            {
                lock (_lifecycleLock)
                {
                    if (ReferenceEquals(_singleFrameEvent, waitEvent)) _singleFrameEvent = null;
                }
                Volatile.Write(ref _awaitingTrigger, 0);
                waitEvent.Dispose();
                return -200;   // 超时
            }

            lock (_lifecycleLock)
            {
                frame = _singleFrame;   // 已是独立拷贝，调用方拥有
                int result = _singleFrameResult;
                if (ReferenceEquals(_singleFrameEvent, waitEvent)) _singleFrameEvent = null;
                waitEvent.Dispose();
                return result;
            }
        }

        /// <summary>停流 + 等回调排空（模式切换/停止采集共用）。</summary>
        private int StopGrabbingInternal(int drainTimeoutMs)
        {
            int ret = MyCamera.MV_OK;
            if (Volatile.Read(ref _isGrabbing) != 0 && _camera != null)
            {
                ret = _camera.MV_CC_StopGrabbing_NET();
                Volatile.Write(ref _isGrabbing, 0);
            }
            if (!WaitForCallbacksDrained(drainTimeoutMs)) return -20;
            return ret;
        }

        #endregion

        #region 回调与帧消费

        /// <summary>
        /// 图像回调（SDK 取流线程）：只做「深拷贝 + 入队」，不转换、不弹 UI。
        /// 有效帧到达时刷新活性标记（_lastFrameTicks）并清等待触发标记。
        /// </summary>
        private void OnImageCallback(IntPtr pData, ref MyCamera.MV_FRAME_OUT_INFO_EX frameInfo, IntPtr pUser)
        {
            if (Volatile.Read(ref _closeIssued) != 0 || Volatile.Read(ref _disposed) != 0) return;
            Interlocked.Increment(ref _callbackActive);   // 活跃回调计数（关闭时排空用）

            try
            {
                if (Volatile.Read(ref _closeIssued) != 0 ||
                    Volatile.Read(ref _disposed) != 0 ||
                    pData == IntPtr.Zero)
                {
                    if (Interlocked.Increment(ref _callbackFailCount) >= FailThreshold)
                    {
                        Interlocked.Exchange(ref _callbackFailCount, 0);
                        NotifyLostOnce("图像回调数据为空，连续失败");
                    }
                    return;
                }

                int len = (int)frameInfo.nFrameLen;
                int w = frameInfo.nWidth;
                int h = frameInfo.nHeight;
                if (len <= 0 || w <= 0 || h <= 0)
                {
                    if (Interlocked.Increment(ref _callbackFailCount) >= FailThreshold)
                    {
                        Interlocked.Exchange(ref _callbackFailCount, 0);
                        NotifyLostOnce("帧信息非法，连续失败");
                    }
                    return;
                }

                // 从数组池租借缓冲，深拷贝（回调返回后 SDK 缓冲会被复用）
                byte[] buffer = ArrayPool<byte>.Shared.Rent(len);
                try
                {
                    Marshal.Copy(pData, buffer, 0, len);
                    EnqueueLatest(new FrameData
                    {
                        Data = buffer,
                        Length = len,
                        Width = w,
                        Height = h,
                        PixelType = (uint)frameInfo.enPixelType
                    });

                    // 有效帧到达：刷新取流活性，清等待触发与失败计数
                    Interlocked.Exchange(ref _lastFrameTicks, NowMs());
                    Interlocked.Exchange(ref _frameFailCount, 0);
                    Interlocked.Exchange(ref _callbackFailCount, 0);
                    Volatile.Write(ref _awaitingTrigger, 0);
                    UpdateHeartbeat();
                }
                catch
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                    throw;
                }
            }
            catch (Exception ex)
            {
                if (Interlocked.Increment(ref _callbackFailCount) >= FailThreshold)
                {
                    Interlocked.Exchange(ref _callbackFailCount, 0);
                    NotifyLostOnce($"图像回调异常：{ex.Message}");
                }
            }
            finally
            {
                Interlocked.Decrement(ref _callbackActive);
            }
        }

        /// <summary>
        /// 设备异常回调（SDK 线程）：拔网线/掉电时 nMsgType = 0x8001。
        /// 只做「置离线 + 抛事件」，严禁在此线程执行重连/关闭等重操作。
        /// </summary>
        private void OnExceptionCallback(uint nMsgType, IntPtr pUser)
        {
            if (nMsgType == DeviceDisconnectType)
            {
                NotifyLostOnce($"设备异常断开 (0x{nMsgType:X4})");
            }
            else
            {
                LogHelper.Warn($"相机[{CameraName}] 设备异常回调, type=0x{nMsgType:X4}",
                    module: LogHelper.LogModule.Camera);
            }
        }

        /// <summary>帧入队；队列满时丢最旧、放最新，保证拿到最新帧。</summary>
        private void EnqueueLatest(FrameData frame)
        {
            try
            {
                var queue = _frameQueue;
                if (queue == null) { ReturnBuffer(frame); return; }

                while (!queue.TryAdd(frame, 0))
                {
                    if (queue.TryTake(out var old))
                    {
                        ReturnBuffer(old);
                        Interlocked.Increment(ref _droppedFrameCount);
                    }
                    else
                    {
                        // 极端竞争仍失败：丢弃新帧，避免死循环
                        ReturnBuffer(frame);
                        Interlocked.Increment(ref _droppedFrameCount);
                        return;
                    }
                }
            }
            catch (ObjectDisposedException)
            {
                ReturnBuffer(frame);
            }
        }

        /// <summary>
        /// 启动帧消费线程（每台相机一个）：
        /// 从队列取帧 → 按 _liveMode 路由：
        ///   - 实时：OnLiveFrame → LiveFrameArrived 事件
        ///   - 单次：先喂给同步等待方(_singleFrameEvent)，再 OnFrameArrived → FrameArrived 事件
        /// </summary>
        private void StartConsumeLoop()
        {
            var queue = new BlockingCollection<FrameData>(DefaultQueueCapacity);
            _frameQueue = queue;
            _consumeCts = new CancellationTokenSource();
            var token = _consumeCts.Token;

            _consumeTask = Task.Run(() =>
            {
                try
                {
                    foreach (var frame in queue.GetConsumingEnumerable(token))
                    {
                        try
                        {
                            var args = new CameraFrameEventArgs(
                                frame.Data, frame.Length, frame.Width, frame.Height, frame.PixelType);

                            if (Volatile.Read(ref _liveMode) != 0)
                            {
                                OnLiveFrame(args);   // 实时：直接抛 LiveFrameArrived
                            }
                            else
                            {
                                // 单次：若有同步等待方，深拷贝一份给它（避免 ReturnBuffer 后 data 被复用）
                                lock (_lifecycleLock)
                                {
                                    var wait = _singleFrameEvent;
                                    if (wait != null)
                                    {
                                        byte[] copy = new byte[frame.Length];
                                        Buffer.BlockCopy(frame.Data, 0, copy, 0, frame.Length);
                                        _singleFrame = new CameraFrameEventArgs(
                                            copy, frame.Length, frame.Width, frame.Height, frame.PixelType);
                                        _singleFrameResult = MyCamera.MV_OK;
                                        wait.Set();
                                    }
                                }
                                OnFrameArrived(args);   // 再抛 FrameArrived
                            }
                        }
                        catch (Exception ex)
                        {
                            LogHelper.Error($"相机[{CameraName}] 帧处理异常", ex,
                                module: LogHelper.LogModule.Camera);
                        }
                        finally
                        {
                            ReturnBuffer(frame);   // 用完归还数组池
                        }
                    }
                }
                catch (OperationCanceledException) { }
                catch (ObjectDisposedException) { }
            }, token);
        }

        /// <summary>停止消费线程。</summary>
        private void StopConsumeLoop(int timeoutMs = 1000)
        {
            try
            {
                _consumeCts?.Cancel();
                try { _consumeTask?.Wait(timeoutMs); } catch { }
                _consumeCts?.Dispose();
            }
            catch { }
            finally
            {
                _consumeCts = null;
                _consumeTask = null;
            }
        }

        /// <summary>归还帧缓冲到数组池，并置空防止二次归还。</summary>
        private static void ReturnBuffer(FrameData frame)
        {
            if (frame?.Data != null)
            {
                ArrayPool<byte>.Shared.Return(frame.Data);
                frame.Data = null;
            }
        }

        /// <summary>等待所有正在执行的回调退出（带超时）。</summary>
        private bool WaitForCallbacksDrained(int timeoutMs)
        {
            int waited = 0;
            while (Volatile.Read(ref _callbackActive) > 0)
            {
                if (waited >= timeoutMs) return false;
                Thread.Sleep(1);
                waited++;
            }
            return true;
        }

        /// <summary>清空帧队列并归还所有缓冲。</summary>
        private void ClearFrameQueue()
        {
            var queue = _frameQueue;
            if (queue == null) return;
            while (queue.TryTake(out var frame)) ReturnBuffer(frame);
        }

        /// <summary>重置帧状态：丢帧计数清零 + 清队列。</summary>
        private void ResetFrameState()
        {
            Interlocked.Exchange(ref _droppedFrameCount, 0);
            ClearFrameQueue();
        }

        #endregion

        #region 后台心跳与掉线检测

        private void StartHeartbeat()
        {
            if (_heartbeatCts != null) return;
            _heartbeatCts = new CancellationTokenSource();
            var token = _heartbeatCts.Token;
            _heartbeatThread = new Thread(() => HeartbeatLoop(token))
            {
                IsBackground = true,
                Name = $"HikHeartbeat-{CameraName}"
            };
            _heartbeatThread.Start();
        }

        private void StopHeartbeat(int timeoutMs = 1500)
        {
            try
            {
                _heartbeatCts?.Cancel();
                try { _heartbeatThread?.Join(timeoutMs); } catch { }
                _heartbeatCts?.Dispose();
            }
            catch { }
            finally
            {
                _heartbeatCts = null;
                _heartbeatThread = null;
            }
        }

        /// <summary>
        /// 心跳循环（每秒）：
        /// 1) 条件取流超时判定：实时无帧 / 软触发后无帧（空闲无产品不误判）
        /// 2) 绑定网卡状态轮询（弥补 NetworkChange 事件漏报）
        /// </summary>
        private void HeartbeatLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested &&
                   Volatile.Read(ref _isOpened) != 0 &&
                   Volatile.Read(ref _closeIssued) == 0)
            {
                try
                {
                    long now = NowMs();
                    bool live = Volatile.Read(ref _liveMode) != 0;
                    bool awaiting = Volatile.Read(ref _awaitingTrigger) != 0;
                    long lastFrame = Interlocked.Read(ref _lastFrameTicks);
                    long lastTrigger = Interlocked.Read(ref _lastTriggerTicks);

                    if (live)
                    {
                        // 实时：长时间无帧 → 连续 3 次判掉线
                        if (lastFrame > 0 && (now - lastFrame) > LiveFrameTimeoutMs)
                        {
                            if (Interlocked.Increment(ref _frameFailCount) >= FailThreshold)
                            {
                                Interlocked.Exchange(ref _frameFailCount, 0);
                                NotifyLostOnce("实时取流超时，长时间无图像帧");
                            }
                        }
                        else Interlocked.Exchange(ref _frameFailCount, 0);
                    }
                    else if (awaiting)
                    {
                        // 单次：已触发但长时间无回帧 → 连续 3 次判掉线
                        if (lastTrigger > 0 && (now - lastTrigger) > TriggerFrameTimeoutMs)
                        {
                            if (Interlocked.Increment(ref _frameFailCount) >= FailThreshold)
                            {
                                Interlocked.Exchange(ref _frameFailCount, 0);
                                NotifyLostOnce("软触发后长时间未返回图像帧");
                            }
                        }
                    }
                    else Interlocked.Exchange(ref _frameFailCount, 0);   // 空闲等待：清零不误判

                    CheckBoundNicAlive("心跳轮询");
                }
                catch (Exception ex)
                {
                    LogHelper.Warn($"相机[{CameraName}] 心跳线程异常：{ex.Message}",
                        module: LogHelper.LogModule.Camera);
                }
                token.WaitHandle.WaitOne(HeartbeatIntervalMs);
            }
        }

        /// <summary>幂等的掉线通知：同一次掉线只通知一次（Open 时复位）。</summary>
        private void NotifyLostOnce(string reason)
        {
            if (Interlocked.Exchange(ref _connectionLostNotified, 1) == 0)
            {
                NotifyConnectionLost(reason);
            }
        }

        /// <summary>
        /// 主动探活接口（供外部轮询线程调用）：
        /// 返回 MV_OK 健康；-200 已标记掉线 / -201 实时无帧 / -202 触发无帧 / -203 网卡异常 / -1 未打开。
        /// </summary>
        public override int CheckAlive()
        {
            if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _isOpened) == 0) return -1;
            if (Volatile.Read(ref _connectionLostNotified) != 0) return -200;

            bool live = Volatile.Read(ref _liveMode) != 0;
            bool awaiting = Volatile.Read(ref _awaitingTrigger) != 0;
            long now = NowMs();
            long lastFrame = Interlocked.Read(ref _lastFrameTicks);
            long lastTrigger = Interlocked.Read(ref _lastTriggerTicks);

            if (live && lastFrame > 0 && (now - lastFrame) > LiveFrameTimeoutMs) return -201;
            if (!live && awaiting && lastTrigger > 0 && (now - lastTrigger) > TriggerFrameTimeoutMs) return -202;
            if (!string.IsNullOrEmpty(_boundNicId) && !IsBoundNicUp()) return -203;

            UpdateHeartbeat();
            return MyCamera.MV_OK;
        }

        #endregion

        #region 网卡绑定与断链监控

        /// <summary>
        /// 绑定网卡：优先 ini [CamNic] 配置；否则 GigE 用「相机IP & 本机掩码」匹配同网段网卡；
        /// USB 相机或不匹配则不绑，靠取流活性判掉线。
        /// </summary>
        private void BindCameraNetworkInterface(MyCamera.MV_CC_DEVICE_INFO device)
        {
            _boundNicId = null;
            _boundNicDescription = null;
            _boundCameraIp = 0;

            try
            {
                string iniPath = Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory, "CameraFile", "Camera.ini");
                string cfgNic = IniFile.GetINI("CamNic", CameraName, "", iniPath);
                if (string.IsNullOrWhiteSpace(cfgNic) && !string.IsNullOrWhiteSpace(SerialNumber))
                    cfgNic = IniFile.GetINI("CamNic", SerialNumber.Trim(), "", iniPath);

                // 1) 配置优先
                if (!string.IsNullOrWhiteSpace(cfgNic))
                {
                    foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                    {
                        if (string.Equals(nic.Name, cfgNic, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(nic.Description, cfgNic, StringComparison.OrdinalIgnoreCase))
                        {
                            _boundNicId = nic.Name;
                            _boundNicDescription = nic.Description;
                            return;
                        }
                    }
                }

                // 2) GigE：IP 网段匹配
                if ((device.nTLayerType & MyCamera.MV_GIGE_DEVICE) != 0)
                {
                    var gige = (MyCamera.MV_GIGE_DEVICE_INFO_EX)MyCamera.ByteToStruct(
                        device.SpecialInfo.stGigEInfo, typeof(MyCamera.MV_GIGE_DEVICE_INFO_EX));
                    uint camIp = gige.nCurrentIp;
                    _boundCameraIp = camIp;

                    if (camIp != 0)
                    {
                        byte[] cb = new byte[4]
                        {
                            (byte)(camIp & 0xFF), (byte)((camIp >> 8) & 0xFF),
                            (byte)((camIp >> 16) & 0xFF), (byte)((camIp >> 24) & 0xFF)
                        };

                        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                        {
                            if (nic.OperationalStatus != OperationalStatus.Up) continue;
                            if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                                nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                            foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                            {
                                if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                                byte[] nb = ua.Address.GetAddressBytes();
                                byte[] mb = ua.IPv4Mask.GetAddressBytes();

                                bool same = true;
                                for (int i = 0; i < 4; i++)
                                {
                                    if ((nb[i] & mb[i]) != (cb[i] & mb[i])) { same = false; break; }
                                }
                                if (same)
                                {
                                    _boundNicId = nic.Name;
                                    _boundNicDescription = nic.Description;
                                    return;
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogHelper.Warn($"相机[{CameraName}] 绑定网卡异常：{ex.Message}",
                    module: LogHelper.LogModule.Camera);
            }
        }

        /// <summary>绑定网卡当前是否 Up（未绑网卡视为 Up）。</summary>
        private bool IsBoundNicUp()
        {
            if (string.IsNullOrEmpty(_boundNicId)) return true;
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (string.Equals(nic.Name, _boundNicId, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(nic.Description, _boundNicDescription, StringComparison.OrdinalIgnoreCase))
                        return nic.OperationalStatus == OperationalStatus.Up;
                }
                return false;   // 网卡消失
            }
            catch { return true; }   // 查询异常不误判
        }

        /// <summary>检查绑定网卡存活；连续异常达阈值判掉线。</summary>
        private void CheckBoundNicAlive(string reason)
        {
            if (Volatile.Read(ref _isOpened) == 0) return;
            if (string.IsNullOrEmpty(_boundNicId)) return;

            try
            {
                NetworkInterface bound = null;
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (string.Equals(nic.Name, _boundNicId, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(nic.Description, _boundNicDescription, StringComparison.OrdinalIgnoreCase))
                    { bound = nic; break; }
                }

                if (bound == null)
                {
                    if (Interlocked.Increment(ref _nicCheckFailCount) >= NicCheckFailThreshold)
                    {
                        Interlocked.Exchange(ref _nicCheckFailCount, 0);
                        NotifyLostOnce($"{reason}：绑定网卡[{_boundNicDescription}]已消失");
                    }
                }
                else if (bound.OperationalStatus != OperationalStatus.Up)
                {
                    if (Interlocked.Increment(ref _nicCheckFailCount) >= NicCheckFailThreshold)
                    {
                        Interlocked.Exchange(ref _nicCheckFailCount, 0);
                        NotifyLostOnce($"{reason}：绑定网卡[{_boundNicDescription}]状态={bound.OperationalStatus}");
                    }
                }
                else Interlocked.Exchange(ref _nicCheckFailCount, 0);
            }
            catch (Exception ex)
            {
                LogHelper.Warn($"相机[{CameraName}] 检查绑定网卡异常：{ex.Message}",
                    module: LogHelper.LogModule.Camera);
            }
        }

        private void SubscribeNetworkEvents()
        {
            if (_networkEventSubscribed) return;
            try
            {
                NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
                NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
                _networkEventSubscribed = true;
            }
            catch (Exception ex)
            {
                LogHelper.Warn($"相机[{CameraName}] 订阅网卡事件失败：{ex.Message}",
                    module: LogHelper.LogModule.Camera);
            }
        }

        private void UnsubscribeNetworkEvents()
        {
            if (!_networkEventSubscribed) return;
            try
            {
                NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
                NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
            }
            catch { }
            _networkEventSubscribed = false;
        }

        /// <summary>系统网络可用性变化（后台线程）。</summary>
        private void OnNetworkAvailabilityChanged(object sender, NetworkAvailabilityEventArgs e)
        {
            if (Volatile.Read(ref _isOpened) == 0) return;
            if (!string.IsNullOrEmpty(_boundNicId)) CheckBoundNicAlive("网络可用性变更");
            else if (!e.IsAvailable) NotifyLostOnce("系统网络不可用（未绑定网卡）");
        }

        /// <summary>网卡地址变化（后台线程）。</summary>
        private void OnNetworkAddressChanged(object sender, EventArgs e)
        {
            CheckBoundNicAlive("网卡地址变更");
        }

        #endregion

        #region 参数设置

        /// <summary>设置曝光（微秒），先关自动曝光。成功则缓存供重连恢复。</summary>
        public override int SetExposureTime(float exposureTime)
        {
            lock (_lifecycleLock)
            {
                if (!IsReady()) return -1;
                int ret = _camera.MV_CC_SetEnumValue_NET(
                    "ExposureAuto",
                    (uint)MyCamera.MV_CAM_EXPOSURE_AUTO_MODE.MV_EXPOSURE_AUTO_MODE_OFF);
                if (ret != MyCamera.MV_OK) return ret;
                ret = _camera.MV_CC_SetFloatValue_NET("ExposureTime", exposureTime);
                if (ret == MyCamera.MV_OK)
                {
                    _exposure = exposureTime;
                    _hasParamCache = true;
                }
                return ret;
            }
        }

        /// <summary>设置增益（dB），先关自动增益。成功则缓存供重连恢复。</summary>
        public override int SetGain(float gain)
        {
            lock (_lifecycleLock)
            {
                if (!IsReady()) return -1;
                int ret = _camera.MV_CC_SetEnumValue_NET(
                    "GainAuto",
                    (uint)MyCamera.MV_CAM_GAIN_MODE.MV_GAIN_MODE_OFF);
                if (ret != MyCamera.MV_OK) return ret;
                ret = _camera.MV_CC_SetFloatValue_NET("Gain", gain);
                if (ret == MyCamera.MV_OK)
                {
                    _gain = gain;
                    _hasParamCache = true;
                }
                return ret;
            }
        }

        /// <summary>设置像素格式，成功后刷新宽高/格式缓存。</summary>
        public int SetPixelFormat(uint pixelFormat)
        {
            lock (_lifecycleLock)
            {
                if (!IsReady()) return -1;
                int ret = _camera.MV_CC_SetEnumValue_NET("PixelFormat", pixelFormat);
                if (ret == MyCamera.MV_OK) ReadImageInfo(_camera);
                return ret;
            }
        }

        /// <summary>读取曝光时间（微秒），失败返回 -1f。</summary>
        public override float GetExposureTime()
        {
            lock (_lifecycleLock)
            {
                if (!IsReady()) return -1f;
                var st = new MyCamera.MVCC_FLOATVALUE();
                return _camera.MV_CC_GetFloatValue_NET("ExposureTime", ref st) == MyCamera.MV_OK
                    ? st.fCurValue : -1f;
            }
        }

        /// <summary>读取增益（dB），失败返回 -1f。</summary>
        public override float GetGain()
        {
            lock (_lifecycleLock)
            {
                if (!IsReady()) return -1f;
                var st = new MyCamera.MVCC_FLOATVALUE();
                return _camera.MV_CC_GetFloatValue_NET("Gain", ref st) == MyCamera.MV_OK
                    ? st.fCurValue : -1f;
            }
        }

        /// <summary>保存参数到相机 UserSet1 并设为默认启动集。</summary>
        public override bool SaveCameraConfig()
        {
            lock (_lifecycleLock)
            {
                if (!IsReady()) return false;
                if (_camera.MV_CC_SetEnumValue_NET("UserSetSelector", 1) != MyCamera.MV_OK) return false;
                if (_camera.MV_CC_SetEnumValue_NET("UserSetDefault", 1) != MyCamera.MV_OK) return false;
                return _camera.MV_CC_SetCommandValue_NET("UserSetSave") == MyCamera.MV_OK;
            }
        }

        #endregion

        #region 图像转换

        /// <summary>Mono8 字节 → CogImage8Grey（VisionPro 灰度图）。</summary>
        public static CogImage8Grey ToCogImage8Grey(byte[] mono8, int width, int height)
        {
            using (var bmp = Mono8ToBitmap(mono8, width, height, width * height))
                return new CogImage8Grey(bmp);
        }

        /// <summary>RGB8 字节 → CogImage24PlanarColor（VisionPro 彩色图）。</summary>
        public static CogImage24PlanarColor ToCogImage24PlanarColor(byte[] rgb8, int width, int height)
        {
            using (var bmp = Rgb8ToBitmap(rgb8, width, height, width * height * 3))
                return new CogImage24PlanarColor(bmp);
        }

        /// <summary>字节 → Bitmap（按像素格式自动分派 Mono8/RGB8）。</summary>
        public static Bitmap ToBitmap(byte[] data, int width, int height, uint pixelType)
        {
            if (pixelType == Mono8PixelType) return Mono8ToBitmap(data, width, height, width * height);
            if (pixelType == Rgb8PackedPixelType) return Rgb8ToBitmap(data, width, height, width * height * 3);
            return null;
        }

        /// <summary>Mono8 字节 → 8bpp 灰度 Bitmap（自动设灰度调色板，兼容行对齐）。</summary>
        public static Bitmap Mono8ToBitmap(byte[] data, int width, int height, int dataLen)
        {
            var bmp = new Bitmap(width, height, PixelFormat.Format8bppIndexed);
            var palette = bmp.Palette;
            for (int i = 0; i < 256; i++) palette.Entries[i] = Color.FromArgb(i, i, i);
            bmp.Palette = palette;

            var bd = bmp.LockBits(new Rectangle(0, 0, width, height),
                ImageLockMode.WriteOnly, PixelFormat.Format8bppIndexed);
            try
            {
                int srcStride = height > 0 ? dataLen / height : width;
                int copyLen = Math.Min(width, srcStride);
                for (int y = 0; y < height; y++)
                    Marshal.Copy(data, y * srcStride, bd.Scan0 + y * bd.Stride, copyLen);
            }
            finally { bmp.UnlockBits(bd); }
            return bmp;
        }

        /// <summary>RGB8 Packed（R,G,B）→ 24bpp Bitmap（GDI 是 B,G,R，需交换）。</summary>
        private static Bitmap Rgb8ToBitmap(byte[] data, int width, int height, int dataLen)
        {
            var bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            var bd = bmp.LockBits(new Rectangle(0, 0, width, height),
                ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try
            {
                int srcStride = height > 0 ? dataLen / height : width * 3;
                byte[] row = new byte[width * 3];
                for (int y = 0; y < height; y++)
                {
                    int src = y * srcStride;
                    for (int x = 0; x < width; x++)
                    {
                        row[x * 3 + 0] = data[src + x * 3 + 2];   // B
                        row[x * 3 + 1] = data[src + x * 3 + 1];   // G
                        row[x * 3 + 2] = data[src + x * 3 + 0];   // R
                    }
                    Marshal.Copy(row, 0, bd.Scan0 + y * bd.Stride, width * 3);
                }
            }
            finally { bmp.UnlockBits(bd); }
            return bmp;
        }

        #endregion

        #region 关闭与恢复

        /// <summary>
        /// 关闭相机（逆序）：停心跳 → 退网卡事件 → 停流 → 排空回调 → 注销图像/异常回调 → 关设备 → 销毁句柄 → 停消费 → 清队列。
        /// 幂等：未打开直接返回 MV_OK。
        /// </summary>
        public int Close(int drainTimeoutMs = DefaultDrainTimeoutMs)
        {
            Interlocked.Exchange(ref _closeIssued, 1);
            StopHeartbeat();
            UnsubscribeNetworkEvents();

            lock (_lifecycleLock)
            {
                if (Volatile.Read(ref _isOpened) == 0 && _camera == null)
                {
                    Interlocked.Exchange(ref _closeIssued, 0);
                    return MyCamera.MV_OK;
                }

                int result = MyCamera.MV_OK;
                try
                {
                    if (Volatile.Read(ref _isOpened) != 0 && _camera != null)
                    {
                        if (Volatile.Read(ref _isGrabbing) != 0)
                        {
                            result = _camera.MV_CC_StopGrabbing_NET();
                            Volatile.Write(ref _isGrabbing, 0);
                        }

                        if (!WaitForCallbacksDrained(drainTimeoutMs))
                            result = -20;

                        try { _camera.MV_CC_RegisterImageCallBackEx_NET(null, IntPtr.Zero); } catch { }
                        try { _camera.MV_CC_RegisterExceptionCallBack_NET(null, IntPtr.Zero); } catch { }

                        int closeRet = _camera.MV_CC_CloseDevice_NET();
                        if (result == MyCamera.MV_OK) result = closeRet;
                        int destroyRet = _camera.MV_CC_DestroyDevice_NET();
                        if (result == MyCamera.MV_OK) result = destroyRet;
                    }

                    Volatile.Write(ref _isOpened, 0);
                    Volatile.Write(ref _liveMode, 0);
                    Interlocked.Exchange(ref _awaitingTrigger, 0);
                    _imageCallback = null;
                    _exceptionCallback = null;
                    _camera = null;

                    _boundNicId = null;
                    _boundNicDescription = null;
                    _boundCameraIp = 0;
                    Interlocked.Exchange(ref _nicCheckFailCount, 0);

                    StopConsumeLoop();
                    ClearFrameQueue();

                    // 唤醒正在等待单帧的线程（返回 -201 表示已关闭）
                    if (_singleFrameEvent != null)
                    {
                        _singleFrameResult = -201;
                        _singleFrameEvent.Set();
                    }

                    SetState(CameraConnState.Offline);
                    LogHelper.Info($"相机[{CameraName}] 已关闭, result={result}",
                        module: LogHelper.LogModule.Camera);
                    return result;
                }
                catch (Exception ex)
                {
                    SetState(CameraConnState.Fault);
                    return -99;
                }
                finally
                {
                    Interlocked.Exchange(ref _closeIssued, 0);
                }
            }
        }

        /// <summary>
        /// 安全重连（供断线后调用）：防并发（TryBeginReconnect）→ Close → Open → 恢复曝光增益 → StartGrab。
        /// 返回：MV_OK 成功；-100 已在重连中；-101 取消；其他为失败码。
        /// </summary>
        public override async Task<int> RecoverAsync(CancellationToken token)
        {
            if (!TryBeginReconnect()) return -100;   // 防并发重连
            SetState(CameraConnState.Reconnecting);

            try
            {
                await Task.Run(() => Close(), token);       // 1) 清旧链路
                token.ThrowIfCancellationRequested();

                int openRet = await Task.Run(() => Open(_isColor), token);   // 2) 重开
                if (openRet != MyCamera.MV_OK) { SetState(CameraConnState.Fault); return openRet; }

                if (_hasParamCache)                        // 3) 恢复曝光/增益
                {
                    if (_exposure >= 0) SetExposureTime(_exposure);
                    if (_gain >= 0) SetGain(_gain);
                }

                int grabRet = await Task.Run(() => StartGrab(), token);      // 4) 恢复取流
                if (grabRet != MyCamera.MV_OK) { SetState(CameraConnState.Fault); return grabRet; }

                SetState(CameraConnState.Online);
                UpdateHeartbeat();
                return MyCamera.MV_OK;
            }
            catch (OperationCanceledException)
            {
                SetState(CameraConnState.Offline);
                return -101;
            }
            catch (Exception ex)
            {
                SetState(CameraConnState.Fault);
                return -99;
            }
            finally
            {
                EndReconnect();   // 无论成败都结束重连标记
            }
        }

        /// <summary>打开失败/异常时的安全清理（全部忽略异常）。</summary>
        private static void SafeCloseAndDestroy(MyCamera camera)
        {
            try { camera.MV_CC_StopGrabbing_NET(); } catch { }
            try { camera.MV_CC_CloseDevice_NET(); } catch { }
            try { camera.MV_CC_DestroyDevice_NET(); } catch { }
        }

        /// <summary>释放资源：Close → 停心跳/网卡/消费 → 释放队列与等待事件。</summary>
        public void Dispose()
        {
            try { Close(); } catch { }
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

            try
            {
                StopHeartbeat();
                UnsubscribeNetworkEvents();
                StopConsumeLoop();
                _singleFrameEvent?.Dispose();
                _singleFrameEvent = null;
                _frameQueue?.CompleteAdding();
                _frameQueue?.Dispose();
                _frameQueue = null;
            }
            catch { }

            _camera = null;
            GC.SuppressFinalize(this);
        }

        /// <summary>是否处于可操作状态（未释放、未关闭、已打开、句柄有效）。</summary>
        private bool IsReady()
        {
            return Volatile.Read(ref _disposed) == 0 &&
                   Volatile.Read(ref _closeIssued) == 0 &&
                   Volatile.Read(ref _isOpened) != 0 &&
                   _camera != null;
        }

        /// <summary>队列中的一帧图像数据（Data 来自 ArrayPool，用完必须 ReturnBuffer）。</summary>
        private sealed class FrameData
        {
            public byte[] Data;      // 像素数据（ArrayPool 租借）
            public int Length;       // 有效字节数（Data.Length 可能更大）
            public int Width;        // 图像宽
            public int Height;       // 图像高
            public uint PixelType;   // 海康像素格式枚举值
        }

        #endregion
    }
}