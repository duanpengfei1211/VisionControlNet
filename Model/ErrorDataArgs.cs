using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace VisionControlNet.Model
{
    /// <summary>
    /// 机台报警弹窗结构体
    /// </summary>
    public class ErrorDataArgs : EventArgs
    {
        /// <summary>
        /// 是否报警
        /// </summary>
        public bool isAlarm { set; get; }

        /// <summary>
        /// 报警开始时间
        /// </summary>
        public DateTime AlarmTime { set; get; }

        /// <summary>
        /// 报警代码
        /// </summary>
        public string AlarmCode { set; get; }

        /// <summary>
        /// 报警内容
        /// </summary>
        public string AlarmStr { set; get; }

        /// <summary>
        /// 报警详情内容
        /// </summary>
        public string AlarmMetail { set; get; }
    }
}
