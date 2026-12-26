using CLongConfig;
using Cognex.VisionPro.CalibFix;
using Sunny.UI;
using System;
using System.Collections.Concurrent;
using System.Reflection;
using System.Windows.Forms;
using VisionControlNet.Model;
using VisionControlNet.Tool;
namespace VisionControlNet
{
    public partial class AlertWarningForm : UIForm
    {
        public static AlertWarningForm thisForm;
        /// <summary>
        /// 报警列表
        /// </summary>
        private ConcurrentDictionary<string, ErrorDataArgs> AlarmList = new ConcurrentDictionary<string, ErrorDataArgs>();
        //当前显示的报警项
        private int? currentAlarmSelectIndex;
        public AlertWarningForm()
        {
            InitializeComponent();
        }
        public static AlertWarningForm GetIntanse()
        {
            if (thisForm == null || thisForm.IsDisposed)
            {
                thisForm = new AlertWarningForm();
            }

            thisForm.Activate();
            thisForm.StartPosition = FormStartPosition.CenterScreen;
            return thisForm;
        }



        /// <summary>
        /// 报警变更
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        public void AlarmChange(object sender, ErrorDataArgs e)
        {
            if (InvokeRequired)
            {
                this.BeginInvoke(new Action<object, ErrorDataArgs>(AlarmChange), sender, e);
                return;
            }
            if (e.isAlarm)
            {
                if (AlarmList.TryAdd(e.AlarmStr, e)) //添加成功
                {
                    ListErrorData.Items.Add(e.AlarmStr);
                    if (currentAlarmSelectIndex.HasValue == false || currentAlarmSelectIndex.Value == 0)
                    {
                        ListErrorData.SetSelected(0, true);
                    }
                    else if (currentAlarmSelectIndex.Value>= ListErrorData.Items.Count)
                    {
                        ListErrorData.SetSelected(currentAlarmSelectIndex.Value-1, true);
                    }

                }
  
                //不用的报警信息再刷新窗体 如果报警列表中已经存在该报警，则不刷新，说明之前相同的报警并没有被清除
                if (!this.Visible)
                {
                    this.ShowDialog();
                }
                else if (ListErrorData.Items.Contains(e.AlarmStr))
                {

                    this.Refresh();
                }
            }
            else
            {
                ErrorDataArgs error;
                if (AlarmList.TryRemove(e.AlarmStr, out error)) //移出成功
                {
                    for (int index = 0; index < ListErrorData.Items.Count; index++)
                    {
                        if (ListErrorData.Items[index].ToString() == e.AlarmStr)
                        {
                            ListErrorData.Items.RemoveAt(index);
                            if (ListErrorData.Items.Count > 0 && (currentAlarmSelectIndex.HasValue == false
                                 || currentAlarmSelectIndex.Value == -1 || currentAlarmSelectIndex.Value == index))
                            {
                                ListErrorData.SelectedIndex = 0;
                            }
                            this.AlarmClose(sender);
                            break;
                        }
                    }
                 }
            }
        }
        /// <summary>
        /// 报警关闭
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void AlarmClose(object sender)
        {
            if (InvokeRequired)
            {
                this.BeginInvoke(new Action<object>(AlarmClose), sender);
                return;
            }
            if (!IsHandleCreated) return;
            StartTimeText.Text = "";
            ErrorCodeText.Text = "";
            ErrorMsgText.Text = "";
            ErrorDetailText.Text = "";
            AlarmList.Clear();
            ListErrorData.Items.Clear();
            this.Close();
        }
        /// <summary>
        /// 确认报警信息按钮，
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void MakeSureBtn_Click(object sender, EventArgs e)
        {
            AlarmClose(sender);

        }

        private void AlertWarningForm_Load(object sender, EventArgs e)
        {

        }

        private void ListErrorData_SelectedIndexChanged(object sender, EventArgs e)
        {
            currentAlarmSelectIndex = ListErrorData.SelectedIndex;
            var item = ListErrorData.SelectedItem;
            if (item != null)
            {
                DispError(item.ToString());
            }
        }
        /// <summary>
        /// 展示报警数据
        /// </summary>
        /// <param name="errorDetail"></param>
        private void DispError(string errorDetail)
        {
            ErrorDataArgs r;
            if (AlarmList.TryGetValue(errorDetail, out r))
            {
                StartTimeText.Text = r.AlarmTime.ToString("yyyy-MM-dd HH:mm:ss");
                ErrorCodeText.Text = r.AlarmCode;
                ErrorMsgText.Text = r.AlarmStr;
                ErrorDetailText.Text = r.AlarmMetail;
            }
        }
    }
}
