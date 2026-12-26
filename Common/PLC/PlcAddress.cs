using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace VisionControlNet.Common.PLC
{
    public class PlcAddress
    {
        /// <summary>
        /// 触发视觉拍照信号  PLC-->SW    1--触发   0--置空   2--OK  3--NG
        /// </summary>
        public static string D200 = "200";

        /// <summary>
        /// 触发机台初始化  PLC-->SW    1--触发   0--置空   2--OK  3--NG
        /// </summary>
        public static string D300 = "300";


    }
}
