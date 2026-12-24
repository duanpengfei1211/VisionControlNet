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
    /// 工作模式：Continuous + Trigger ON + Software 软触发（单次）/ Trigger OFF（实时）
    /// 断线判据（多级兜底）：
    ///   1) 【SDK 异常回调】MV_CC_RegisterExceptionCallBack_NET：拔网线/掉电立即通知 0x8001（最及时）
    ///   2) 实时/软触发后 取流超时无帧
    ///   3) 图像回调空数据/帧信息非法/回调异常 连续失败
    ///   4) TriggerSoftware 命令连续失败
    ///   5) 绑定网卡断开：SN→相机IP→同网段反查本机网卡，轮询+NetworkChange事件
    /// 空闲无产品时不判无帧超时，避免误报。
    /// </summary>
    public class HikCamera : BaseCamera, IDisposable
    {
        private const int DefaultDrainTimeoutMs = 3000;
        private const int DefaultQueueCapacity = 2;
        private const int GigEHeartbeatTimeoutMs = 4000;
        private const int HeartbeatIntervalMs = 1000;
        private const int FailThreshold = 3;
        private const int LiveFrameTimeoutMs = 3000;
        private const int TriggerFrameTimeoutMs = 3000;
        private const int NicCheckFailThreshold = 3;

        private static readonly Stopwatch _clock = Stopwatch.StartNew();
        private static long NowMs() => _clock.ElapsedMilliseconds;

        private static readonly uint Mono8PixelType =
            (uint)MyCamera.MvGvspPixelType.PixelType_Gvsp_Mono8;
        private static readonly uint Rgb8PackedPixelType =
            (uint)MyCamera.MvGvspPixelType.PixelType_Gvsp_RGB8_Packed;

        // 设备异常类型（经反射确认）
        private static readonly uint DeviceDisconnectType =
            (uint)MyCamera.MV_EXCEPTION_DEV_DISCONNECT;   // 0x8001

        private int _liveMode;
        private readonly object _lifecycleLock = new object();
        private MyCamera _camera;
        private MyCamera.cbOutputExdelegate _imageCallback;
        private MyCamera.cbExceptiondelegate _exceptionCallback;   // 新增：异常回调委托

        private BlockingCollection<FrameData> _frameQueue;
        private CancellationTokenSource _consumeCts;
        private Task _consumeTask;

        private int _isOpened;
        private int _isGrabbing;
        private int _closeIssued;
        private int _disposed;
        private int _callbackActive;
        private long _droppedFrameCount;

        private CancellationTokenSource _heartbeatCts;
        private Thread _heartbeatThread;
        private int _frameFailCount;
        private int _callbackFailCount;
        private int _triggerFailCount;
        private int _connectionLostNotified;
        private long _lastFrameTicks;
        private long _lastTriggerTicks;
        private int _awaitingTrigger;

        private bool _networkEventSubscribed;
        private string _boundNicId;
        private string _boundNicDescription;
        private int _nicCheckFailCount;
        private uint _boundCameraIp;

        private bool _isColor;
        private float _exposure = -1f;
        private float _gain = -1f;
        private bool _hasParamCache;

        // 单拍同步等待
        private ManualResetEventSlim _singleFrameEvent;
        private CameraFrameEventArgs _singleFrame;
        private int _singleFrameResult = -999;

        /// <summary>图像宽度</summary>
        public int ImageWidth { get; private set; }
        /// <summary>图像高度</summary>
        public int ImageHeight { get; private set; }
        /// <summary>当前像素格式</summary>
        public uint CameraPixelFormat { get; private set; }

        /// <summary>设备是否已打开</summary>
        public bool IsOpened => Volatile.Read(ref _isOpened) != 0;
        /// <summary>是否正在取流</summary>
        public bool IsGrabbing => Volatile.Read(ref _isGrabbing) != 0;
        /// <summary>累计丢帧数量</summary>
        public long DroppedFrameCount => Interlocked.Read(ref _droppedFrameCount);
        /// <summary>是否处于实时模式</summary>
        public override bool IsLive => Volatile.Read(ref _liveMode) != 0;

        /// <summary>构造函数</summary>
        /// <param name="cameraIndex">相机序号</param>
        /// <param name="cameraName">相机名称</param>
        /// <param name="queueCapacity">帧队列容量</param>
        public HikCamera(int cameraIndex, string cameraName, int queueCapacity = DefaultQueueCapacity)
        {
            if (queueCapacity < 1) queueCapacity = 1;
            CameraIndex = cameraIndex;
            CameraName = cameraName;
            _frameQueue = new BlockingCollection<FrameData>(queueCapacity);
        }

        #region 枚举与打开

        public static int EnumDevices(out MyCamera.MV_CC_DEVICE_INFO_LIST deviceList)
        {
            deviceList = new MyCamera.MV_CC_DEVICE_INFO_LIST();
            return MyCamera.MV_CC_EnumDevices_NET(
                MyCamera.MV_GIGE_DEVICE | MyCamera.MV_USB_DEVICE, ref deviceList);
        }

        /// <summary>连接相机：Open + StartGrab，成功后处于软触发模式</summary>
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

        /// <summary>打开相机：枚举→创建句柄→打开→配置参数→注册回调→启动消费线程</summary>
        public override int Open(bool isColor = false)
        {
            lock (_lifecycleLock)
            {
                if (_disposed != 0) throw new ObjectDisposedException(nameof(HikCamera));
                if (_closeIssued != 0) return -10;
                if (_isOpened != 0) return MyCamera.MV_OK;
                if (string.IsNullOrWhiteSpace(SerialNumber)) return -11;

                MyCamera currentCamera = null;
                var deviceList = new MyCamera.MV_CC_DEVICE_INFO_LIST();

                try
                {
                    ResetFrameState();

                    int ret = MyCamera.MV_CC_EnumDevices_NET(
                        MyCamera.MV_GIGE_DEVICE | MyCamera.MV_USB_DEVICE, ref deviceList);
                    if (ret != MyCamera.MV_OK) return ret;
                    if (deviceList.nDeviceNum < 1) return -12;

                    // 按序列号匹配目标设备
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

                    // 创建设备句柄
                    currentCamera = new MyCamera();
                    var deviceInfo = target.Value;
                    ret = currentCamera.MV_CC_CreateDevice_NET(ref deviceInfo);
                    if (ret != MyCamera.MV_OK) return ret;

                    // 打开设备
                    ret = currentCamera.MV_CC_OpenDevice_NET();
                    if (ret != MyCamera.MV_OK)
                    {
                        LogHelper.Error($"相机[{CameraName}] OpenDevice失败, err={ret}", module: LogHelper.LogModule.Camera);
                        currentCamera.MV_CC_DestroyDevice_NET();
                        return ret;
                    }

                    uint layer = target.Value.nTLayerType;

                    // GigE / GigE虚拟相机：配置网络参数
                    if ((layer & MyCamera.MV_GIGE_DEVICE) != 0)
                    {
                        int packetSize = currentCamera.MV_CC_GetOptimalPacketSize_NET();
                        if (packetSize > 0)
                        {
                            currentCamera.MV_CC_SetIntValueEx_NET(
                                "GevSCPSPacketSize", (long)packetSize);
                        }
                        currentCamera.MV_CC_SetIntValue_NET(
                            "GevHeartbeatTimeout", GigEHeartbeatTimeoutMs);
                        }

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

                    // 配置触发模式：开启触发
                    ret = currentCamera.MV_CC_SetEnumValue_NET("TriggerMode", (uint)MyCamera.MV_CAM_TRIGGER_MODE.MV_TRIGGER_MODE_ON);
                    if (ret != MyCamera.MV_OK) { SafeCloseAndDestroy(currentCamera); LogHelper.Error($"相机[{CameraName}] 设置TriggerMode失败, err={ret}", module: LogHelper.LogModule.Camera); return ret; }

                    // 配置触发源：软件触发
                    ret = currentCamera.MV_CC_SetEnumValue_NET("TriggerSource", (uint)MyCamera.MV_CAM_TRIGGER_SOURCE.MV_TRIGGER_SOURCE_SOFTWARE);
                    if (ret != MyCamera.MV_OK) { SafeCloseAndDestroy(currentCamera); LogHelper.Error($"相机[{CameraName}] 设置TriggerSource失败, err={ret}", module: LogHelper.LogModule.Camera); return ret; }

                    // 设置像素格式
                    uint targetPixel = isColor ? Rgb8PackedPixelType : Mono8PixelType;
                    ret = currentCamera.MV_CC_SetEnumValue_NET("PixelFormat", targetPixel);
                    if (ret != MyCamera.MV_OK) { SafeCloseAndDestroy(currentCamera); return ret; }

                    // 读取图像宽高信息
                    ReadImageInfo(currentCamera);

                    // 注册图像回调（持有委托防止GC回收）
                    var callback = new MyCamera.cbOutputExdelegate(OnImageCallback);
                    ret = currentCamera.MV_CC_RegisterImageCallBackEx_NET(callback, IntPtr.Zero);
                    if (ret != MyCamera.MV_OK) { SafeCloseAndDestroy(currentCamera); return ret; }

                    // ===== 新增：注册设备异常回调（拔网线/掉电立即通知）=====
                    var excCallback = new MyCamera.cbExceptiondelegate(OnExceptionCallback);
                    int excRet = currentCamera.MV_CC_RegisterExceptionCallBack_NET(excCallback, IntPtr.Zero);
                    if (excRet == MyCamera.MV_OK)
                    {
                        _exceptionCallback = excCallback;
                    }
                    else
                    {
                        LogHelper.Warn($"相机[{CameraName}] 注册设备异常回调失败, err={excRet}（靠心跳/网卡兜底）",
                            module: LogHelper.LogModule.Camera);
                    }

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

        /// <summary>从设备信息中提取序列号</summary>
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

        /// <summary>读取图像宽高与像素格式</summary>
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

        public override int StartLive(int drainTimeoutMs = DefaultDrainTimeoutMs)
        {
            lock (_lifecycleLock)
            {
                if (!IsReady()) return -1;
                if (Volatile.Read(ref _liveMode) != 0) return MyCamera.MV_OK;

                // 先停止当前取流
                int ret = StopGrabbingInternal(drainTimeoutMs);
                if (ret != MyCamera.MV_OK) return ret;

                // 清空队列，切换模式
                ClearFrameQueue();
                Interlocked.Exchange(ref _awaitingTrigger, 0);

                ret = _camera.MV_CC_SetEnumValue_NET(
                    "AcquisitionMode",
                      (uint)MyCamera.MV_CAM_ACQUISITION_MODE.MV_ACQ_MODE_CONTINUOUS);
                if (ret != MyCamera.MV_OK) return ret;

                ret = _camera.MV_CC_SetEnumValue_NET(
                    "TriggerMode",
                    (uint)MyCamera.MV_CAM_TRIGGER_MODE.MV_TRIGGER_MODE_OFF);
                if (ret != MyCamera.MV_OK) return ret;

                ret = _camera.MV_CC_StartGrabbing_NET();
                if (ret == MyCamera.MV_OK)
                {
                    Volatile.Write(ref _isGrabbing, 1);
                    Volatile.Write(ref _liveMode, 1);
                    Interlocked.Exchange(ref _lastFrameTicks, NowMs());
                    Interlocked.Exchange(ref _frameFailCount, 0);
                }
                else
                {
                    Volatile.Write(ref _liveMode, 0);
                    LogHelper.Error($"相机[{CameraName}] StartLive：StartGrabbing失败, err={ret}", module: LogHelper.LogModule.Camera);
                }
                return ret;
            }
        }

        /// <summary>停止实时采集，切回软触发模式</summary>
        public override int StopLive(int drainTimeoutMs = DefaultDrainTimeoutMs)
        {
            lock (_lifecycleLock)
            {
                if (!IsReady()) return -1;
                if (Volatile.Read(ref _liveMode) == 0) return MyCamera.MV_OK;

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

        /// <summary>开始取流（软触发模式下等待触发指令）</summary>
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
                else
                {
                    LogHelper.Error($"相机[{CameraName}] StartGrab失败, err={ret}", module: LogHelper.LogModule.Camera);
                }
                return ret;
            }
        }

        /// <summary>停止取流</summary>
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

        /// <summary>软件触发一次单拍（加生命周期锁保证并发安全）</summary>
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
                    Volatile.Write(ref _awaitingTrigger, 1);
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

        /// <summary>同步等待单帧（后台线程调用，禁止阻塞UI）。</summary>
        public int WaitSingleFrame(int timeoutMs, out CameraFrameEventArgs frame)
        {
            frame = null;
            if (Volatile.Read(ref _liveMode) != 0) return -30;

            var waitEvent = new ManualResetEventSlim(false);
            lock (_lifecycleLock)
            {
                ClearFrameQueue();          // 修复：清掉上一次残留帧，避免拿旧帧
                _singleFrameEvent = waitEvent;
                _singleFrame = null;
                _singleFrameResult = -999;
            }

            int triggerRet = TriggerSoftware();
            if (triggerRet != MyCamera.MV_OK)
            {
                lock (_lifecycleLock)
                {
                    if (ReferenceEquals(_singleFrameEvent, waitEvent))
                        _singleFrameEvent = null;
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
                    if (ReferenceEquals(_singleFrameEvent, waitEvent))
                        _singleFrameEvent = null;
                }
                Volatile.Write(ref _awaitingTrigger, 0);
                waitEvent.Dispose();
                return -200;
            }

            lock (_lifecycleLock)
            {
                frame = _singleFrame;         // 已经是独立拷贝，调用方拥有
                int result = _singleFrameResult;
                if (ReferenceEquals(_singleFrameEvent, waitEvent))
                    _singleFrameEvent = null;
                waitEvent.Dispose();
                return result;
            }
        }

        /// <summary>内部停止取流+排空回调</summary>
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

        private void OnImageCallback(IntPtr pData, ref MyCamera.MV_FRAME_OUT_INFO_EX frameInfo, IntPtr pUser)
        {
            // 快速退出：关闭或释放中不再处理
            if (Volatile.Read(ref _closeIssued) != 0 || Volatile.Read(ref _disposed) != 0) return;
            Interlocked.Increment(ref _callbackActive);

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

                // 从数组池租借缓冲区，深拷贝图像数据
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
            finally { Interlocked.Decrement(ref _callbackActive); }
        }
            finally
            {
                Interlocked.Decrement(ref _callbackActive);
            }
        }

        /// <summary>设备异常回调（SDK线程）：拔网线/掉电时 nMsgType = 0x8001。</summary>
        private void OnExceptionCallback(uint nMsgType, IntPtr pUser)
        {
            if (nMsgType == DeviceDisconnectType)
            {
                // 设备异常断开：立即标记离线，通知外部（禁止在此线程执行重连等重操作）
                NotifyLostOnce($"设备异常断开 (0x{nMsgType:X4})");
            }
            else
            {
                LogHelper.Warn($"相机[{CameraName}] 设备异常回调, type=0x{nMsgType:X4}",
                    module: LogHelper.LogModule.Camera);
            }
        }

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
                        ReturnBuffer(frame);
                        Interlocked.Increment(ref _droppedFrameCount);
                        return;
                }
            }
            catch (ObjectDisposedException) { ReturnBuffer(frame); }
        }
            catch (ObjectDisposedException)
            {
                ReturnBuffer(frame);
            }
        }

        /// <summary>启动帧消费线程</summary>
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
                                // 实时模式：直接触发事件
                                OnLiveFrame(args);
                            }
                            else
                            {
                                lock (_lifecycleLock)
                                {
                                    var wait = _singleFrameEvent;
                                    if (wait != null)
                                    {
                                        // 修复：深拷贝给同步等待方，避免 ReturnBuffer 后 data 被复用
                                        byte[] copy = new byte[frame.Length];
                                        Buffer.BlockCopy(frame.Data, 0, copy, 0, frame.Length);
                                        _singleFrame = new CameraFrameEventArgs(
                                            copy, frame.Length, frame.Width, frame.Height, frame.PixelType);
                                        _singleFrameResult = MyCamera.MV_OK;
                                        wait.Set();
                                }
                                }
                                OnFrameArrived(args);
                                ReArmSnapshot();   // 关键：Single 模式触发一帧后重新上膛
                            }
                        }
                        catch (Exception ex)
                        {
                            LogHelper.Error($"相机[{CameraName}] 帧处理异常", ex,
                                module: LogHelper.LogModule.Camera);
                        }
                        finally
                        {
                            ReturnBuffer(frame);
                    }
                }
                }
                catch (OperationCanceledException) { }
                catch (ObjectDisposedException) { }
            }, token);
        }

        /// <summary>停止消费线程</summary>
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

        /// <summary>归还数组池缓冲区</summary>
        private static void ReturnBuffer(FrameData frame)
        {
            if (frame?.Data != null)
            {
                ArrayPool<byte>.Shared.Return(frame.Data);
                frame.Data = null;
            }
        }

        /// <summary>等待所有正在执行的回调退出</summary>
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

        /// <summary>清空帧队列</summary>
        private void ClearFrameQueue()
        {
            var queue = _frameQueue;
            if (queue == null) return;
            while (queue.TryTake(out var frame)) ReturnBuffer(frame);
        }

        /// <summary>重置帧状态（丢帧计数、队列）</summary>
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
                        if (lastTrigger > 0 && (now - lastTrigger) > TriggerFrameTimeoutMs)
                        {
                            if (Interlocked.Increment(ref _frameFailCount) >= FailThreshold)
                            {
                                Interlocked.Exchange(ref _frameFailCount, 0);
                                NotifyLostOnce("软触发后长时间未返回图像帧");
                            }
                        }
                    }
                    else Interlocked.Exchange(ref _frameFailCount, 0);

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

        private void NotifyLostOnce(string reason)
        {
            if (Interlocked.Exchange(ref _connectionLostNotified, 1) == 0)
            {
                NotifyConnectionLost(reason);
            }
        }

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
                return false;
            }
            catch { return true; }
        }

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

        private void OnNetworkAvailabilityChanged(object sender, NetworkAvailabilityEventArgs e)
        {
            if (Volatile.Read(ref _isOpened) == 0) return;
            if (!string.IsNullOrEmpty(_boundNicId)) CheckBoundNicAlive("网络可用性变更");
            else if (!e.IsAvailable) NotifyLostOnce("系统网络不可用（未绑定网卡）");
        }

        private void OnNetworkAddressChanged(object sender, EventArgs e)
        {
            CheckBoundNicAlive("网卡地址变更");
        }

        #endregion

        #region 参数设置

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
                    LogHelper.Info($"相机[{CameraName}] 设置曝光={exposureTime}us", module: LogHelper.LogModule.Camera);
                }
                else
                {
                    LogHelper.Error($"相机[{CameraName}] 设置曝光失败, val={exposureTime}, err={ret}", module: LogHelper.LogModule.Camera);
                }
                return ret;
            }
        }

        /// <summary>设置增益</summary>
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
                    LogHelper.Info($"相机[{CameraName}] 设置增益={gain}dB", module: LogHelper.LogModule.Camera);
                }
                else
                {
                    LogHelper.Error($"相机[{CameraName}] 设置增益失败, val={gain}, err={ret}", module: LogHelper.LogModule.Camera);
                }
                return ret;
            }
        }

        /// <summary>设置像素格式</summary>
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

        /// <summary>读取当前曝光时间</summary>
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

        /// <summary>读取当前增益</summary>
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

        /// <summary>保存参数到相机UserSet1</summary>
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

        public static CogImage8Grey ToCogImage8Grey(byte[] mono8, int width, int height)
        {
            using (var bmp = Mono8ToBitmap(mono8, width, height, width * height))
                return new CogImage8Grey(bmp);
        }

        /// <summary>RGB8字节数组转VisionPro彩色图</summary>
        public static CogImage24PlanarColor ToCogImage24PlanarColor(byte[] rgb8, int width, int height)
        {
            using (var bmp = Rgb8ToBitmap(rgb8, width, height, width * height * 3))
                return new CogImage24PlanarColor(bmp);
        }

        /// <summary>字节数组转Bitmap</summary>
        public static Bitmap ToBitmap(byte[] data, int width, int height, uint pixelType)
        {
            if (pixelType == Mono8PixelType) return Mono8ToBitmap(data, width, height, width * height);
            if (pixelType == Rgb8PackedPixelType) return Rgb8ToBitmap(data, width, height, width * height * 3);
            return null;
        }

        /// <summary>Mono8转Bitmap</summary>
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

        /// <summary>RGB8转Bitmap（BGR通道互换）</summary>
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
                        row[x * 3 + 0] = data[src + x * 3 + 2];
                        row[x * 3 + 1] = data[src + x * 3 + 1];
                        row[x * 3 + 2] = data[src + x * 3 + 0];
                    }
                    Marshal.Copy(row, 0, bd.Scan0 + y * bd.Stride, width * 3);
                }
            }
            finally { bmp.UnlockBits(bd); }
            return bmp;
        }

        #endregion

        #region 关闭与恢复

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
                        // 停止取流
                        if (Volatile.Read(ref _isGrabbing) != 0)
                        {
                            result = _camera.MV_CC_StopGrabbing_NET();
                            Volatile.Write(ref _isGrabbing, 0);
                        }

                        // 等待回调全部退出
                        if (!WaitForCallbacksDrained(drainTimeoutMs))
                        {
                            LogHelper.Error($"相机[{CameraName}] 等待图像回调退出超时", null, false, module: LogHelper.LogModule.Camera);
                            result = -20;
                        }

                        try { _camera.MV_CC_RegisterImageCallBackEx_NET(null, IntPtr.Zero); } catch { }
                        try { _camera.MV_CC_RegisterExceptionCallBack_NET(null, IntPtr.Zero); } catch { }  // 注销异常回调

                        // 关闭设备+销毁句柄
                        int closeRet = _camera.MV_CC_CloseDevice_NET();
                        if (result == MyCamera.MV_OK) result = closeRet;
                        int destroyRet = _camera.MV_CC_DestroyDevice_NET();
                        if (result == MyCamera.MV_OK) result = destroyRet;
                    }

                    // 重置状态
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

                    if (_singleFrameEvent != null)   // 移除冗余内层 lock，唤醒等待单帧的线程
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
                    LogHelper.Error($"相机[{CameraName}] Close异常", ex, false, module: LogHelper.LogModule.Camera);
                    SetState(CameraConnState.Fault);
                    return -99;
                }
                finally
                {
                    Interlocked.Exchange(ref _closeIssued, 0);
                }
            }
        }

        //异常重连
        public override async Task<int> RecoverAsync(CancellationToken token)
        {
            if (!TryBeginReconnect()) return -100;
            SetState(CameraConnState.Reconnecting);

            try
            {
                // 关闭旧链路（同步方法放入后台线程执行）
                await Task.Run(() => Close(), token);
                token.ThrowIfCancellationRequested();

                // 重新打开设备
                int openRet = await Task.Run(() => Open(_isColor), token);
                if (openRet != MyCamera.MV_OK) { SetState(CameraConnState.Fault); return openRet; }

                // 恢复缓存的曝光增益参数
                if (_hasParamCache)
                {
                    if (_exposure >= 0) SetExposureTime(_exposure);
                    if (_gain >= 0) SetGain(_gain);
                }

                // 恢复取流
                int grabRet = await Task.Run(() => StartGrab(), token);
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
                LogHelper.Error($"相机[{CameraName}] 恢复异常", ex, module: LogHelper.LogModule.Camera);
                SetState(CameraConnState.Fault);
                return -99;
            }
            finally
            {
                EndReconnect();
            }
        }

        /// <summary>安全关闭并销毁临时相机句柄（Open失败时清理用）</summary>
        private static void SafeCloseAndDestroy(MyCamera camera)
        {
            try { camera.MV_CC_StopGrabbing_NET(); } catch { }
            try { camera.MV_CC_CloseDevice_NET(); } catch { }
            try { camera.MV_CC_DestroyDevice_NET(); } catch { }
        }

        /// <summary>释放资源</summary>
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

        /// <summary>判断设备是否就绪（未释放、未关闭、已打开、句柄有效）</summary>
        private bool IsReady()
        {
            return Volatile.Read(ref _disposed) == 0 &&
                   Volatile.Read(ref _closeIssued) == 0 &&
                   Volatile.Read(ref _isOpened) != 0 &&
                   _camera != null;
        }

        /// <summary>帧数据内部结构</summary>
        private sealed class FrameData
        {
            public byte[] Data;
            public int Length;
            public int Width;
            public int Height;
            public uint PixelType;
        }

        #endregion
    }
}
