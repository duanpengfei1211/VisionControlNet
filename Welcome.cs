using Common;
using Sunny.UI;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using VisionControlNet;
using VisionControlNet.camera;
using VisionControlNet.Common.PLC;
using VisionControlNet.Model;
using VisionControlNet.Tool;
using VisionControlNet.Vision;
using static Common.EnumHelpTool;
using static VisionControlNet.Vision.VisionProcess;

namespace VisionNet2._0
{
    public partial class Welcome : UIForm
    {
        public static Welcome thisForm;
        public Welcome()
        {
            InitializeComponent();
            LanguageTool.InitLanguage();
            uiProgressIndicator1.Active = true;
            CloseBtn.Visible = false;

        }
        /// <summary>
        /// 单例模式(同时只允许打开一个窗口)
        /// </summary>
        /// <param name="isActive">是否触发窗体</param>
        public static Welcome GetInstance(bool isActive = true)
        {
            //是否自动创建 不自动创建时
            if (thisForm == null || thisForm.IsDisposed)
            {
                //窗口首次打开 或者 被关闭后再次打开
                thisForm = new Welcome();
            }
            else
            {
                if (isActive)
                {
                    //窗体设置焦点
                    thisForm.Activate();
                    //正常显示窗体
                    thisForm.WindowState = FormWindowState.Normal;
                }
            }
            return thisForm;
        }
        public delegate void UpdataProcessBarOk(UILabel processLab, UIPanel label, UIProcessBar processBar, int value, string str);
        public UpdataProcessBarOk updataProcessBarOk = new UpdataProcessBarOk((UILabel processLab, UIPanel label, UIProcessBar processBar, int value, string str) =>
        {
            processLab.Text = value.ToString() + "%";
            label.Text = str;
            processBar.Value = value;
        });
        public delegate void UpdataProcessBarNG(UILabel processLab, UIPanel label, UIProcessBar processBar, UIProgressIndicator uIRoundProcess, UISymbolButton btn, int value, string str);
        public UpdataProcessBarNG updataProcessBarNg = new UpdataProcessBarNG((UILabel processLab, UIPanel panel, UIProcessBar processBar, UIProgressIndicator uIProcessInd, UISymbolButton btn, int value, string str) =>
        {
            processLab.Text = value.ToString() + "%";
            processLab.ForeColor = Color.OrangeRed;
            processBar.BackColor = Color.OrangeRed;
            processBar.RectColor = Color.OrangeRed;

            uIProcessInd.ForeColor = Color.OrangeRed;
            panel.ForeColor = Color.OrangeRed;
            panel.Text = str;
            processBar.Value = value;
            btn.Visible = true;
            uIProcessInd.Active = false;


        });
        public async Task processWork()
        {


            //初始化视觉配置文件
            try
            {
                bool result =  VisionConfig.InitVisionConcig();
                if (!result)
                {
                    throw new Exception($"初始化视觉文件异常");
                }
                this.BeginInvoke(updataProcessBarOk, uiLabel4, uiPanel1, uiProcessBar1, 20, LanguageTool.str4);
                await Task.Delay(300);

            }
            catch (Exception ex)
            {
                this.BeginInvoke(updataProcessBarNg, uiLabel4, uiPanel1, uiProcessBar1, uiProgressIndicator1, CloseBtn, 20, LanguageTool.str12);
                LogHelper.Error("初始化视觉文件异常",ex,false,LogHelper.LogModule.Machine);
                return;

            }
            //初始化配置文件
            try
            {
                SettingConfig.InitSettingConfig();
                this.BeginInvoke(updataProcessBarOk, uiLabel4, uiPanel1, uiProcessBar1, 40, LanguageTool.str6);
                await Task.Delay(300);
            }
            catch (Exception ex)
            {
                this.BeginInvoke(updataProcessBarNg, uiLabel4, uiPanel1, uiProcessBar1, uiProgressIndicator1, CloseBtn, 40, LanguageTool.str14);
                LogHelper.Error("初始化配置文件异常", ex, false, LogHelper.LogModule.Machine);
                return;
            }
            try
            {
                //初始化相机
                GlobalVariables._camera.Clear();
                GlobalVariables._VisionTools.Clear();
                for (int i = 0; i < GlobalVariables.CameraNum; i++)
                {
                    GlobalVariables._camera.Add(new HikCamera(i, $"Camera{i+1}"));
                    if (GlobalVariables._camera[i].ReadSN())
                    {

                        if (await Task.Run(() => GlobalVariables._camera[i].Connect()) != 0)
                        {
                            // 首次连接失败：可再走一次 RecoverAsync 重试，或记录日志继续
                            LogHelper.Error($"连接相机异常:{GlobalVariables._camera[i].CameraName}");

                            //
                        }
                    }
                    else 
                    {
                        throw new Exception($"读取相机序列号异常：{GlobalVariables._camera[i].CameraName}");
                    }
                }
                GlobalVariables._VisionTools.Add(new CameraProcess(GlobalVariables._camera[0], new VisionLeadProcess(VisionConfig.VisionTool, VisionConfig.cogTransform2D)));
                GlobalVariables._VisionTools.Add(new CameraProcess(GlobalVariables._camera[1], new VisionRecheckProcess(VisionConfig.recheckTool)));

                this.BeginInvoke(updataProcessBarOk, uiLabel4, uiPanel1, uiProcessBar1, 60, LanguageTool.str);
                await Task.Delay(300);
            }
            catch (Exception ex)
            {

                this.BeginInvoke(updataProcessBarNg, uiLabel4, uiPanel1, uiProcessBar1, uiProgressIndicator1, CloseBtn, 60, LanguageTool.str9);
                LogHelper.Error("初始化相机异常", ex, false, LogHelper.LogModule.Machine);
                return;
            }
            //初始化数据库
            try
            {
                //Program.sqlStatus = SQLConfig.InitSql();
                this.BeginInvoke(updataProcessBarOk, uiLabel4, uiPanel1, uiProcessBar1, 80, LanguageTool.str7);
                await Task.Delay(300);
            }
            catch (Exception)
            {

                this.BeginInvoke(updataProcessBarNg, uiLabel4, uiPanel1, uiProcessBar1, uiProgressIndicator1, CloseBtn, 80, LanguageTool.str11);
                return;
            }
            //初始化PLC
            try
            {
                InitDirDeviceControl();
                GlobalVariables.basePLC = PLCFunction.CreatePLC(PLCType.ModbusTcp);
                bool plcResult = await GlobalVariables.basePLC.Connect(GlobalVariables.UpdateDeviceState);
                if (plcResult)
                {
                    this.BeginInvoke(updataProcessBarOk, uiLabel4, uiPanel1, uiProcessBar1, 100, LanguageTool.str8);

                }
                else 
                {
                    throw new Exception($"PLC连接异常:{GlobalVariables.basePLC.IP}");
                }
            }
            catch (Exception ex)
            {

                this.BeginInvoke(updataProcessBarNg, uiLabel4, uiPanel1, uiProcessBar1, uiProgressIndicator1, CloseBtn, 100, ex.Message);
                return;
            }


            await Task.Delay(300);
            if (!IsDisposed)
            {
                BeginInvoke(new Action(() =>
                {
                    uiProgressIndicator1.Active = false;
                    DialogResult = DialogResult.OK;
                }));
            }

        }

        /// <summary>
        /// 预先初始化设备状态字典
        /// </summary>
        /// <returns></returns>
        public void InitDirDeviceControl() 
        {
            // 先初始化设备状态字典（避免 PLC 回调时字典为空）
            lock (GlobalVariables.DeviceLock)
            {
                GlobalVariables.DeviceList.Clear();
                foreach (var cam in GlobalVariables._camera)
                {
                    GlobalVariables.DeviceList.Add(new DeviceStatus
                    {
                        Name = cam.CameraName,
                        Light = null,
                        State = cam.isConnected
                    });
                }

                string plcIp = SettingConfig.PlcFile.GetItemValue("baseType", "IPAddress")?.ToString();
                if (!string.IsNullOrWhiteSpace(plcIp))
                {
                    GlobalVariables.DeviceList.Add(new DeviceStatus
                    {
                        Name = plcIp,
                        Light = null,
                        State = false
                    });
                }
            }

        }

        private async void Welcome_Load(object sender, EventArgs e)
        {
            await processWork();
        }

        private void CloseBtn_Click(object sender, EventArgs e)
        {
            this.Close();
        }
    }
}
