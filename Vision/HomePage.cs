using CLongConfig;
using Cognex.VisionPro.CalibFix;
using Common;
using Sunny.UI;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Security.Authentication;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Vision;
using VisionControlNet.Tool;
using VisionProControl;
using VisionProControlDLL;

namespace VisionControlNet.Vision
{
    public partial class HomePage : UIPage
    {

        private static HomePage thisPage;


        #region 基础变量

        /// <summary>
        /// 是否打开日志区域
        /// </summary>
        private bool _logOpen;

        /// <summary>
        /// 获取日志区域的高度   整个页面的30%
        /// </summary>
        private int LogHeight { get { return Convert.ToInt32(this.Height * 0.3); } }

        private static readonly Process _proc = Process.GetCurrentProcess();
        /// <summary>
        /// 返回当前程序**私有提交内存**
        /// </summary>
        private string returnPrivateMemorySize64
        {
            get
            {
                double mb = _proc.PrivateMemorySize64 / 1024.0 / 1024.0;
                return mb.ToString("F2") + " MB";
            }
        }
    
        private UIMillisecondTimer UIMillisecondTimer;

        #endregion

        public HomePage()
        {
            InitializeComponent();
        }

        public static HomePage GetInstance(bool active = false)
        {
            if (thisPage == null || thisPage.IsDisposed)
            {
                thisPage = new HomePage();
            }
            else
            {
                if (active)
                {
                    //窗体设置焦点
                    thisPage.Activate();
                    thisPage.StartPosition = FormStartPosition.CenterScreen;
                }
            }
            return thisPage;
        }


        /// <summary>
        /// 初始化界面控件属性
        /// </summary>
        public void InitControl()
        {
            PanelContent.SizeChanged += PanelContent_SizeChanged;
            TabPanel.SizeChanged += TabPanel_SizeChanged;
            InitCameraArea();
            //InitVisionArea();
        }

        /// <summary>
        /// 初始化相机展示区域
        /// </summary>
        private void InitCameraArea() 
        {
            GlobalVariables.DirControl.Clear();
            //设置相机展示区
            int num = GlobalVariables._camera.Count;
            if (num <= 0)
            {
                //没有相机，清空
                CamereaContent.Controls.Clear();
                CamereaContent.RowCount = 0;
                CamereaContent.ColumnCount = 0;
                return;
            }

            int columns;
            int rows;

            if (num == 1)
            {
                columns = 1;
                rows = 1;
            }
            else if (num == 2)
            {
                columns = 2;
                rows = 1;
            }
            else
            {
                //向上取整开方
                columns = (int)Math.Ceiling(Math.Sqrt(num));
                rows = (int)Math.Ceiling((double)num / columns);
            }
            CamereaContent.SuspendLayout();
            CamereaContent.Controls.Clear();
            CamereaContent.ColumnCount = columns;
            CamereaContent.RowCount = rows;

            CamereaContent.ColumnStyles.Clear();
            CamereaContent.RowStyles.Clear();

            //每列平均
            for (int i = 0; i < columns; i++)
            {
                CamereaContent.ColumnStyles.Add(
                    new ColumnStyle(SizeType.Percent, 100f / columns));
            }

            //每行平均
            for (int i = 0; i < rows; i++)
            {
                CamereaContent.RowStyles.Add(
                    new RowStyle(SizeType.Percent, 100f / rows));
            }

            //添加相机显示控件,同步设置显示控件参数
            for (int i = 0; i < num; i++)
            {
                var control = new VisionProControlV3();
                if (control == null) continue;

                control.Dock = DockStyle.Fill;
                CamereaContent.Controls.Add(control, i % columns, i / columns);

                control.SetInit(GlobalVariables._camera[i],$"显示控件：{i+1}", GlobalVariables._VisionTools[i]);
                 GlobalVariables.DirControl.TryAdd(GlobalVariables._camera[i].SerialNumber, control);
            }
            CamereaContent.ResumeLayout(true);
        }

        /// <summary>
        /// 初始化视觉展示数据区域
        /// </summary>
        //private void InitVisionArea()
        //{
        //    VisionDataView.Enabled = true;
        //    VisionDataView.RowCount = GlobalVariables.VisionDataShow.Count();
        //    VisionDataView.ColumnCount = 2;
        //    VisionDataView.RowHeadersVisible = false;
        //    VisionDataView.ColumnHeadersVisible = false;
        //    VisionDataView.ForeColor = Color.FromArgb(34, 60, 87);
        //    VisionDataView.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        //    //VisionDataView.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;

        //    for (int i = 0; i < VisionDataView.RowCount; i++)
        //    {
        //        VisionDataView.Rows[i].Height = VisionDataView.Height / VisionDataView.RowCount;
        //        if (i < VisionDataView.ColumnCount)
        //        {
        //            VisionDataView.Columns[i].Width = VisionDataView.Width / VisionDataView.ColumnCount;
        //        }
        //        VisionDataView.Rows[i].Cells[0].Value = GlobalVariables.VisionDataShow[i];
        //    }
        //}

        private void HomePage_Load(object sender, EventArgs e)
        {
            try
            {
                InitControl();
                //订阅日志事件
                LogHelper.LogEvent += ShowLog;

                UIMillisecondTimer = new UIMillisecondTimer();
                UIMillisecondTimer.Interval = 1000;
                UIMillisecondTimer.Tick += UIMillisecondTimer_Tick;
                UIMillisecondTimer.Start();

                UpdateSwInfo();
            }
            catch (Exception ex)
            {

               
            }
            
        }

        private void UIMillisecondTimer_Tick(object sender, EventArgs e)
        {
          
            if (InvokeRequired)
            {
                this.BeginInvoke(new Action<object, EventArgs>(UIMillisecondTimer_Tick), sender,e);
                return;
            }
            _proc.Refresh();
            SW_Usage.Text = returnPrivateMemorySize64;
        }

        private void ShowLogView_Btn_Click(object sender, EventArgs e)
        {
            _logOpen = !_logOpen;
            TabPanel.RowStyles[1].Height = _logOpen ? LogHeight : 0;

            // 立即重新布局
            TabPanel.PerformLayout();
            TabPanel.Refresh();

            // 等本轮布局完成后再移动按钮
            BeginInvoke(new Action(ScaleControlLocation));

            LogHelper.Info("手动切换日志区域中", null, showUi: true, LogHelper.LogModule.Machine);
        }


        #region 自定义方法
        /// <summary>
        /// 重新计算展示控件的位置
        /// </summary>
        private void ScaleControlLocation()
        {
            //获取当前内容区的宽高
            int w = uiPanel1.Width;
            int h = uiPanel1.Height;

            //获取展示日志按钮的宽高
            int btn_w = ShowLogView_Btn.Width;
            int btn_h = ShowLogView_Btn.Height;
            const int margin = 5;
            //重新计算坐标 --永远都在PanelContent区域的左下角
            int now_x = w - btn_w - margin; //预留5边距
            int now_y = h - btn_h - margin;

            ShowLogView_Btn.Location = new Point(now_x, now_y);
            ShowLogView_Btn.Size = new Size(Convert.ToInt32(w*0.3), Convert.ToInt32(h * 0.25));



            
        }

        private void PanelContent_SizeChanged(object sender, EventArgs e)
        {
            ScaleControlLocation();
        }

        private void TabPanel_SizeChanged(object sender, EventArgs e)
        {
            ScaleControlLocation();
        }

        /// <summary>日志显示</summary>
        /// <param name="time">日志时间</param>
        /// <param name="log">日志内容</param>
        /// <param name="result">true=红色（原逻辑），false=绿色</param>
        private void ShowLog(DateTime time, string log, bool result)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                if (!IsHandleCreated) return;
                BeginInvoke(new Action<DateTime, string, bool>(ShowLog), time, log, result);
                return;
            }
            // 暂停重绘
            LogText.BeginUpdate();           
            try
            {
                if (LogText.Items.Count >= 50)
                    LogText.Items.RemoveAt(0);

                // 第 1 列：时间
                var item = new ListViewItem(time.ToString("HH:mm:sss:fff"));
                // 第 2 列：日志内容
                item.SubItems.Add(log);
                item.ForeColor = result ? Color.FromArgb(46, 189, 122): Color.FromArgb(229, 83, 75) ;
                LogText.Items.Add(item);
                // 自动滚到最后一行
                if (LogText.Items.Count > 0)
                    LogText.Items[LogText.Items.Count - 1].EnsureVisible();
            }
            finally
            {
                LogText.EndUpdate();
            }
        }


        /// <summary>
        /// 刷新软件相关信息
        /// </summary>
        private void UpdateSwInfo() 
        {
            if (InvokeRequired)
            {
                this.BeginInvoke(new Action(UpdateSwInfo));
                return;
            }

            SW_Version.Text = SettingConfig.BaseInfo.GetItemValue("baseType", "SW_Version")?.ToString() ;
            SW_Path.Text = Environment.CurrentDirectory;
           
        }

        //private void UpdateVisionDataViewLead(bool isLeadOrCheck,VisionResult result) 
        //{
        //    if (result == null) { return; }
        //    if (InvokeRequired)
        //    {
        //        this.BeginInvoke(new Action<bool,VisionResult>(UpdateVisionDataViewLead), isLeadOrCheck,result);
        //        return;
        //    }
        //    //引导的数据从0-3 复检的直接从4开始
        //    int index = isLeadOrCheck == true ? 0 : 4; 
        //    for (int i = index; i < result.Value.Count; i++)
        //    {
        //        if (result.Value.TryGetValue(i.ToString(),out var keyValue))
        //        {
        //            VisionDataView.Rows[i].Cells[1].Value = keyValue.Item1.ToString();
        //            VisionDataView.Rows[i].Cells[1].Style.ForeColor = keyValue.Item2 ==true ?Color.FromArgb(46, 189, 122) : Color.FromArgb(229, 83, 75);
        //        }
              
        //    }

        //}

        #endregion

        private void MachineLogBtn_Click(object sender, EventArgs e)
        {
            //打开设备运行日志路径             
           // FileTool.OpenFolder(CLongConfigManager.GetFile("SaveConfig").GetItemValue("BaseType", "LogSavePath") + @"\Machine Log");
        }

        private void button1_Click(object sender, EventArgs e)
        {
            GlobalVariables.basePLC.WritePLCInt("200",1);
        }
    }


}
