using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace  Model
{
    /// <summary>
    /// 报警数据完整体
    /// </summary>
    public class ErrorDataMode
    {
        public ErrorDataMode(string code, string severity, string message, string error_detail, string ErrorType)
        {
            this.code = code;
            this.severity = severity;
            this.message = message;
            this.Error_detail = error_detail;
            this.ErrorType = ErrorType;
        }
        /// <summary>
        /// 记录报警信息
        /// </summary>
        public string message { get; set; }
        /// <summary>
        /// 报警详细内容
        /// </summary>
        public string Error_detail { get; set; }
        /// <summary>
        /// 从预先定义好的Error code摘录
        /// </summary>
        public string code { get; set; }

        /// <summary>
        /// 可分为三种类型
        ///（1）“Warning”: 可定义为报警但并不会Down机的message.
        ///（2）“Error”: 可定义为会造成Down机的message.Down机时间《 15min
        ///（3）“Critical”: 可定位Down机情况严重的message.Down机时间 》15min
        /// </summary>
        public string severity { get; set; }

        /// <summary>
        /// 报警开始时间 yyyy-MM-ddTHH:mm:ss.fff
        /// </summary>
        public string occurrence_time { get; set; }

        /// <summary>
        /// 报警结束时间 yyyy-MM-ddTHH:mm:ss.fff
        /// </summary>
        public string resolved_time { get; set; }
        /// <summary>
        ///机台报警类型
        /// </summary>
        public string ErrorType { get; set; }
    }
}
