using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;


namespace Common
{
    public class EnumHelpTool
    {
        public enum LightType
        {
            PLC,
            Card,
            Camera,
            Light
        }

        public enum VisionType 
        {
            Teach,
            Lead
        }

        public enum PLCType
        {
            Delta = 0,
            MX = 1,
            ModbusTcp = 2,
            Omron = 3
        }

    }
}
