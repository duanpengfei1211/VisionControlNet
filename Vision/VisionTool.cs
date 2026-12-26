using Cognex.VisionPro;
using Cognex.VisionPro.CalibFix;
using Cognex.VisionPro.ToolBlock;
using Common;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using VisionControlNet.Tool;

namespace VisionControlNet.Vision
{
    /// <summary>
    /// 视觉工具类
    /// </summary>
    public class VisionTool
    {
        public static bool AlignmentCorrectionToXYR(CogToolBlock tool, ICogTransform2D cogTransform2D, ref VisionResult result)
        {
            double NowX = 0;
            double NowY = 0;
            double NowR = 0;
            try
            {
                //获取当前产品Mark数据--已经转换成了物理坐标
                double X = Convert.ToDouble(tool.Outputs["X"].Value);
                double Y = Convert.ToDouble(tool.Outputs["Y"].Value);
                double StartX = Convert.ToDouble(tool.Outputs["StartPointX"].Value);
                double StartY = Convert.ToDouble(tool.Outputs["StartPointY"].Value);
                double EndX = Convert.ToDouble(tool.Outputs["EndPointX"].Value);
                double EndY = Convert.ToDouble(tool.Outputs["EndPointY"].Value);
                string Result = Convert.ToString(tool.Outputs["Result"].Value);
                if (Result != "OK")
                {
                    throw new Exception(Result);
                }
                //获取基准值，补偿值
          
                double BaseX = Convert.ToDouble(SettingConfig.PointInfo.GetItemValue("BasePointType", "TeachX_Point"));
                double BaseY = Convert.ToDouble(SettingConfig.PointInfo.GetItemValue("BasePointType", "TeachY_Point"));
                double BaseR = Convert.ToDouble(SettingConfig.PointInfo.GetItemValue("BasePointType", "TeachR_Point"));
                //获取旋转中心
                double rotateCenterX = Convert.ToDouble(SettingConfig.PointInfo.GetItemValue("BasePointType", "RotateX_Point"));
                double rotateCenterY = Convert.ToDouble(SettingConfig.PointInfo.GetItemValue("BasePointType", "RotateY_Point"));
                //获取补偿范围值
                double Spex_X = Convert.ToDouble(SettingConfig.PointInfo.GetItemValue("BasePointType", "Spex_X"));
                double Spex_Y = Convert.ToDouble(SettingConfig.PointInfo.GetItemValue("BasePointType", "Spex_Y"));
                double Spex_R = Convert.ToDouble(SettingConfig.PointInfo.GetItemValue("BasePointType", "Spex_R"));
             
                //通过标定矩阵把像素XY转换成物理物理坐标
                cogTransform2D.InvertBase().MapPoint(X, Y, out double _newX, out double _newY);
                cogTransform2D.InvertBase().MapPoint(StartX, StartY, out double _StartLineX, out double _StartLineY);
                cogTransform2D.InvertBase().MapPoint(EndX, EndY, out double _EndLineX, out double _EndLineY);
               
                double curAngle = GetLineAngleDeg(_StartLineX, _StartLineY, _EndLineX, _EndLineY);

               

                NowR = BaseR - curAngle;
                if (NowR > 180.0)
                {
                    NowR = NowR - 360.0;
                }
                else if (NowR < -180.0)
                {
                    NowR = NowR + 360.0;
                }
                //先求旋转偏差
                affinetranspoint2dByRad(rotateCenterX, rotateCenterY, _newX, _newY, NowR, out double newX, out double newY);
                 NowX = (BaseX - newX);
                 NowY = (BaseY - newY);
                //
                if (Math.Abs(NowX) > Spex_X || Math.Abs(NowY) > Spex_Y || Math.Abs(NowR) > Spex_R)
                {
                    LogHelper.Info($"视觉补偿超极限", module: LogHelper.LogModule.Machine,Color:false);
                    result.Result = false;
                }
                else 
                {
                    result.Result = true;
                }
                result.Value.Add("X", (Math.Round(NowX, 4).ToString(), result.Result));
                result.Value.Add("Y", (Math.Round(NowY, 4).ToString(), result.Result));
                result.Value.Add("R", (Math.Round(NowR, 4).ToString(), result.Result));
            }
            catch (Exception ex)
            {
                result.Result = false;
                result.Value.Add("X", ("0", false));
                result.Value.Add("Y", ("0", false));
                result.Value.Add("R", ("0", false));
                result.Value.Add("异常原因:", (ex.Message, false));
                LogHelper.Info($"视觉执行异常:{ex.Message}",Color: false);
            }
            finally
            {
                result.Record = tool.CreateLastRunRecord().SubRecords["CogImageConvertTool1.OutputImage"];
                LogHelper.Info($"视觉引导计算完成,发送引导坐标 X：{NowX},Y：{NowY},R：{NowR}", Color: result.Result);
            }
            return result.Result;
        }
        /// <summary>
        /// 视觉XY纠偏方法
        /// </summary>
        /// <param name="result">返回视觉引导坐标</param>
        /// <returns></returns>
        public static bool AlignmentCorrectionToXY(CogToolBlock tool, ICogTransform2D cogTransform2D, ref VisionResult result)
        {
            double NowX = 0;
            double NowY = 0;
            try
            {
                //获取当前产品Mark数据--已经转换成了物理坐标
                double X = Convert.ToDouble(tool.Outputs["X"].Value);
                double Y = Convert.ToDouble(tool.Outputs["Y"].Value);
                string Result = Convert.ToString(VisionConfig.VisionTool.Outputs["Result"].Value);
                if (Result != "OK")
                {
                    throw new Exception(Result);
                }
                //获取基准值，补偿值
                double BaseX = Convert.ToDouble(SettingConfig.PointInfo.GetItemValue("BasePointType", "TeachX_Point"));
                double BaseY = Convert.ToDouble(SettingConfig.PointInfo.GetItemValue("BasePointType", "TeachY_Point"));

                //通过标定矩阵把像素XY转换成物理物理坐标
                cogTransform2D.InvertBase().MapPoint(X, Y, out double _newX, out double _newY);
                //最终偏移坐标 = 基准坐标 - 当前坐标 + 补偿值
                 NowX = (BaseX - _newX);
                 NowY = (BaseY - _newY);
                result.Value.Add("X", (Math.Round(NowX, 4).ToString(), true));
                result.Value.Add("Y", (Math.Round(NowY, 4).ToString(), true));
                result.Result = true;
                result.Record = tool.CreateLastRunRecord().SubRecords["CogImageConvertTool1.OutputImage"];
            }
            catch (Exception ex)
            {
                result.Result = false;
                result.Value.Add("异常原因:", (ex.Message, false));
                LogHelper.Info($"视觉执行异常:{ex.Message}", Color: false);
            }
            finally
            {
                result.Record = tool.CreateLastRunRecord().SubRecords["CogImageConvertTool1.OutputImage"];
                LogHelper.Info($"视觉引导计算完成,发送引导坐标 X：{NowX},Y：{NowY}",Color: result.Result);
            }
            return result.Result;
        }
        /// <summary>
        /// 视觉定位抓取方法
        /// </summary>
        /// <param name="result">返回视觉抓取坐标</param>
        /// <returns></returns>
        public static bool PickGuidanceToXYR(CogToolBlock tool, ICogTransform2D cogTransform2D, ref VisionResult result)
        {
            double NowX = 0;
            double NowY = 0;
            double NowR = 0;

            try
            {
                //获取当前产品Mark数据--已经转换成了物理坐标
                double X = Convert.ToDouble(tool.Outputs["X"].Value);
                double Y = Convert.ToDouble(tool.Outputs["Y"].Value);
                double StartX = Convert.ToDouble(tool.Outputs["StartPointX"].Value);
                double StartY = Convert.ToDouble(tool.Outputs["StartPointY"].Value);
                double EndX = Convert.ToDouble(tool.Outputs["EndPointX"].Value);
                double EndY = Convert.ToDouble(tool.Outputs["EndPointY"].Value);
                string Result = Convert.ToString(tool.Outputs["Result"].Value);
                if (Result != "OK")
                {
                    throw new Exception(Result);
                }
                //获取基准值，补偿值
                double BaseX = Convert.ToDouble(SettingConfig.PointInfo.GetItemValue("BasePointType", "TeachX_Point"));
                double BaseY = Convert.ToDouble(SettingConfig.PointInfo.GetItemValue("BasePointType", "TeachY_Point"));
                double BaseR = Convert.ToDouble(SettingConfig.PointInfo.GetItemValue("BasePointType", "TeachR_Point"));
                //通过标定矩阵把像素XY转换成物理物理坐标
                cogTransform2D.InvertBase().MapPoint(X, Y, out double _newX, out double _newY);
                cogTransform2D.InvertBase().MapPoint(StartX, StartY, out double _StartLineX, out double _StartLineY);
                cogTransform2D.InvertBase().MapPoint(EndX, EndY, out double _EndLineX, out double _EndLineY);
                double curAngle = GetLineAngleDeg(_StartLineX, _StartLineY, _EndLineX, _EndLineY);

                //获取旋转中心
                double rotateCenterX = Convert.ToDouble(SettingConfig.PointInfo.GetItemValue("BasePointType", "RotateX_Point"));
                double rotateCenterY = Convert.ToDouble(SettingConfig.PointInfo.GetItemValue("BasePointType", "RotateY_Point"));

                NowR = curAngle - BaseR;
                if (NowR > 180.0)
                {
                    NowR = NowR - 360.0;
                }
                else if (NowR < -180.0)
                {
                    NowR = NowR + 360.0;
                }
                //先求旋转偏差
                affinetranspoint2dByRad(rotateCenterX, rotateCenterY, BaseX, BaseY, NowR, out double newX, out double newY);
                NowX = (newX - _newX);
                NowY = (newY - _newY);
                result.Value.Add("X", (Math.Round(NowX, 4).ToString(), true));
                result.Value.Add("Y", (Math.Round(NowY, 4).ToString(), true));
                result.Value.Add("R", (Math.Round(NowR, 4).ToString(), true));
                result.Result = true;
                result.Record = tool.CreateLastRunRecord().SubRecords["CogImageConvertTool1.OutputImage"];

            }
            catch (Exception ex)
            {
                result.Result = false;
                result.Value.Add("异常原因:", (ex.Message, false));
                LogHelper.Info($"视觉执行异常:{ex.Message}", Color: false);

            }
            finally 
            {
                result.Record = tool.CreateLastRunRecord().SubRecords["CogImageConvertTool1.OutputImage"];
                LogHelper.Info($"视觉引导计算完成,发送引导坐标 X：{NowX},Y：{NowY},R：{NowR}",Color: result.Result);
            }
            return result.Result;

        }

        public static bool VisionRecheck(CogToolBlock tool, ref VisionResult result)
        {
            bool Res = false;//临时存储结果
            string OCR_Result = "";
            double Count = 0;
            try
            {
                //解析OCR数据再映射匹配
                OCR_Result = Convert.ToString(tool.Outputs["OCR_Result"].Value);
                Count = Convert.ToDouble(tool.Outputs["Count"].Value);
                string Result = Convert.ToString(tool.Outputs["Result"].Value);
                if (Result != "OK")
                {
                    throw new Exception(Result);
                }
                //   List<string> item = OCR_Result.Split(',').ToList();

                //foreach (var it in GlobalVariables.Ocr)
                //{
                //    if (!it.Value.Equals(item[it.Key]))
                //    {

                //        //  it.Value.Length == item[it.Key].Length ? it.Value:
                //        result.Value.Add(it.Key.ToString(), (item[it.Key], false));
                //        Res = false;
                //        continue;
                //    }
                //    result.Value.Add(it.Key.ToString(),( item[it.Key], true));
                //}
                Res = Count == 6 ? true: false;
                result.Value.Add("检测数量:", (Count.ToString(), Res));
                result.Value.Add("识别二维码:", (OCR_Result, Res));
                result.Result = Res;


            }
            catch (Exception ex)
            {
                result.Result = false;
                result.Value.Add("异常原因:", (ex.Message, false));
                LogHelper.Info($"视觉执行异常:{ex.Message}", Color: false);
            }
            finally 
            {
                result.Record = tool.CreateLastRunRecord().SubRecords["CogImageConvertTool1.OutputImage"];
                LogHelper.Info($"OCR复检识别{result.Result},检测数量:{Count},识别二维码:{OCR_Result}",Color: result.Result);

            }
            return result.Result;
        }
       

        /// <summary>
        /// 旋转中心计算旋转后的坐标
        /// </summary>
        /// <param name="rotateCenterX"></param>
        /// <param name="rotateCenterY"></param>
        /// <param name="x"></param>
        /// <param name="y"></param>
        /// <param name="r"></param>
        /// <param name="newX">旋转后的坐标X</param>
        /// <param name="newY">旋转后的坐标Y</param>
        public static void affinetranspoint2dByRad(double rotateCenterX, double rotateCenterY, double x, double y, double r, out double newX, out double newY)
        {
            newX = 0;
            newY = 0;
            double newR = AngleToRad(r);
            newX = (x - rotateCenterX) * Math.Cos(newR) - (y - rotateCenterY) * Math.Sin(newR) + rotateCenterX;
            newY = (y - rotateCenterY) * Math.Cos(newR) + (x - rotateCenterX) * Math.Sin(newR) + rotateCenterY;
        }
        /// <summary>
        /// 角度转换为弧度
        /// </summary>
        public static double AngleToRad(double angle)
        {
            return angle * Math.PI / 180;
        }

        /// <summary>
        /// 弧度转换为角度
        /// </summary>
        public static double AngleTodeg(double angle)
        {
            return angle * 180.0 / Math.PI; ;
        }


        /// <summary>
        /// 由起点、终点计算线段角度（弧度），范围 [-π, π]。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static double GetLineAngleRad(double startX, double startY, double endX, double endY)
        {
            return Math.Atan2(endY - startY, endX - startX);
        }

        /// <summary>
        /// 由起点、终点计算线段角度（度），范围 [-180, 180]。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static double GetLineAngleDeg(double startX, double startY, double endX, double endY)
        {
            return Math.Atan2(endY - startY, endX - startX) * (180.0 / Math.PI);
        }
    }
}
