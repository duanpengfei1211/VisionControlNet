using Cognex.VisionPro;
using Cognex.VisionPro.ToolBlock;
using Common;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using VisionControlNet;
using VisionControlNet.Vision;
using static Common.VisionResult;

namespace VisionControlNet.Vision
{
    public class VisionProcess
    {
        /// <summary>
        /// 视觉引导流程类
        /// </summary>
        public class VisionLeadProcess:BaseVisionProcess
        {
            /// <summary>
            /// 标定矩阵
            /// </summary>
            public override ICogTransform2D transform { set; get; }
            public VisionLeadProcess(CogToolBlock tool, ICogTransform2D transform)
            {
                this.tool = tool;
                this.transform = transform;
            }

            /// <summary>
            /// 执行方法
            /// </summary>
            public override void MainWorkProcess( CogToolBlock tool, ref VisionResult result, ICogTransform2D cogTransform2D = null)
            {
                //先执行父类再执行子类
                base.MainWorkProcess(tool, ref result);
                if (VisionTool.AlignmentCorrectionToXYR(tool, cogTransform2D, ref result))
                {
                }
                LogHelper.Info($"视觉引导计算完成");

            }
        }
        /// <summary>
        /// 视觉复检流程类
        /// </summary>
        public class VisionRecheckProcess : BaseVisionProcess
        {
            public VisionRecheckProcess(CogToolBlock tool)
            {
                this.tool = tool;
            }
            /// <summary>
            /// 执行方法
            /// </summary>
            public override void MainWorkProcess(CogToolBlock tool, ref VisionResult result,ICogTransform2D cogTransform2D = null)
            {
                //先执行父类再执行子类
                base.MainWorkProcess(tool, ref result);
                if (VisionTool.VisionRecheck(tool,ref result))
                {
                   
                }
                LogHelper.Info($"OCR复检识别完成");
              
            }
        }

    }
}