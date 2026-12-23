using Cognex.VisionPro;
using Cognex.VisionPro.CalibFix;
using Cognex.VisionPro.ToolBlock;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VisionControlNet.Vision
{
    public class VisionConfig
    {
        private static bool _isVisionReady = false;
        public static bool IsVisionReady => _isVisionReady;
        public static CogToolBlock balidTool;
        public static CogToolBlock VisionTool;
        public static CogToolBlock recheckTool;
        public static CogToolBlock 上相机引导文件;
        public static CogCalibNPointToNPointTool cogCalibNPointToNPointTool;
        public static ICogTransform2D cogTransform2D;
        public static CogFitCircleTool CircleTool;
        public static string 标定文件路径 = Path.Combine(Application.StartupPath,"VPP", "balidTool.vpp");
        public static string 复检文件路径 = Path.Combine(Application.StartupPath,"VPP", "复检文件.vpp");
        public static string 纠偏文件路径 = Path.Combine(Application.StartupPath, "VPP", "VisionTool.vpp");
        public static string 标定矩阵工具路径 = Path.Combine(Application.StartupPath, "VPP", "cogTransform2D.vpp");
        public static string 标定数据XML路径 = Path.Combine(Application.StartupPath, "VPP", "标定数据.XML");
        public static string 标定图片保存路径 = Path.Combine(Application.StartupPath, "VPP", "标定图片");//标定图片路径;

        /// <summary>
        /// 初始化VisionPro配置文件数据
        /// </summary>
        public static  bool InitVisionConcig()
        {
            
                try
                {

                    balidTool = CogSerializer.LoadObjectFromFile(标定文件路径) as CogToolBlock;
                    recheckTool = CogSerializer.LoadObjectFromFile(复检文件路径) as CogToolBlock;
                    VisionTool = CogSerializer.LoadObjectFromFile(纠偏文件路径) as CogToolBlock;
                    cogCalibNPointToNPointTool = balidTool.Tools["Balid"] as CogCalibNPointToNPointTool;
                    cogTransform2D = CogSerializer.LoadObjectFromFile(标定矩阵工具路径) as ICogTransform2D;
                    CircleTool = balidTool.Tools["CircleTool"] as CogFitCircleTool;
                    // VisionTool.Ran += VisionTool_Ran; 
                    _isVisionReady = true;
                    return true;
                }
                catch (Exception ex)
                {
                    _isVisionReady = false;
                    return false;
                }
          
            return true;

        }

        private static void VisionTool_Ran(object sender, EventArgs e)
        {
            VisionLead.Instance.ScaleOffsetLead();
        }
    }
}
