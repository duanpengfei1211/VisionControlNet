
using Cognex.VisionPro;
using Common;
using Model;
using MvCamCtrl.NET;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Sunny.UI;
using Sunny.UI.Win32;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Vision.Tool;
using VisionControlNet.camera;
using VisionControlNet.Camera;
using VisionControlNet.Common;
using VisionControlNet.Common.PLC;
using VisionControlNet.Model;
using VisionControlNet.Tool;
using VisionControlNet.Vision;
using VisionNet2._0.Hive;
using static Common.EnumHelpTool;
using IniFile = VisionControlNet.Common.IniFile;

namespace VisionControlNet
{

    public partial class MainForm : UIForm
    {

        #region 基础变量
        public static MainForm thisForm;

        //主流程
        private CancellationTokenSource MainWorkToken;
        private Task MainWoekTask;
        private Task DeleteDataTask;
        private Task DeviceStatusChangeOnTask;
        private Task MachineAlarmTask;
        #endregion

        #region 自定义事件
        /// <summary>
        /// 机台报警事件变更
        /// </summary>
        public event EventHandler<ErrorDataArgs> AlarmChangeEvent;
        #endregion

        ///// <summary>
        ///// 开机，运行中，暂停，异常，重启，复位，离线
        ///// </summary>
        //public enum MachineStatus
        //{
        //    start, running, stopped, error, restart, reset, offline
        //}
        public MainForm()
        {
            InitializeComponent();


        }
        public static MainForm GetInstance(bool active = false)
        {
            if (thisForm == null || thisForm.IsDisposed)
            {
                thisForm = new MainForm();
            }
            else
            {
                if (active)
                {
                    //窗体设置焦点
                    thisForm.Activate();
                    thisForm.StartPosition = FormStartPosition.CenterScreen;

                }
            }
            return thisForm;
        }


        #region 窗体操作

        private async void MainForm_Load(object sender, EventArgs e)
        {
         
            try
            {
                uiTabControlMenu1.SelectedIndex = 1;
                Task.Delay(100).Wait();
                uiTabControlMenu1_SelectedIndexChanged(null, null);
                Task.Delay(100).Wait();
                //默认设置当前页面为软件主页
                uiTabControlMenu1.SelectedIndex = 0;
                uiTabControlMenu1_SelectedIndexChanged(null, null);
                InitData();
                CreateDeviceStatus();

                //相机订阅事件
                // 订阅每台相机的断线/状态事件（异常回调 0x8001 触发时秒级反应）
                foreach (var cam in GlobalVariables._camera)
                {
                    cam.ConnectionLost += (reason) =>
                    {
                        LogHelper.Error($"{cam.CameraName} 断线：{reason}");
                        // 事件在后台线程触发，切 UI 线程更新灯
                        if (!IsDisposed)
                            BeginInvoke(new Action(() => GlobalVariables.UpdateDeviceState(cam.CameraName, false)));
                    };

                    cam.StateChanged += (state) =>
                    {
                        if (!IsDisposed)
                            BeginInvoke(new Action(() =>
                                GlobalVariables.UpdateDeviceState(cam.CameraName, state == CameraConnState.Online)));
                    };
                }
                MainForm.GetInstance(false).AlarmChangeEvent += AlertWarningForm.GetIntanse().AlarmChange;
                IOEvent.Start();
                //开启所有的监听线程
                InitalizeTask();
                LogHelper.Info("程序已经开启",null, showUi: true, LogHelper.LogModule.Machine);

            }
            catch (Exception ex)
            {
                LogHelper.Error("程序开启异常", ex, showUi: true, LogHelper.LogModule.Machine);
            }



        }
        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.WindowsShutDown || MessageBox.Show("确定要退出吗？", "", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
            {
                e.Cancel = false;
                try
                {
                    //关闭相机资源
                    foreach (var item in GlobalVariables. _camera)
                    {
                        item.StopGrab();
                        item.Close();
                    }
                    //关闭线程
                    CloseThreadTask();
                    ////关闭程序正在使用的资源
                    //if (HomePage.GetInstance().MachineStatusBool)
                    //{
                    //    CloseThreadTask();
                    //}
                    //LogTool.AddMahcineLog("软件关闭", false);
                    //ModbusTcpTool.Close(out string mes);
                    //LogTool.CloseLog();

                    LogHelper.Error("软件关闭",null, showUi: true, LogHelper.LogModule.Machine);
                   
                }
                catch (Exception)
                {


                }
            }
            else
            {
                e.Cancel = true;
            }
        }

        private void MainForm_Resize(object sender, EventArgs e)
        {

        }
        private void LoginBtn_Click(object sender, EventArgs e)
        {
            //LoginForm.GetInstance().ShowDialog();
        }

        #endregion

        #region 自定义方法


        /// <summary>
        /// 根据实时情况添加状态指示灯信息，相机 PLC 光源等
        /// </summary>
        private void CreateDeviceStatus() 
        {
            try
            {
                //四个格子，可以放置两个设备的状态与信息  取用80个像素为每个格子的大小，每个设备对象需要两个格子
                DeviceStatusPanel.SuspendLayout();
                DeviceStatusPanel.Dock = DockStyle.Left;
                //先判断相机  PLC 光源对象有多少个
                DeviceStatusPanel.Controls.Clear();
                const int cellWidth = 75;
                int count = GlobalVariables._camera.Count +1;
                DeviceStatusPanel.AutoSize = true;
                DeviceStatusPanel.ColumnCount = count * 2;
                DeviceStatusPanel.Size = new Size(count * 2 * cellWidth, DeviceStatusPanel.Height);
                DeviceStatusPanel.Width =count * 2 * cellWidth;
                DeviceStatusPanel.RowCount = 1;
                DeviceStatusPanel.ForeColor = Color.FromArgb(232, 238, 247);
                DeviceStatusPanel.ColumnStyles.Clear();
                for (int i = 0; i < count; i++)
                {
                    // 名称格
                    DeviceStatusPanel.ColumnStyles.Add(
                        new ColumnStyle(SizeType.Percent, 33.33f));

                    // 状态灯格
                    DeviceStatusPanel.ColumnStyles.Add(
                        new ColumnStyle(SizeType.Percent, 16.67f));
                }
                DeviceStatusPanel.RowStyles.Clear();
                DeviceStatusPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

                //先相机  再PLC
                for (int i = 0; i < count; i++)
                {
                    int nameColumn = i * 2;
                    int lightColumn = i * 2 + 1;
                    UILabel label;

                    if (i == count-1)
                    {
                        label = new UILabel
                        {
                            Text = GlobalVariables.basePLC.IP,
                            Dock = DockStyle.Fill,
                            ForeColor = Color.FromArgb(232, 238, 247),
                            TextAlign = ContentAlignment.MiddleCenter,
                            //Margin = new Padding(3)
                        };
                    }
                    else 
                    {
                        label = new UILabel
                        {
                            Text = GlobalVariables._camera[i].CameraName ?? $"相机{i + 1}",
                            Dock = DockStyle.Fill,
                            ForeColor = Color.FromArgb(232, 238, 247),
                            TextAlign = ContentAlignment.MiddleCenter,
                            //Margin = new Padding(3)
                        };

                    }
                        
                    UILight light = new UILight
                    {
                        OffColor = Color.Red,
                        State = UILightState.Off,
                        // Dock = DockStyle.Fill,
                        //Margin = new Padding(3)
                    };

                    DeviceStatusPanel.Controls.Add(label, nameColumn, 0);
                    DeviceStatusPanel.Controls.Add(light, lightColumn, 0);
                    lock (GlobalVariables.DeviceLock)
                    {
                        var dev = GlobalVariables.DeviceList.FirstOrDefault(d => d.Name == label.Text);
                        if (dev != null)
                        {
                            dev.Light = light;
                            light.State = dev.State ? UILightState.On : UILightState.Off;
                        }
                        else
                        {
                            GlobalVariables.DeviceList.Add(new DeviceStatus
                            {
                                Name = label.Text,
                                Light = light,
                                State = false
                            });
                        }

                    }
                       

                }

                
               
            }
            catch (Exception ex)
            {
                LogHelper.Error("创建设备状态失败",ex);

            }
            finally 
            {
                DeviceStatusPanel.ResumeLayout(true);
            }
           
        }   
        /// <summary>
        ///  将TimeSpan格式化为“xx天xx小时xx分钟xx秒”
        /// </summary>
        /// <param name="ts"></param>
        /// <returns></returns>
        private string FormatTimeSpan(TimeSpan ts)
        {
            try
            {
                // 总天数（可能超过30天，不限制）
                int days = (int)ts.TotalDays;
                int hours = ts.Hours;
                int minutes = ts.Minutes;
                int seconds = ts.Seconds;

                // 由于TotalDays取整，可能丢失精度，但显示完整天数、小时、分钟、秒足够了。
                return $"{days}天{hours}小时{minutes}分钟{seconds}秒";
            }
            catch (Exception)
            {

                return "";
            }

        }
        /// <summary>
        /// 更新窗体权限状态
        /// </summary>
        /// <param name="login"></param>
        private void UpdataFormStatus(bool login)
        {
            if (InvokeRequired)
            {
                this.BeginInvoke(new Action<bool>(UpdataFormStatus), login);
                return;
            }

            if (login)
            {

                //uiTabControlMenu1.Enabled = true;
             
                ((Control)Setting).Enabled = true;
                userInfo.Text = "工程师";
            }
            else
            {
                //uiTabControlMenu1.Enabled = false;

              
                ((Control)Setting).Enabled = false;
                userInfo.Text = "未登录";
            }
        }


        /// <summary>
        /// 用户点击选项卡时
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void uiTabControlMenu1_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (uiTabControlMenu1.SelectedIndex == 0)
            {
                HomePage temp = HomePage.GetInstance();
                temp.Parent = Main;
                temp.Dock = DockStyle.Fill;
                temp.Show();
            }
            else if (uiTabControlMenu1.SelectedIndex == 1)
            {
                SettingPage temp = SettingPage.GetInstance();
                temp.Parent = Setting;
                temp.Dock = DockStyle.Fill;
                temp.Show();
            }
            else if (uiTabControlMenu1.SelectedIndex == 2)
            {
               

            }
        }

        /// <summary>
        /// 程序运行定时器
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void uiMillisecondTimer1_Tick(object sender, EventArgs e)
        {
            //if (_stopwatch.IsRunning)
            //{
            //    TimeSpan elapsed = _stopwatch.Elapsed;
            //    // 格式化：xx天xx小时xx分钟xx秒
            //    string formatted = FormatTimeSpan(elapsed);
            //    RunTime.Invoke(new Action(() =>
            //    {
            //        RunTime.Text = $"{formatted}";

            //    }));
            //}
        }

        /// <summary>
        /// 初始化后台线程
        /// </summary>
        public void InitalizeTask()
        {
            try
            {
                //主运行线程
                MainWorkToken = new CancellationTokenSource();

                //删除数据线程
                DeleteDataTask = Task.Run(() => Task_DeleteData(MainWorkToken.Token), MainWorkToken.Token);
                DeviceStatusChangeOnTask = Task.Run(() => Task_StatusChange(MainWorkToken.Token), MainWorkToken.Token);
                MachineAlarmTask = Task.Run(() => Task_MachineAlarm(MainWorkToken.Token), MainWorkToken.Token);
                MainWoekTask = Task.Run(() => Task_MainWork(MainWorkToken.Token), MainWorkToken.Token);

                LogHelper.Info("软件开启监听线程",null,true);
            }
            catch (Exception ex)
            {
                LogHelper.Error($"软件开启监听线程异常{ex.Message}",ex,true);
            }


        }
        /// <summary>
        /// 关闭后台Task线程
        /// </summary>
        public void CloseThreadTask()
        {
            try
            {
                MainWorkToken?.Cancel();

                try
                {
                    DeleteDataTask?.Wait(1000);
                    DeviceStatusChangeOnTask?.Wait(1000);
                    MachineAlarmTask?.Wait(1000);
                    MainWoekTask?.Wait(500);
                }
                catch { }
                MainWorkToken?.Dispose();
                DeleteDataTask?.Dispose();
                DeviceStatusChangeOnTask?.Dispose();
                MachineAlarmTask?.Dispose();
                MainWoekTask?.Dispose();
                MainWorkToken = null;





                LogHelper.Info("软件关闭监听线程");
            }
            catch (Exception ex)
            {

                LogHelper.Error($"软件关闭监听线程失败:{ex.Message}");
            }
        }

        /// <summary>
        /// 初始化PLC对象
        /// </summary>
        public void InitalizePlc()
        {
            try
            {
                //初始化PLC
                //if (ModbusTcpTool.Init(SettingConfig.PlcFile.GetItemValue("baseType", "IPAddress"), Convert.ToInt32(SettingConfig.PlcFile.GetItemValue("baseType", "PortAddress"))))
                //{
                //    bool PLCStatus = ModbusTcpTool.Connect(out string str);
                //    //更新PLC连接状态指示灯
                //    UpdateLightStatus(LightType.PLC, PLCStatus);
                //    if (PLCStatus)
                //    {
                //        LogTool.AddMahcineLog("初始化PLC成功");
                //    }
                //    else
                //    {
                //        LogTool.AddMahcineLog("初始化PLC失败");
                //    }

                //}
            }
            catch (Exception ex)
            {

               // LogTool.AddMahcineLog($"初始化PLC失败:{ex.Message}");
            }

        }

        public void InitData() 
        {
            //  "CamSN", "CCD" + CameraIndex + "_" + CameraName, "", _cameraConfigPath);
            IniFile.GetOCRData("OCR",Path.Combine(Application.StartupPath,"Data", "OCR.ini"),out GlobalVariables.Ocr);


        }

        /// <summary>
        /// 机台报警事件变更
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="isAlarm"></param>
        /// <param name="ErrorCode"></param>
        /// <param name="ErrorStr"></param>
        /// <param name="ErrorMetail"></param>
        public void alarmChangeEvent(bool isAlarm,string ErrorCode,string ErrorStr,string ErrorMetail) 
        {
            if (InvokeRequired)
            {
                this.BeginInvoke(new Action<bool, string, string, string>(alarmChangeEvent), isAlarm, ErrorCode, ErrorStr, ErrorMetail);
                return;
            }

            var data = new ErrorDataArgs
            {
                isAlarm = isAlarm,
                AlarmTime = DateTime.Now,
                AlarmCode = ErrorCode,
                AlarmStr = ErrorStr,
                AlarmMetail = ErrorMetail,
            };
            //
            AlarmChangeEvent?.Invoke(this,data);
        }

        #endregion


        #region 线程

        /// <summary>
        /// 定期删除数据线程
        /// </summary>
        private async Task Task_DeleteData(CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(10000, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {

                    if (!int.TryParse(SettingConfig.BaseInfo.GetItemValue("baseType", "SaveLogDay"),out int keepDays) || keepDays < 0)
                    {
                        LogHelper.Error("获取保存数据天数异常");
                        await Task.Delay(1000 * 60 * 10, cancellationToken);
                        continue;
                    }

                    string LogRoot = SettingConfig.BaseInfo.GetItemValue("baseType", "LogPath")?.ToString();
                    if (string.IsNullOrWhiteSpace(LogRoot) || !Directory.Exists(LogRoot))
                    {
                        LogHelper.Error("获取日志路径异常");
                        await Task.Delay(1000 * 60 * 10, cancellationToken);
                        continue;
                    }

                    DateTime expireTime = DateTime.Now.AddDays(-keepDays);
                    string[] dirs = Directory.GetDirectories(LogRoot);
                    foreach (var item in dirs)
                    {
                        if (DateTime.TryParseExact(Path.GetFileName(item),"yyyyMMdd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out DateTime date) &&date < expireTime)
                        {
                            try
                            {
                                Directory.Delete(item, true);
                                LogHelper.Info($"自动删除日志成功:{item}");
                            }
                            catch (Exception ex)
                            {
                                LogHelper.Error($"删除日志目录失败:{item},{ex.Message}");
                            }
                        }
                    }
                    try
                    {
                        await Task.Delay(1000 * 60 * 10, cancellationToken);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
                catch (Exception ex)
                {
                    LogHelper.Error($"删除日志线程异常:{ex.Message}");
                }
            }
        }
        /// <summary>
        /// 设备状态监听线程
        /// </summary>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        private async Task Task_StatusChange(CancellationToken cancellationToken)
        {
            try { await Task.Delay(50, cancellationToken); }
            catch (OperationCanceledException) { return; }

            while (!cancellationToken.IsCancellationRequested)
            {
            try
            {
                    foreach (var item in GlobalVariables._camera)
                    {
                        int alive = item.CheckAlive();
                        if (alive == 0) continue;   // 状态灯已由事件维护，这里什么都不做

                        LogHelper.Error($"{item.CameraName}连接异常, code={alive}");

                        int ret;
                        try 
                        {
                            ret = await item.RecoverAsync(cancellationToken); 
                        }
                        catch (OperationCanceledException)
                        {
                            return;
                        }

                        if (ret == MyCamera.MV_OK)
                        {
                            GlobalVariables.UpdateDeviceState(item.CameraName, true);
                            LogHelper.Info($"重连相机成功:{item.CameraName}");

                        }     
                        else if (ret == -100)
                            LogHelper.Warn($"{item.CameraName}正在重连中，跳过");
                        else 
                            LogHelper.Error($"重连相机失败:{item.CameraName}, err={ret}");
                    }

              
                    try
                    {
                        await Task.Delay(2000, cancellationToken);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    LogHelper.Error($"设备状态监听线程异常:{ex.Message}");
                    try { await Task.Delay(2000, cancellationToken); } catch { break; }
                }


            }
        }

        /// <summary>
        /// 主工作线程
        /// </summary>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>

        private async Task Task_MainWork(CancellationToken cancellationToken) 
        {
            try { await Task.Delay(50, cancellationToken); }
            catch (OperationCanceledException) { return; }


            while (!cancellationToken.IsCancellationRequested) 
            {
                try
                {
                    uint? CameraResult =  GlobalVariables.basePLC.ReadUInt32(PlcAddress.D200,false);
                    if (CameraResult.HasValue && CameraResult == 1)
                    {
                        LogHelper.Info($"接收PLC发送触发拍照信号{PlcAddress.D200}：{CameraResult}");
                        GlobalVariables.basePLC.WritePLCInt(PlcAddress.D200, 0, false);
                        LogHelper.Info($"写回触发拍照信号{PlcAddress.D200}：{0}");
                        //触发相机拍照
                        _ = Task.Run(() =>
                        {
                            GlobalVariables._VisionTools[0].ProcessTrigger();
                        });
                    }

                    uint? MachineResult = GlobalVariables.basePLC.ReadUInt32(PlcAddress.D300, false);
                    if (MachineResult.HasValue && MachineResult == 1)
                    {
                        LogHelper.Info($"接收PLC发送机台初始化信号{PlcAddress.D300}：{MachineResult}");
                        GlobalVariables.basePLC.WritePLCInt(PlcAddress.D300, 0, false);
                        LogHelper.Info($"写回机台初始化信号{PlcAddress.D300}：{0}");
                        ////触发相机拍照
                        //_ = Task.Run(() =>
                        //{
                        //    GlobalVariables._VisionTools[0].ProcessTrigger();
                        //});
                    }

                }
                catch (OperationCanceledException e)
                {
                    LogHelper.Error($"执行异常:{e.Message}");
                    break; 
                }
                catch (Exception ex)
                {
                    LogHelper.Error($"主线程监听异常:{ex.Message}");
                    try { await Task.Delay(500, cancellationToken); } catch { break; }
                }

                try { await Task.Delay(50, cancellationToken); }
                catch (OperationCanceledException) { return; }
            }
        }


        private async Task Task_MachineAlarm(CancellationToken cancellationToken) 
        {
            try { await Task.Delay(50, cancellationToken); }
            catch (OperationCanceledException) { return; }
            ConcurrentDictionary<string, ErrorDataMode> errorDataMap;
            try
            {
               errorDataMap = HiveErrorConfig.GetInstance().errorConfigMap;
            }
            catch (Exception ex)
            {

                LogHelper.Error($"初始化报警数据异常:{ex.Message}");
                return;
            }
       
            List<string> tempSubErrorDataCodeList = new List<string>();  //当前未报警的报警类型
            while (!cancellationToken.IsCancellationRequested) 
            {
                try
                {

                    //循环监听PLC报警地址
                    foreach (var key in errorDataMap.Keys)
                    {
                        uint? value = GlobalVariables.basePLC.ReadUInt32(key,false);
                        //如果报警地址为true，则上传报警数据
                        if (value.HasValue &&value == 1)
                        {
                            //将报警类型加入当前未报警的报警类型中，如果当前已经有了改报警 不重复添加数据，只刷新弹窗
                            if (!tempSubErrorDataCodeList.Contains(errorDataMap[key].message))
                            {
                                tempSubErrorDataCodeList.Add(errorDataMap[key].message);
                                LogHelper.Error($"收到报警地址:{key},数据：{value}",Color:false);
                            }
                            
                            this.BeginInvoke(new Action<bool, string, string, string>(alarmChangeEvent), true, errorDataMap[key].code, errorDataMap[key].message, errorDataMap[key].Error_detail);
                            //await Task.Run(() =>
                            //{
                            //    //上传机台报警数据
                            //   MesTool.AddMahcineErrorData(errorConfigMap[key]);
                            //});
                        }
                        //如果报警地址为false，并且当前已报警的报警类型中包含该报警类型，则说明报警已清除
                        else if (value.HasValue && value == 0 && tempSubErrorDataCodeList.Contains(errorDataMap[key].message))
                        {
                            //将报警类型从当前已报警的报警类型中移除
                            this.BeginInvoke(new Action<bool, string, string, string>(alarmChangeEvent), false, errorDataMap[key].code, errorDataMap[key].message, errorDataMap[key].Error_detail);
                            tempSubErrorDataCodeList.Remove(errorDataMap[key].message);

                            LogHelper.Error($"报警地址:{key},报警信息:{errorDataMap[key].message},报警已清除");
                        }

                    }
                }
                catch (Exception ex)
                {
                    LogHelper.Error($"监听机台报警线程异常:{ex.Message}");

                }
                try { await Task.Delay(50, cancellationToken); }
                catch (OperationCanceledException) { return; }

            }
        }

        ///// <summary>
        ///// 监听异常报警线程
        ///// </summary>
        //private async void Thread_MachineErrorData(CancellationToken cancellationToken)
        //{
        //    try
        //    {
        //        //初始化报警配置数据
        //        try
        //        {
        //            ErrorPLCDataConfig.GetInstance().LoadFromExcel();
        //        }
        //        catch (Exception ex)
        //        {
        //            LogTool.AddMahcineLog($"报警配置加载失败: {ex.Message}");
        //            return;
        //        }


        //        await Task.Delay(500);
        //        subTempListError.Clear();
        //        //初始化报警配置Map
        //        ConcurrentDictionary<string, string> errorConfigMap = ErrorPLCDataConfig.GetInstance()._map;
        //        //当前未报警的报警类型
        //        List<string> tempSubErrorDataCodeList = new List<string>();
        //        while (!cancellationToken.IsCancellationRequested)
        //        {
        //            try
        //            {

        //                //循环监听PLC报警地址
        //                foreach (var key in errorConfigMap.Keys)
        //                {
        //                    if (ModbusTcpTool.ReadBool(key, out bool value, out string err))
        //                    {
        //                        //如果报警地址为true，并且当前未报警的报警类型中不包含该报警类型，则上传报警数据
        //                        if (value == true && !tempSubErrorDataCodeList.Contains(errorConfigMap[key]))
        //                        {
        //                            //将报警类型加入当前已报警的报警类型中
        //                            tempSubErrorDataCodeList.Add(errorConfigMap[key]);
        //                            LogTool.AddMahcineLog($"收到报警地址:{key},数据：{value}");
        //                            await Task.Run(() =>
        //                            {
        //                                //上传机台报警数据
        //                                MesTool.AddMahcineErrorData(errorConfigMap[key]);
        //                            });
        //                        }
        //                        //如果报警地址为false，并且当前已报警的报警类型中包含该报警类型，则说明报警已清除
        //                        else if (value == false && tempSubErrorDataCodeList.Contains(errorConfigMap[key]))
        //                        {
        //                            subTempListError.Add(new ErrorData()
        //                            {
        //                                StartTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:sss"),
        //                                EndTime = DateTime.Now.AddMinutes(1).ToString("yyyy-MM-dd HH:mm:sss"),
        //                                ErrorMetail = errorConfigMap[key]
        //                            });
        //                            //将报警类型从当前已报警的报警类型中移除
        //                            tempSubErrorDataCodeList.Remove(errorConfigMap[key]);

        //                            LogTool.AddMahcineLog($"报警地址:{key},报警信息:{errorConfigMap[key]},报警已清除");
        //                        }
        //                    }
        //                }
        //            }
        //            catch (Exception ex)
        //            {
        //                LogTool.AddMahcineLog($"监听机台报警线程异常:{ex.Message}");

        //            }
        //            await Task.Delay(30);
        //        }
        //    }
        //    catch (Exception ex)
        //    {
        //        LogTool.AddMahcineLog($"监听机台报警线程异常:{ex.Message}");

        //    }

        //}
        #endregion

    }



}
