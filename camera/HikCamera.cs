using Cognex.VisionPro;
using Common;
using MvCamCtrl.NET;
using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using VisionControlNet.Camera;

namespace VisionControlNet
{
    /// <summary>
    /// 海康工业相机封装（MvCameraControl.Net 3.4.0.1）
    /// 单次软触发与实时连续模式互斥，帧统一通过事件输出
    /// 兼容GigE / USB / 虚拟相机，支持心跳检测与断线重连
    /// </summary>
    public class HikCamera : BaseCamera, IDisposable
    {
        private const int DefaultDrainTimeoutMs = 3000;   // 默认回调排空超时
        private const int DefaultQueueCapacity = 2;       // 默认帧队列容量
        private const int GigEHeartbeatTimeoutMs = 4000;  // GigE心跳超时（ms），建议3000~6000
        private const int FailThreshold = 3;              // 连续失败阈值，达到则判定断线

        // 像素格式常量
        private static readonly uint Mono8PixelType = (uint)MyCamera.MvGvspPixelType.PixelType_Gvsp_Mono8;
        private static readonly uint Rgb8PackedPixelType = (uint)MyCamera.MvGvspPixelType.PixelType_Gvsp_RGB8_Packed;

        private int _liveMode;       // 0=单次软触发，1=实时连续
        private readonly object _lifecycleLock = new object(); // 生命周期锁，保护Open/Close/Start/Stop
        private MyCamera _camera;    // 海康SDK相机对象
        private MyCamera.cbOutputExdelegate _imageCallback; // 图像回调委托，主动持有防止GC回收

        private BlockingCollection<FrameData> _frameQueue;   // 帧队列（回调入队，消费线程出队）
        private CancellationTokenSource _consumeCts;         // 消费线程取消源
        private Task _consumeTask;                            // 消费任务

        // 状态标记（Volatile读写保证多线程可见性）
        private int _isOpened;
        private int _isGrabbing;
        private int _closeIssued;   // 关闭已发起标记，回调快速退出
        private int _disposed;      // 已释放标记
        private int _callbackActive;// 正在执行的回调计数
        private long _droppedFrameCount; // 累计丢帧计数

        // 参数缓存（重连后自动恢复）
        private bool _isColor;      // 是否彩色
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
        /// <summary>枚举所有GigE+USB相机</summary>
        public static int EnumDevices(out MyCamera.MV_CC_DEVICE_INFO_LIST deviceList)
        {
            deviceList = new MyCamera.MV_CC_DEVICE_INFO_LIST();
            return MyCamera.MV_CC_EnumDevices_NET(MyCamera.MV_GIGE_DEVICE | MyCamera.MV_USB_DEVICE, ref deviceList);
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
                LogHelper.Error($"相机[{CameraName}] Open失败, SN={SerialNumber}, err={ret}", module: LogHelper.LogModule.Camera);
                return ret;
            }

            ret = StartGrab();
            if (ret != MyCamera.MV_OK)
            {
                SetState(CameraConnState.Fault);
                LogHelper.Error($"相机[{CameraName}] StartGrab失败, err={ret}", module: LogHelper.LogModule.Camera);
                Close();
                return ret;
            }

            SetState(CameraConnState.Online);
            UpdateHeartbeat();
            LogHelper.Info($"相机[{CameraName}] 连接成功, {ImageWidth}x{ImageHeight}", module: LogHelper.LogModule.Camera);
            return MyCamera.MV_OK;
        }

        /// <summary>打开相机：枚举→创建句柄→打开→配置参数→注册回调→启动消费线程</summary>
        public override int Open(bool isColor = false)
        {
            lock (_lifecycleLock)
            {
                if (_disposed != 0) throw new ObjectDisposedException(nameof(HikCamera));
                if (_closeIssued != 0) { LogHelper.Warn($"相机[{CameraName}] Open取消：正在关闭", module: LogHelper.LogModule.Camera); return -10; }
                if (_isOpened != 0) return MyCamera.MV_OK;
                if (string.IsNullOrWhiteSpace(SerialNumber)) return -11;

                MyCamera currentCamera = null;
                var deviceList = new MyCamera.MV_CC_DEVICE_INFO_LIST();

                try
                {
                    ResetFrameState();

                    // 枚举设备
                    int ret = MyCamera.MV_CC_EnumDevices_NET(MyCamera.MV_GIGE_DEVICE | MyCamera.MV_USB_DEVICE, ref deviceList);
                    if (ret != MyCamera.MV_OK) { LogHelper.Error($"相机[{CameraName}] 枚举设备失败, err={ret}", module: LogHelper.LogModule.Camera); return ret; }
                    if (deviceList.nDeviceNum < 1) { LogHelper.Error($"相机[{CameraName}] 未发现设备", module: LogHelper.LogModule.Camera); return -12; }

                    // 按序列号匹配目标设备
                    MyCamera.MV_CC_DEVICE_INFO? target = null;
                    string wantedSn = SerialNumber.Trim();
                    for (int i = 0; i < deviceList.nDeviceNum; i++)
                    {
                        var dev = (MyCamera.MV_CC_DEVICE_INFO)Marshal.PtrToStructure(deviceList.pDeviceInfo[i], typeof(MyCamera.MV_CC_DEVICE_INFO));
                        if (string.Equals(GetSerialNumber(dev), wantedSn, StringComparison.Ordinal)) { target = dev; break; }
                    }
                    if (!target.HasValue) { LogHelper.Error($"相机[{CameraName}] 未找到SN={SerialNumber}的设备", module: LogHelper.LogModule.Camera); return -13; }

                    // 创建设备句柄
                    currentCamera = new MyCamera();
                    MyCamera.MV_CC_DEVICE_INFO deviceInfo = target.Value;
                    ret = currentCamera.MV_CC_CreateDevice_NET(ref deviceInfo);
                    if (ret != MyCamera.MV_OK) { LogHelper.Error($"相机[{CameraName}] CreateDevice失败, err={ret}", module: LogHelper.LogModule.Camera); return ret; }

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
                            ret = currentCamera.MV_CC_SetIntValueEx_NET("GevSCPSPacketSize", (long)packetSize);
                            if (ret != MyCamera.MV_OK) LogHelper.Warn($"相机[{CameraName}] 设置GevSCPSPacketSize失败, err={ret}", module: LogHelper.LogModule.Camera);
                        }
                        else
                        {
                            LogHelper.Warn($"相机[{CameraName}] 获取最优包大小失败, packetSize={packetSize}", module: LogHelper.LogModule.Camera);
                        }

                        // GigE心跳超时，虚拟相机不支持则仅警告，不中断打开
                        ret = currentCamera.MV_CC_SetIntValue_NET("GevHeartbeatTimeout", GigEHeartbeatTimeoutMs);
                        if (ret != MyCamera.MV_OK) LogHelper.Warn($"相机[{CameraName}] GevHeartbeatTimeout未生效（虚拟或不支持）, err={ret}", module: LogHelper.LogModule.Camera);
                    }

                    // USB / USB虚拟相机：不设置GigE相关参数
                    if ((layer & MyCamera.MV_USB_DEVICE) != 0)
                    {
                        LogHelper.Info($"相机[{CameraName}] USB链路初始化", module: LogHelper.LogModule.Camera);
                    }

                    // 配置采集模式：单点采集
                    ret = currentCamera.MV_CC_SetEnumValue_NET("AcquisitionMode", (uint)MyCamera.MV_CAM_ACQUISITION_MODE.MV_ACQ_MODE_SINGLE);
                    if (ret != MyCamera.MV_OK) { SafeCloseAndDestroy(currentCamera); LogHelper.Error($"相机[{CameraName}] 设置AcquisitionMode失败, err={ret}", module: LogHelper.LogModule.Camera); return ret; }

                    // 配置触发模式：开启触发
                    ret = currentCamera.MV_CC_SetEnumValue_NET("TriggerMode", (uint)MyCamera.MV_CAM_TRIGGER_MODE.MV_TRIGGER_MODE_ON);
                    if (ret != MyCamera.MV_OK) { SafeCloseAndDestroy(currentCamera); LogHelper.Error($"相机[{CameraName}] 设置TriggerMode失败, err={ret}", module: LogHelper.LogModule.Camera); return ret; }

                    // 配置触发源：软件触发
                    ret = currentCamera.MV_CC_SetEnumValue_NET("TriggerSource", (uint)MyCamera.MV_CAM_TRIGGER_SOURCE.MV_TRIGGER_SOURCE_SOFTWARE);
                    if (ret != MyCamera.MV_OK) { SafeCloseAndDestroy(currentCamera); LogHelper.Error($"相机[{CameraName}] 设置TriggerSource失败, err={ret}", module: LogHelper.LogModule.Camera); return ret; }

                    // 设置像素格式
                    uint targetPixel = isColor ? Rgb8PackedPixelType : Mono8PixelType;
                    ret = currentCamera.MV_CC_SetEnumValue_NET("PixelFormat", targetPixel);
                    if (ret != MyCamera.MV_OK) { SafeCloseAndDestroy(currentCamera); LogHelper.Error($"相机[{CameraName}] 设置PixelFormat失败, err={ret}", module: LogHelper.LogModule.Camera); return ret; }

                    // 读取图像宽高信息
                    ReadImageInfo(currentCamera);

                    // 注册图像回调（持有委托防止GC回收）
                    var callback = new MyCamera.cbOutputExdelegate(OnImageCallback);
                    ret = currentCamera.MV_CC_RegisterImageCallBackEx_NET(callback, IntPtr.Zero);
                    if (ret != MyCamera.MV_OK) { SafeCloseAndDestroy(currentCamera); LogHelper.Error($"相机[{CameraName}] 注册图像回调失败, err={ret}", module: LogHelper.LogModule.Camera); return ret; }

                    // 保存对象引用
                    _camera = currentCamera;
                    _imageCallback = callback;
                    Volatile.Write(ref _isOpened, 1);
                    Volatile.Write(ref _liveMode, 0);

                    // 启动帧消费线程
                    StartConsumeLoop();

                    SetState(CameraConnState.Online);
                    UpdateHeartbeat();
                    LogHelper.Info($"相机[{CameraName}] Open成功, SN={SerialNumber}, {ImageWidth}x{ImageHeight}, PixelFormat=0x{CameraPixelFormat:X}", module: LogHelper.LogModule.Camera);
                    return MyCamera.MV_OK;
                }
                catch (Exception ex)
                {
                    if (currentCamera != null) SafeCloseAndDestroy(currentCamera);
                    ResetFrameState();
                    SetState(CameraConnState.Fault);
                    LogHelper.Error($"相机[{CameraName}] Open异常", ex, module: LogHelper.LogModule.Camera);
                    return -99;
                }
            }
        }

        /// <summary>从设备信息中提取序列号</summary>
        private static string GetSerialNumber(MyCamera.MV_CC_DEVICE_INFO device)
        {
            if (device.nTLayerType == MyCamera.MV_GIGE_DEVICE)
            {
                var gige = (MyCamera.MV_GIGE_DEVICE_INFO_EX)MyCamera.ByteToStruct(device.SpecialInfo.stGigEInfo, typeof(MyCamera.MV_GIGE_DEVICE_INFO_EX));
                return gige.chSerialNumber.Trim();
            }
            if (device.nTLayerType == MyCamera.MV_USB_DEVICE)
            {
                var usb = (MyCamera.MV_USB3_DEVICE_INFO_EX)MyCamera.ByteToStruct(device.SpecialInfo.stUsb3VInfo, typeof(MyCamera.MV_USB3_DEVICE_INFO_EX));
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
            if (camera.MV_CC_GetIntValue_NET("Width", ref width) == MyCamera.MV_OK) ImageWidth = (int)width.nCurValue;
            if (camera.MV_CC_GetIntValue_NET("Height", ref height) == MyCamera.MV_OK) ImageHeight = (int)height.nCurValue;
            if (camera.MV_CC_GetEnumValue_NET("PixelFormat", ref pixel) == MyCamera.MV_OK) CameraPixelFormat = pixel.nCurValue;
        }
        #endregion

        #region 采集控制
        /// <summary>切换到实时连续采集模式</summary>
        public override int StartLive(int drainTimeoutMs = DefaultDrainTimeoutMs)
        {
            lock (_lifecycleLock)
            {
                if (!IsReady()) { LogHelper.Warn($"相机[{CameraName}] StartLive：设备未就绪", module: LogHelper.LogModule.Camera); return -1; }
                if (Volatile.Read(ref _liveMode) != 0) return MyCamera.MV_OK;

                // 先停止当前取流
                int ret = StopGrabbingInternal(drainTimeoutMs);
                if (ret != MyCamera.MV_OK) { LogHelper.Error($"相机[{CameraName}] StartLive：StopGrabbing失败, err={ret}", module: LogHelper.LogModule.Camera); return ret; }

                // 清空队列，切换模式
                ClearFrameQueue();
                Volatile.Write(ref _liveMode, 1);
                // 实时：连续采集 + 关触发
                ret = _camera.MV_CC_SetEnumValue_NET("AcquisitionMode",
                      (uint)MyCamera.MV_CAM_ACQUISITION_MODE.MV_ACQ_MODE_CONTINUOUS);
                if (ret != MyCamera.MV_OK) { Volatile.Write(ref _liveMode, 0); return ret; }
                // 关闭触发，进入连续采集
                ret = _camera.MV_CC_SetEnumValue_NET("TriggerMode", (uint)MyCamera.MV_CAM_TRIGGER_MODE.MV_TRIGGER_MODE_OFF);
                if (ret != MyCamera.MV_OK)
                {
                    Volatile.Write(ref _liveMode, 0);
                    LogHelper.Error($"相机[{CameraName}] StartLive：关闭触发失败, err={ret}", module: LogHelper.LogModule.Camera);
                    return ret;
                }

                // 开始取流
                ret = _camera.MV_CC_StartGrabbing_NET();
                if (ret == MyCamera.MV_OK)
                {
                    Volatile.Write(ref _isGrabbing, 1);
                    LogHelper.Info($"相机[{CameraName}] 开始实时采集", module: LogHelper.LogModule.Camera);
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
                if (ret != MyCamera.MV_OK) { LogHelper.Error($"相机[{CameraName}] StopLive：StopGrabbing失败, err={ret}", module: LogHelper.LogModule.Camera); return ret; }

                ClearFrameQueue();
                Volatile.Write(ref _liveMode, 0);

                // 重新开启软触发
                // 切回单次：Single + 软触发
                ret = _camera.MV_CC_SetEnumValue_NET("AcquisitionMode",(uint)MyCamera.MV_CAM_ACQUISITION_MODE.MV_ACQ_MODE_SINGLE);
                if (ret == MyCamera.MV_OK) ret = _camera.MV_CC_SetEnumValue_NET("TriggerMode",(uint)MyCamera.MV_CAM_TRIGGER_MODE.MV_TRIGGER_MODE_ON);
                if (ret == MyCamera.MV_OK) ret = _camera.MV_CC_SetEnumValue_NET("TriggerSource",(uint)MyCamera.MV_CAM_TRIGGER_SOURCE.MV_TRIGGER_SOURCE_SOFTWARE);
                // 恢复取流等待触发
                int grabRet = _camera.MV_CC_StartGrabbing_NET();
                if (grabRet == MyCamera.MV_OK) Volatile.Write(ref _isGrabbing, 1);

                LogHelper.Info($"相机[{CameraName}] 停止实时采集，切回软触发", module: LogHelper.LogModule.Camera);
                return ret != MyCamera.MV_OK ? ret : grabRet;
            }
        }

        /// <summary>开始取流（软触发模式下等待触发指令）</summary>
        public override int StartGrab()
        {
            lock (_lifecycleLock)
            {
                if (!IsReady()) { LogHelper.Warn($"相机[{CameraName}] StartGrab：设备未就绪", module: LogHelper.LogModule.Camera); return -1; }
                if (IsGrabbing) return MyCamera.MV_OK;

                int ret = _camera.MV_CC_StartGrabbing_NET();
                if (ret == MyCamera.MV_OK)
                {
                    Volatile.Write(ref _isGrabbing, 1);
                    LogHelper.Info($"相机[{CameraName}] 开始采集", module: LogHelper.LogModule.Camera);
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
                LogHelper.Info($"相机[{CameraName}] 停止采集, result={ret}",null,false, module: LogHelper.LogModule.Camera);
                return ret;
            }
        }

        /// <summary>软件触发一次单拍（加生命周期锁保证并发安全）</summary>
        public override int TriggerSoftware()
        {
            lock (_lifecycleLock)
            {
                if (!IsReady() || !IsGrabbing) { LogHelper.Warn($"相机[{CameraName}] TriggerSoftware：未就绪或未采集", module: LogHelper.LogModule.Camera); return -1; }
                if (Volatile.Read(ref _liveMode) != 0) { LogHelper.Warn($"相机[{CameraName}] TriggerSoftware：实时模式不允许软触发", module: LogHelper.LogModule.Camera); return -30; }

                int ret = _camera.MV_CC_SetCommandValue_NET("TriggerSoftware");
             

                if (ret != MyCamera.MV_OK) LogHelper.Error($"相机[{CameraName}] TriggerSoftware失败, err={ret}", module: LogHelper.LogModule.Camera);
            
                return ret;
            }
        }

        /// <summary>
        /// 同步等待单帧结果（必须后台线程调用，禁止阻塞UI）
        /// </summary>
        /// <param name="timeoutMs">超时时间ms</param>
        /// <param name="frame">输出帧数据</param>
        public int WaitSingleFrame(int timeoutMs, out CameraFrameEventArgs frame)
        {
            frame = null;
            if (Volatile.Read(ref _liveMode) != 0) return -30;

            var waitEvent = new ManualResetEventSlim(false);
            lock (_lifecycleLock) { _singleFrameEvent = waitEvent; _singleFrame = null; _singleFrameResult = -999; }

            int triggerRet = TriggerSoftware();
            if (triggerRet != MyCamera.MV_OK)
            {
                lock (_lifecycleLock) { if (ReferenceEquals(_singleFrameEvent, waitEvent)) _singleFrameEvent = null; }
                waitEvent.Dispose();
                return triggerRet;
            }

            bool signaled = waitEvent.Wait(timeoutMs);
            if (!signaled)
            {
                lock (_lifecycleLock) { if (ReferenceEquals(_singleFrameEvent, waitEvent)) _singleFrameEvent = null; }
                waitEvent.Dispose();
                return -200;
            }

            lock (_lifecycleLock)
            {
                frame = _singleFrame;
                int result = _singleFrameResult;
                if (ReferenceEquals(_singleFrameEvent, waitEvent)) _singleFrameEvent = null;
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

        #region 回调与消费循环
        /// <summary>SDK图像回调（SDK线程，仅做拷贝入队，不执行业务）</summary>
        private void OnImageCallback(IntPtr pData, ref MyCamera.MV_FRAME_OUT_INFO_EX frameInfo, IntPtr pUser)
        {
            // 快速退出：关闭或释放中不再处理
            if (Volatile.Read(ref _closeIssued) != 0 || Volatile.Read(ref _disposed) != 0) return;
            Interlocked.Increment(ref _callbackActive);

            try
            {
                if (Volatile.Read(ref _closeIssued) != 0 || Volatile.Read(ref _disposed) != 0 || pData == IntPtr.Zero)
                {
                    // 空数据计为一次失败
                    int fail = IncreaseFailure();
                    if (fail >= FailThreshold) NotifyConnectionLost("图像回调数据为空，连续失败");
                    return;
                }

                int len = (int)frameInfo.nFrameLen;
                int w = frameInfo.nWidth;
                int h = frameInfo.nHeight;
                if (len <= 0 || w <= 0 || h <= 0)
                {
                    int fail = IncreaseFailure();
                    if (fail >= FailThreshold) NotifyConnectionLost("帧信息异常，连续失败");
                    return;
                }

                // 从数组池租借缓冲区，深拷贝图像数据
                byte[] buffer = ArrayPool<byte>.Shared.Rent(len);
                try
                {
                    Marshal.Copy(pData, buffer, 0, len);
                    EnqueueLatest(new FrameData { Data = buffer, Length = len, Width = w, Height = h, PixelType = (uint)frameInfo.enPixelType });

                    // 成功入队，更新心跳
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
                int fail = IncreaseFailure();
                if (fail >= FailThreshold) NotifyConnectionLost($"图像回调异常：{ex.Message}");
                LogHelper.Error($"相机[{CameraName}] 图像回调异常", ex, module: LogHelper.LogModule.Camera);
            }
            finally { Interlocked.Decrement(ref _callbackActive); }
        }

        /// <summary>最新帧入队，队列满则丢弃最旧帧</summary>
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
                        long d = Interlocked.Increment(ref _droppedFrameCount);
                        if (d % 100 == 0) LogHelper.Warn($"相机[{CameraName}] 队列满，累计丢帧={d}", module: LogHelper.LogModule.Camera);
                    }
                    else { ReturnBuffer(frame); Interlocked.Increment(ref _droppedFrameCount); return; }
                }
            }
            catch (ObjectDisposedException) { ReturnBuffer(frame); }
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
                            var args = new CameraFrameEventArgs(frame.Data, frame.Length, frame.Width, frame.Height, frame.PixelType);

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
                                    if (wait != null) { _singleFrame = args; _singleFrameResult = MyCamera.MV_OK; wait.Set(); }
                                }
                                OnFrameArrived(args);
                                ReArmSnapshot();   // 关键：Single 模式触发一帧后重新上膛
                            }
                        }
                        catch (Exception ex)
                        {
                            // 业务异常不终止消费线程
                            LogHelper.Error($"相机[{CameraName}] 帧处理异常", ex, module: LogHelper.LogModule.Camera);
                        }
                        finally { ReturnBuffer(frame); }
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
            finally { _consumeCts = null; _consumeTask = null; }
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

        #region 参数设置
        /// <summary>设置曝光时间</summary>
        public override int SetExposureTime(float exposureTime)
        {
            lock (_lifecycleLock)
            {
                if (!IsReady()) return -1;
                int ret = _camera.MV_CC_SetEnumValue_NET("ExposureAuto", (uint)MyCamera.MV_CAM_EXPOSURE_AUTO_MODE.MV_EXPOSURE_AUTO_MODE_OFF);
                if (ret != MyCamera.MV_OK) { LogHelper.Error($"相机[{CameraName}] 关闭自动曝光失败, err={ret}", module: LogHelper.LogModule.Camera); return ret; }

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
                int ret = _camera.MV_CC_SetEnumValue_NET("GainAuto", (uint)MyCamera.MV_CAM_GAIN_MODE.MV_GAIN_MODE_OFF);
                if (ret != MyCamera.MV_OK) { LogHelper.Error($"相机[{CameraName}] 关闭自动增益失败, err={ret}", module: LogHelper.LogModule.Camera); return ret; }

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
                if (ret == MyCamera.MV_OK)
                {
                    ReadImageInfo(_camera);
                    LogHelper.Info($"相机[{CameraName}] 设置PixelFormat=0x{pixelFormat:X}成功", module: LogHelper.LogModule.Camera);
                }
                else
                {
                    LogHelper.Error($"相机[{CameraName}] 设置PixelFormat=0x{pixelFormat:X}失败, err={ret}", module: LogHelper.LogModule.Camera);
                }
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
                return _camera.MV_CC_GetFloatValue_NET("ExposureTime", ref st) == MyCamera.MV_OK ? st.fCurValue : -1f;
            }
        }

        /// <summary>读取当前增益</summary>
        public override float GetGain()
        {
            lock (_lifecycleLock)
            {
                if (!IsReady()) return -1f;
                var st = new MyCamera.MVCC_FLOATVALUE();
                return _camera.MV_CC_GetFloatValue_NET("Gain", ref st) == MyCamera.MV_OK ? st.fCurValue : -1f;
            }
        }

        /// <summary>保存参数到相机UserSet1</summary>
        public override bool SaveCameraConfig()
        {
            lock (_lifecycleLock)
            {
                if (!IsReady()) { LogHelper.Warn($"相机[{CameraName}] SaveCameraConfig：设备未就绪", module: LogHelper.LogModule.Camera); return false; }
                if (_camera.MV_CC_SetEnumValue_NET("UserSetSelector", 1) != MyCamera.MV_OK) { LogHelper.Error($"相机[{CameraName}] SaveCameraConfig：UserSetSelector失败", module: LogHelper.LogModule.Camera); return false; }
                if (_camera.MV_CC_SetEnumValue_NET("UserSetDefault", 1) != MyCamera.MV_OK) { LogHelper.Error($"相机[{CameraName}] SaveCameraConfig：UserSetDefault失败", module: LogHelper.LogModule.Camera); return false; }
                if (_camera.MV_CC_SetCommandValue_NET("UserSetSave") != MyCamera.MV_OK) { LogHelper.Error($"相机[{CameraName}] SaveCameraConfig：UserSetSave失败", module: LogHelper.LogModule.Camera); return false; }
                LogHelper.Info($"相机[{CameraName}] 参数保存到UserSet1成功", module: LogHelper.LogModule.Camera);
                return true;
            }
        }

        /// <summary>单次(Single)模式下，触发出一帧后重新 StartGrabbing，等待下一次触发。</summary>
        private void ReArmSnapshot()
        {
            lock (_lifecycleLock)
            {
                if (Volatile.Read(ref _liveMode) != 0) return;                 // 实时模式不上膛
                if (_camera == null || Volatile.Read(ref _isOpened) == 0) return;
                if (Volatile.Read(ref _disposed) != 0) return;

                // Single 模式触发一帧后采集已结束，先停再启以重新上膛
                try { _camera.MV_CC_StopGrabbing_NET(); } catch { }
                Volatile.Write(ref _isGrabbing, 0);

                int ret = _camera.MV_CC_StartGrabbing_NET();
                if (ret == MyCamera.MV_OK)
                    Volatile.Write(ref _isGrabbing, 1);
                else
                    LogHelper.Error($"相机[{CameraName}] 重新StartGrabbing失败, err={ret}",
                        module: LogHelper.LogModule.Camera);
            }
        }


        #endregion

        #region 图像转换
        /// <summary>Mono8字节数组转VisionPro灰度图</summary>
        public static CogImage8Grey ToCogImage8Grey(byte[] mono8, int width, int height)
        {
            using (var bmp = Mono8ToBitmap(mono8, width, height, width * height)) return new CogImage8Grey(bmp);
        }

        /// <summary>RGB8字节数组转VisionPro彩色图</summary>
        public static CogImage24PlanarColor ToCogImage24PlanarColor(byte[] rgb8, int width, int height)
        {
            using (var bmp = Rgb8ToBitmap(rgb8, width, height, width * height * 3)) return new CogImage24PlanarColor(bmp);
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

            var bd = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format8bppIndexed);
            try
            {
                int srcStride = height > 0 ? dataLen / height : width;
                int copyLen = Math.Min(width, srcStride);
                for (int y = 0; y < height; y++) Marshal.Copy(data, y * srcStride, bd.Scan0 + y * bd.Stride, copyLen);
            }
            finally { bmp.UnlockBits(bd); }
            return bmp;
        }

        /// <summary>RGB8转Bitmap（BGR通道互换）</summary>
        private static Bitmap Rgb8ToBitmap(byte[] data, int width, int height, int dataLen)
        {
            var bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            var bd = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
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

        #region 关闭、心跳、恢复
        /// <summary>关闭相机：停取流→排空回调→注销回调→关设备→销毁句柄→停消费线程</summary>
        public int Close(int drainTimeoutMs = DefaultDrainTimeoutMs)
        {
            lock (_lifecycleLock)
            {
                if (Volatile.Read(ref _isOpened) == 0 && _camera == null) return MyCamera.MV_OK;
                Interlocked.Exchange(ref _closeIssued, 1);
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

                        // 注销回调
                        try { _camera.MV_CC_RegisterImageCallBackEx_NET(null, IntPtr.Zero); }
                        catch (Exception ex) { LogHelper.Warn($"相机[{CameraName}] 注销图像回调异常：{ex.Message}",null,false, module: LogHelper.LogModule.Camera); }

                        // 关闭设备+销毁句柄
                        int closeRet = _camera.MV_CC_CloseDevice_NET();
                        if (result == MyCamera.MV_OK) result = closeRet;
                        int destroyRet = _camera.MV_CC_DestroyDevice_NET();
                        if (result == MyCamera.MV_OK) result = destroyRet;
                    }

                    // 重置状态
                    Volatile.Write(ref _isOpened, 0);
                    Volatile.Write(ref _liveMode, 0);
                    _imageCallback = null;
                    _camera = null;

                    // 停止消费+清空队列
                    StopConsumeLoop();
                    ClearFrameQueue();

                    // 唤醒正在等待单帧的线程
                    lock (_lifecycleLock)
                    {
                        if (_singleFrameEvent != null) { _singleFrameResult = -201; _singleFrameEvent.Set(); }
                    }

                    SetState(CameraConnState.Offline);
                    LogHelper.Info($"相机[{CameraName}] 已关闭, result={result}, 累计丢帧={DroppedFrameCount}", null, false, module: LogHelper.LogModule.Camera);
                    return result;
                }
                catch (Exception ex)
                {
                    LogHelper.Error($"相机[{CameraName}] Close异常", ex, false, module: LogHelper.LogModule.Camera);
                    SetState(CameraConnState.Fault);
                    return -99;
                }
                finally { Interlocked.Exchange(ref _closeIssued, 0); }
            }
        }

        /// <summary>轻量心跳检测：读取Width节点，不整图曝光</summary>
        public override int CheckAlive()
        {
            lock (_lifecycleLock)
            {
                if (!IsReady()) return -1;
                try
                {
                    var value = new MyCamera.MVCC_INTVALUE();
                    int ret = _camera.MV_CC_GetIntValue_NET("Width", ref value);
                    if (ret == MyCamera.MV_OK) UpdateHeartbeat();
                    return ret;
                }
                catch (Exception ex)
                {
                    int fail = IncreaseFailure();
                    if (fail >= FailThreshold) NotifyConnectionLost($"CheckAlive异常：{ex.Message}");
                    LogHelper.Warn($"相机[{CameraName}] CheckAlive异常：{ex.Message}", module: LogHelper.LogModule.Camera);
                    return -99;
                }
            }
        }

        /// <summary>安全重连：关闭旧链路→重新打开→恢复采集→恢复参数</summary>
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
            finally { EndReconnect(); }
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
            return Volatile.Read(ref _disposed) == 0
                && Volatile.Read(ref _closeIssued) == 0
                && Volatile.Read(ref _isOpened) != 0
                && _camera != null;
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
