using Sunny.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace VisionControlNet.Model
{
    public class DeviceStatus
    {
        public string Name { get; set; }
        public UILight Light { get; set; }
        public bool State { get; set; }
    }
}
