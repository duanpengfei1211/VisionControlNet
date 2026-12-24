using Common;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VisionControlNet.Common;

namespace VisionControlNet.Camera
{
    /// <summary>相机连接状态枚举</summary>
    public enum CameraConnState
    {
        Offline,        // 离线
        Connecting,     // 正在打开
        Online,         // 在线可用
        Reconnecting,   // 断线重连中
        Fault           // 故障，需人工干预
    }

    /// <summary>
    /// 相机抽象基类
    /// 统一状态管理、心跳时间、断线通知、事件订阅、SN读写、参数接口与恢复流程
    /// 子类负责实现具体SDK操作与取图链路
    /// </summary>
    public abstract class BaseCamera
    {
        private readonly object _eventLock = new object();   // 事件订阅锁
        private readonly object _stateLock = new object();   // 状态读写锁
        private readonly string _cameraConfigPath;            // 相机配置ini路径

        private int _reconnecting;   // 重连锁，0=未重连，1=重连中
        private int _lostNotified;   // 掉线通知幂等标记，Online 时复位

        /// <summary>相机序列号</summary>
        public virtual string SerialNumber { get; set; }
        /// <summary>相机序号索引</summary>
        public virtual int CameraIndex { get; set; }
        /// <summary>相机名称（界面与日志显示用）</summary>
        public virtual string CameraName { get; set; }

        /// <summary>
        /// 是否在线（逻辑状态）
        /// Open成功不等于永久稳定，需结合取流活性判定
        /// </summary>
        public virtual bool isConnected
        {
            get => State == CameraConnState.Online;
            protected set
            {
                if (value) SetState(CameraConnState.Online);
                else SetState(CameraConnState.Offline);
            }
        }

        /// <summary>是否处于实时采集模式</summary>
        public virtual bool IsLive => false;

        /// <summary>当前连接状态</summary>
        public CameraConnState State { get; private set; } = CameraConnState.Offline;
        /// <summary>最后一次有效心跳时间</summary>
        public DateTime LastHeartbeatTime { get; private set; } = DateTime.Now;
        /// <summary>连续失败次数</summary>
        public int ConsecutiveFailures { get; private set; }
        /// <summary>是否正在执行重连</summary>
        public bool IsReconnecting => Volatile.Read(ref _reconnecting) == 1;

        /// <summary>状态变化事件（后台线程触发，UI需Invoke）</summary>
        public event Action<CameraConnState> StateChanged;
        /// <summary>连接丢失事件</summary>
        public event Action<string> ConnectionLost;
        /// <summary>故障事件</summary>
        public event Action<string> FaultOccurred;

        /// <summary>单次软触发取图完成事件（消费者线程）</summary>
        public event Action<CameraFrameEventArgs> FrameArrived;
        /// <summary>实时连续取图事件（消费者线程）</summary>
        public event Action<CameraFrameEventArgs> LiveFrameArrived;

        protected BaseCamera()
        {
            _cameraConfigPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "CameraFile", "Camera.ini");
        }

        #region 状态与心跳管理

        /// <summary>设置连接状态，状态变更时触发事件</summary>
        protected void SetState(CameraConnState state)
        {
            lock (_stateLock)
            {
                if (State == state) return;
                State = state;

                // 进入在线状态时重置失败计数与心跳时间
                if (state == CameraConnState.Online)
                {
                    LastHeartbeatTime = DateTime.Now;
                    ConsecutiveFailures = 0;
                    Interlocked.Exchange(ref _lostNotified, 0); // 上线后允许再次触发掉线通知
                }
            }
            StateChanged?.Invoke(state);
        }

        /// <summary>更新心跳时间，重置失败计数</summary>
        protected void UpdateHeartbeat()
        {
            lock (_stateLock)
            {
                LastHeartbeatTime = DateTime.Now;
                ConsecutiveFailures = 0;
            }
        }

        /// <summary>增加连续失败计数，达到阈值后由调用方判定断线</summary>
        protected int IncreaseFailure()
        {
            lock (_stateLock)
            {
                ConsecutiveFailures++;
                return ConsecutiveFailures;
            }
        }

        /// <summary>尝试开始重连，成功返回true，已在重连中返回false</summary>
        public bool TryBeginReconnect() => Interlocked.Exchange(ref _reconnecting, 1) == 0;

        /// <summary>结束重连状态</summary>
        public void EndReconnect() => Volatile.Write(ref _reconnecting, 0);

        /// <summary>
        /// 通知连接丢失（幂等：同一次掉线只通知一次，Online 后复位）
        /// 禁止在SDK回调线程内执行重连、关闭等重量级操作
        /// </summary>
        public void NotifyConnectionLost(string reason)
        {
            if (Interlocked.Exchange(ref _lostNotified, 1) != 0) return;

            SetState(CameraConnState.Offline);
            ConnectionLost?.Invoke(reason);
            LogHelper.Error($"相机[{CameraName}]连接丢失：{reason}", module: LogHelper.LogModule.Camera);
        }

        /// <summary>触发故障事件</summary>
        protected void RaiseFault(string reason)
        {
            FaultOccurred?.Invoke(reason);
            LogHelper.Error($"相机[{CameraName}]故障：{reason}", module: LogHelper.LogModule.Camera);
        }

        /// <summary>主动检测接口，子类按取流活性等实现</summary>
        public abstract int CheckAlive();
        /// <summary>安全恢复：关闭旧链路→重新打开→恢复采集与参数</summary>
        public abstract Task<int> RecoverAsync(CancellationToken token);

        #endregion

        #region 抽象接口

        public abstract int StartLive(int drainTimeoutMs = 3000);
        public abstract int StopLive(int drainTimeoutMs = 3000);

        public virtual int Connect(bool isColor = false) => -1;
        public virtual int Open(bool isColor = false) => -1;
        public virtual int StartGrab() => -1;
        public virtual int StopGrab(int drainTimeoutMs = 3000) => -1;
        public virtual int TriggerSoftware() => -1;

        public virtual float GetExposureTime() => -1f;
        public virtual float GetGain() => -1f;
        public virtual int SetExposureTime(float exposureTime) => -1;
        public virtual int SetGain(float gain) => -1;
        public virtual bool SaveCameraConfig() => false;

        #endregion

        #region SN读写

        public virtual bool ReadSN()
        {
            try
            {
                SerialNumber = IniFile.GetINI("CamSN", CameraName, "", _cameraConfigPath);
                return true;
            }
            catch { return false; }
        }

        /// <summary>写入相机序列号到ini</summary>
        public virtual bool WriteSN(string serialNumber)
        {
            try
            {
                IniFile.WriteINI("CamSN", CameraName, serialNumber, _cameraConfigPath);
                return true;
            }
            catch { return false; }
        }

        #endregion

        #region 事件订阅

        /// <summary>注册单次取图事件（单消费者模式，重复注册覆盖前一个）</summary>
        public virtual void RegisteredHImage(Action<CameraFrameEventArgs> vEvent)
        {
          
            lock (_eventLock)
            {
                FrameArrived = null;
                FrameArrived += vEvent;
            }
        }

        /// <summary>注销单次取图事件</summary>
        public virtual void DisposeHEvent(Action<CameraFrameEventArgs> vEvent)
        {
            lock (_eventLock)
            {
                FrameArrived -= vEvent;
            }
        }

        /// <summary>注册实时取图事件（单消费者模式）</summary>
        public void SubscribeLive(Action<CameraFrameEventArgs> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            lock (_eventLock)
            {
                LiveFrameArrived = null;
                LiveFrameArrived += handler;
            }
        }

        /// <summary>注销实时取图事件</summary>
        public void UnsubscribeLive(Action<CameraFrameEventArgs> handler)
        {
            if (handler == null) return;
            lock (_eventLock)
            {
                LiveFrameArrived -= handler;
            }
        }

        /// <summary>触发单次取图事件</summary>
        protected void OnFrameArrived(CameraFrameEventArgs args)
        {
            Action<CameraFrameEventArgs> handler;
            lock (_eventLock) handler = FrameArrived;
            handler?.Invoke(args);
        }

        /// <summary>触发实时取图事件</summary>
        protected void OnLiveFrame(CameraFrameEventArgs e)
        {
            Action<CameraFrameEventArgs> handler;
            lock (_eventLock) handler = LiveFrameArrived;
            handler?.Invoke(e);
        }

        #endregion
    }
}
