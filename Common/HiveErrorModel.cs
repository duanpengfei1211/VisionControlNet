using Model;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace VisionControlNet.Common
{
    public class HiveErrorModel
    {
        /// <summary>
        /// 机台开始报警的日期
        /// </summary>
        public DateTime Date { set; get; }
        public string DateStr { set; get; }
        /// <summary>
        /// 机台开始报警的时间
        /// </summary>
        public DateTime StartTime { set; get; }
        public string StartTimeStr { set; get; }
        /// <summary>
        /// 机台报警结束的时间
        /// </summary>
        public DateTime endTime { set; get; }
        public string endTimeStr { set; get; }
        /// <summary>
        /// 机台报警的持续时间
        /// </summary>
        public double TotalTime { set; get; }
        /// <summary>
        /// 机台开始报警的状态码
        /// </summary>
        public string ErrorCode { set; get; }
        /// <summary>
        /// 机台报警的状态描述
        /// </summary>
        public string ErrorMessage { set; get; }
        /// <summary>
        /// 机台报警的详细描述
        /// </summary>
        public string ErrorDetail { set; get; }

        /// <summary>
        ///机台报警类型
        /// </summary>
        public string ErrorType { set; get; }


        /// <summary>
        /// Hive报警结构体,通过ErrorDataMode构造，用于上传至数据库
        /// </summary>
        /// <param name="errorDataMode"></param>
        public HiveErrorModel(ErrorDataMode errorDataMode)
        {
            string dataStr = errorDataMode.occurrence_time.Split('T')[0];
            this.Date = DateTime.Parse(dataStr);
            this.StartTime = DateTime.Parse(errorDataMode.occurrence_time);
            this.endTime = DateTime.Parse(errorDataMode.resolved_time);
            this.TotalTime = (this.endTime - this.StartTime).TotalMinutes;
            this.ErrorCode = errorDataMode.code;
            this.ErrorMessage = errorDataMode.message;
            this.ErrorDetail = errorDataMode.Error_detail;
            this.ErrorType = errorDataMode.ErrorType;
        }
        /// <summary>
        /// Hive报警结构体，用于存储从数据库获取的报警数据
        /// </summary>
        /// <param name="data"></param>
        /// <param name="StartTime"></param>
        /// <param name="endTime"></param>
        /// <param name="totalTime"></param>
        /// <param name="ErrorCode"></param>
        /// <param name="ErrorMessage"></param>
        /// <param name="ErrorDetail"></param>
        public HiveErrorModel(DateTime data, DateTime StartTime, DateTime endTime, double totalTime, string ErrorCode, string ErrorMessage, string ErrorDetail)
        {
            this.Date = data;
            this.StartTime = StartTime;
            this.endTime = endTime;
            this.TotalTime = totalTime;
            this.ErrorCode = ErrorCode;
            this.ErrorMessage = ErrorMessage;
            this.ErrorDetail = ErrorDetail;
        }


        /// <summary>
        /// Hive报警结构体，用于存储从数据库获取的报警数据
        /// </summary>
        /// <param name="data"></param>
        /// <param name="StartTime"></param>
        /// <param name="endTime"></param>
        /// <param name="totalTime"></param>
        /// <param name="ErrorCode"></param>
        /// <param name="ErrorMessage"></param>
        /// <param name="ErrorDetail"></param>
        public HiveErrorModel(string data, string StartTime, string endTime, double totalTime, string ErrorCode, string ErrorMessage, string ErrorDetail)
        {
            this.DateStr = data;
            this.StartTimeStr = StartTime;
            this.endTimeStr = endTime;
            this.TotalTime = totalTime;
            this.ErrorCode = ErrorCode;
            this.ErrorMessage = ErrorMessage;
            this.ErrorDetail = ErrorDetail;
        }
    }
}
