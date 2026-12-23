
using Common;
using Sunny.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static Common.EnumHelpTool;

namespace VisionControlNet.Common.PLC
{
    public class PLCFunction
    {
        public static BasePLC CreatePLC(PLCType cameraType)
        {
            switch (cameraType)
            {
                case PLCType.ModbusTcp:
                    return new ModbusTcpManagerr();
                default:
                    return null;
            }
        }
    }
}
