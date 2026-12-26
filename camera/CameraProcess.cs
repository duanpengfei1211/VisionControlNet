using Cognex.VisionPro;
using Cognex.VisionPro.CalibFix;
using Common;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using VisionControlNet.Camera;
using VisionControlNet.Common.PLC;
using VisionControlNet.Vision;
using static Common.VisionResult;

namespace VisionControlNet.camera
{
    public class CameraProcess
    {
        private BaseCamera camera;

        /// <summary>单次采集：进 OCR 处理的图像队列。</summary>
        private readonly ChannelQueue<ICogImage> imageBuff =
            new ChannelQueue<ICogImage>(4, BoundedChannelFullMode.DropOldest);

        /// <summary>实时预览：只用于显示，不进 OCR。</summary>
        private readonly ChannelQueue<ICogImage> _liveImageBuff =
            new ChannelQueue<ICogImage>(4, BoundedChannelFullMode.DropOldest);

        /// <summary>实时预览显示事件，订阅方在 UI 层显示并负责释放图。</summary>
        public event Action<ICogImage> LiveImageReady;

        /// <summary>单次只显示事件。</summary>
        public event Action<ICogImage> SingleDisplayReady;

        /// <summary>
        /// 最终发送信号事件
        /// </summary>
        public event Action<bool,bool> CompleteProcess;

        /// <summary>单次采集 OCR 结果队列。</summary>
        public ChannelQueue<VisionResult> ResultUIShow =
            new ChannelQueue<VisionResult>(8, BoundedChannelFullMode.Wait);

        /// <summary>单次视觉结果产生后立即触发（消费者线程，订阅方自行切 UI 线程）。</summary>
        public event Action<VisionResult, double, double,int,int> ResultReady;

        private CancellationTokenSource _detectCts;
        private Task _detectTask;

        private CancellationTokenSource _liveShowCts;
        private Task _liveShowTask;

        private BaseVisionProcess visionProcess;

        public CameraProcess(BaseCamera cam,BaseVisionProcess visionProcess =null )
        {
            this.camera = cam;
            this.visionProcess = visionProcess;
            StartDetect();
        }

        #region 单次采集 OCR 循环

        public void StartDetect()
        {
            if (_detectTask != null && !_detectTask.IsCompleted) return;

            _detectCts = new CancellationTokenSource();
            var ct = _detectCts.Token;
            _detectTask = Task.Run(() => DetectLoop(ct), ct);
        }

        private void DetectLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                if (!imageBuff.TryReadBlocking(out ICogImage img, 500, ct))
                    continue;

                LogHelper.Info($"消费者循环接收到imageBuff数据", module: LogHelper.LogModule.Machine);
                VisionResult result = null;
                try
                {
                    result = new VisionResult
                    {
                        img = img,
                    };
                    img = null; // 所有权转给 result
                    LogHelper.Info($"视觉VPP开始执行", module: LogHelper.LogModule.Machine);
                    this.visionProcess.MainWorkProcess(visionProcess.tool,ref result, visionProcess.transform);
                    var handler = ResultReady;
                    if (handler != null)
                    {
                        //保存图片
                        Task.Run(() => 
                        {
                            ImageTool.SaveOriImage(result.img);
                        });
                        //发送处理结果
                        CompleteProcess?.Invoke(result.Result, false);
                        try { handler(result, 10, 10, 200, 10); }
                        catch { result?.Dispose(); result = null; }   

                    }
                    else
                    {
                        result?.Dispose();   // 无订阅方直接释放
                        result = null;
                    }
                    //刷新数据控件
                }
                catch (Exception ex)
                {
                    LogHelper.Error($"视觉处理循环异常",ex ,module: LogHelper.LogModule.Machine);
                    result?.Dispose();
                    result = null;
                    CompleteProcess?.Invoke(false,true);
                }
                finally
                {
                    if (img != null)
                    {
                        ImageTool.DisposeCogImage(img);
                        img = null;
                    }
                }
            }
        }

        public void StopDetect()
        {
            try
            {
                _detectCts?.Cancel();
                try { _detectTask?.Wait(1000); } catch { }
                _detectCts?.Dispose();
            }
            catch { }
            finally
            {
                _detectCts = null;
                _detectTask = null;
            }
        }

        #endregion

        #region 实时预览（只显示，不 OCR）

        public void StartLiveShow()
        {
            if (_liveShowTask != null && !_liveShowTask.IsCompleted) return;

            ClearLiveBuffer();
            _liveShowCts = new CancellationTokenSource();
            var ct = _liveShowCts.Token;

            _liveShowTask = Task.Run(() =>
            {
                while (!ct.IsCancellationRequested)
                {
                    if (!_liveImageBuff.TryReadBlocking(out ICogImage img, 250, ct))
                        continue;

                    var handler = LiveImageReady;
                    if (handler == null)
                    {
                        ImageTool.DisposeCogImage(img);
                        continue;
                    }

                    try
                    {
                        handler(img); // 所有权交给订阅方
                    }
                    catch
                    {
                        ImageTool.DisposeCogImage(img);
                    }
                }
            }, ct);
        }

        public void StopLiveShow()
        {
            try
            {
                _liveShowCts?.Cancel();
                try { _liveShowTask?.Wait(1000); } catch { }
                _liveShowCts?.Dispose();
            }
            catch { }
            finally
            {
                _liveShowCts = null;
                _liveShowTask = null;
            }

            ClearLiveBuffer();
        }

        private void ClearLiveBuffer()
        {
            while (_liveImageBuff.TryRead(out ICogImage img))
            {
                if (img != null)
                {
                    ImageTool.DisposeCogImage(img);
                    img = null;
                }
            }
        }

        /// <summary>实时模式入口：只转图入实时显示队列，不进行 OCR。</summary>
        public void AddLiveImg(CameraFrameEventArgs args)
        {
            if (args == null || args.Data == null) return;
            if (args.Width <= 0 || args.Height <= 0 || args.Length <= 0) return;
            if (args.PixelType != (uint)MvCamCtrl.NET.MyCamera.MvGvspPixelType.PixelType_Gvsp_Mono8) return;
            if (args.Length < args.Width * args.Height) return;

            try
            {
                using (var bmp = HikCamera.Mono8ToBitmap(args.Data, args.Width, args.Height, args.Length))
                {
                    var grey = new CogImage8Grey(bmp);
                    if (!_liveImageBuff.TryWrite(grey))
                    {
                        ImageTool.DisposeCogImage(grey);
                    }
                }
            }
            catch { }
        }

        #endregion

        /// <summary>单次触发入口：转图入 OCR 处理队列。</summary>
        public void AddImg(CameraFrameEventArgs args)
        {
            if (args == null || args.Data == null) return;
            if (args.Width <= 0 || args.Height <= 0 || args.Length <= 0) return;
            if (args.PixelType != (uint)MvCamCtrl.NET.MyCamera.MvGvspPixelType.PixelType_Gvsp_Mono8) return;
            if (args.Length < args.Width * args.Height) return;

            try
            {
                using (var bmp = HikCamera.Mono8ToBitmap(args.Data, args.Width, args.Height, args.Length))
                {
                    var grey = new CogImage8Grey(bmp);
                    if (!imageBuff.TryWrite(grey))
                    {
                        ImageTool.DisposeCogImage(grey);
                    }
                }
            }
            catch { }
        }


        /// <summary>单次只显示：直接转图并触发 SingleDisplayReady，不经过队列、不启动消费循环。</summary>
        public void AddSingleDisplay(CameraFrameEventArgs args)
        {
            if (args == null || args.Data == null) return;
            if (args.Width <= 0 || args.Height <= 0 || args.Length <= 0) return;
            if (args.PixelType != (uint)MvCamCtrl.NET.MyCamera.MvGvspPixelType.PixelType_Gvsp_Mono8) return;
            if (args.Length < args.Width * args.Height) return;

            try
            {
                using (var bmp = HikCamera.Mono8ToBitmap(args.Data, args.Width, args.Height, args.Length))
                {
                    var grey = new CogImage8Grey(bmp);
                    SingleDisplayReady?.Invoke(grey);
                }
            }
            catch { }
        }

        public void Dispose()
        {
            StopDetect();
            StopLiveShow();

            while (imageBuff.TryRead(out ICogImage img))
            {
                if (img != null) ImageTool.DisposeCogImage(img);
            }

            while (ResultUIShow.TryRead(out VisionResult r))
            {
                r?.Dispose();
            }

            imageBuff.ClearAndComplete();
            _liveImageBuff.ClearAndComplete();
            ResultUIShow.ClearAndComplete();
        }


        public void ProcessTrigger() 
        {
            camera.RegisteredHImage(AddImg);
            camera.TriggerSoftware();
        }


     
    }
}
