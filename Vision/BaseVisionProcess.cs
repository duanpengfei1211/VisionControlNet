using Cognex.VisionPro;
using Cognex.VisionPro.ToolBlock;
using Common;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static Common.VisionResult;

namespace VisionControlNet.Vision
{
    public abstract class BaseVisionProcess
    {
        public CogToolBlock tool;//视觉运行工具
        public virtual ICogTransform2D transform { set; get; }

        public virtual void MainWorkProcess(CogToolBlock tool, ref VisionResult result,ICogTransform2D cogTransform2D=null ) 
        {
            try
            {
                tool.Inputs["InputImage"].Value = result.img;
                tool.Run();
                result.Value = new Dictionary<string, (string,bool)>();
            }
            catch (Exception ex)
            {

                throw;
            }
        }
    }
}
