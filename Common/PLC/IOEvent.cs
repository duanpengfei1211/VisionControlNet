using Common;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace VisionControlNet.Common.PLC
{
    public class IOEvent
    {
        public static void Start() 
        {
            if (GlobalVariables._VisionTools.Count != 0) 
            {
                GlobalVariables._VisionTools[0].CompleteProcess += CompleteRecheckProcess;
            }
        }



        /// <summary>
        /// 复检流程最终发送信号流程
        /// </summary>
        /// <param name="result"></param>
        public static void CompleteRecheckProcess(bool result,bool timeOut =false   ) 
        {
            if (GlobalVariables.basePLC.IsConnected)
            {
                int single = timeOut==true?3: result == true ? 2 : 3;
                GlobalVariables.basePLC.WritePLCInt(PlcAddress.D200, single);
                LogHelper.Info($"视觉复检发送PLC{PlcAddress.D200}：{single}");
            }
        }

        /// <summary>
        /// 引导流程最终发送信号流程
        /// </summary>
        /// <param name="result"></param>
        public static void CompleteLeadProcess(bool result, bool timeOut)
        {

        }
    }
}
