using Cognex.VisionPro;
using Cognex.VisionPro.ImageFile;
using Cognex.VisionPro.ToolBlock;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using VisionControlNet.Tool;


namespace Common
{
    class ImageTool
    {

        public static Object m_Lock = new Object();
        /// <summary>
        /// 根据路径返回VP可支持的图像格式
        /// </summary>
        /// <param name="path"></param>
        /// <returns></returns>
        public static ICogImage returnIcogImage(string path)
        {
            CogImageFileTool tool = new CogImageFileTool();
            tool.Operator.Open(path, CogImageFileModeConstants.Read);
            tool.Run();
            return tool.OutputImage;
        }

        public static CogImage8Grey returnImage8Grey(string path)
        {
            CogImageFile imageFile = new CogImageFile();
            imageFile.Open(path, CogImageFileModeConstants.Read);
            ICogImage rawImage = imageFile[0];
            imageFile.Close();

            // 如果已经是灰度图，直接返回
            CogImage8Grey greyImage = rawImage as CogImage8Grey;
            if (greyImage != null)
                return greyImage;

            // 彩色图转为灰度强度图（x,y,width,height 全传 0 表示转换整张图）
            return CogImageConvert.GetIntensityImage(rawImage, 0, 0, 0, 0);
        }

        public static ICogImage ConvertBitToIcogImage(Bitmap bmp)
        {
            try
            {
                if (bmp == null) return null;

                // 判断图像格式，如果是彩色，用 CogImage24PlanarColor
                if (bmp.PixelFormat == PixelFormat.Format24bppRgb ||
                    bmp.PixelFormat == PixelFormat.Format32bppArgb)
                {
                    return new CogImage24PlanarColor(bmp);
                }
                // 如果是灰度，用 CogImage8Grey
                else
                {
                    return new CogImage8Grey(bmp);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("转换失败: " + ex.Message);
                return null;
            }
        }


        public static void showImage(CogRecordDisplay record, CogToolBlock vpp)
        {
            record.AutoFit = true;
            string str = "CogImageConvertTool1.OutputImage";
            var Vpp = vpp.CreateLastRunRecord();
            record.Record = Vpp.SubRecords[str];
        }

        public static void showImageByNumber(CogRecordDisplay record, CogToolBlock vpp,int Num)
        {
            record.AutoFit = true;
            record.Record = vpp.CreateLastRunRecord().SubRecords[Num];
        }

        public static void DispDetailLabelByList(CogRecordDisplay RecorDis, double X, double Y, string[] text, bool result, int size)
        {
            double x = X;
            double y = Y;
            for (int i = 0; i < text.Length; i++)
            {
                y += 80;
                CogGraphicLabel tempLab = new CogGraphicLabel();
                tempLab.Color = result == true ? CogColorConstants.Green : CogColorConstants.Red;
                tempLab.SetXYText(x, y, text[i] + "\r\n");
                tempLab.Rotation = 0;
                tempLab.Font = new Font("微软雅黑", size);
                tempLab.Alignment = CogGraphicLabelAlignmentConstants.TopLeft;
                RecorDis.StaticGraphics.Add(tempLab, "leftLab" + i);
            }

        }
        public static void DispDetailLabel(CogRecordDisplay RecorDis, double X, double Y, string text, bool result, int size)
        {
            CogGraphicLabel tempLab = new CogGraphicLabel();
            tempLab.Color = result == true ? CogColorConstants.Green : CogColorConstants.Red;
            tempLab.SetXYText(X, Y, text + "\r\n");
            tempLab.Rotation = 0;
            tempLab.Font = new Font("微软雅黑", size);
            tempLab.Alignment = CogGraphicLabelAlignmentConstants.TopLeft;
            RecorDis.StaticGraphics.Add(tempLab, "leftLab");

        }

        /// <summary>
        /// 新保存原图
        /// </summary>
        /// <param name="rootPath">图片根目录</param>
        /// <param name="strResult">运行结果</param>
        /// <param name="nStationIndex">工位序号</param>
        /// <param name="nTriggerIndex">触发位置序号</param>
        /// <param name="iCogImage">图片</param>
        /// <param name="strSN">图片SN，默认空缺</param>
        public static void SaveOriImage(string rootPath, ICogImage iCogImage, string imgName = null)
        {
            try
            {
                lock (m_Lock)
                {
                    rootPath = Path.Combine(rootPath, DateTime.Now.ToString("yyyy年MM月dd日"));
                    if (!Directory.Exists(rootPath)) //判断文件夹是否存在
                    {
                        Directory.CreateDirectory(rootPath);//创建文件夹
                    }
                    //原图文件目录
                    string fileDirPath = Path.Combine(rootPath, "原图");
                    if (!Directory.Exists(fileDirPath))//判断文件夹是否存在
                    {
                        Directory.CreateDirectory(fileDirPath);//创建文件夹
                    }
                    string strImageName = Path.Combine(fileDirPath, imgName + ".bmp");
                    CogImageFile cogImagefileWrite = new CogImageFile();
                    cogImagefileWrite.Open(strImageName, CogImageFileModeConstants.Write);
                    cogImagefileWrite.Append(iCogImage);
                    cogImagefileWrite.Close();
                    GC.Collect();
                }
            }
            catch { }
        }


        /// <summary>
        /// 保存原图到 根目录\yyyy年MM月dd日\原图\名称.png
        /// 方法内 CopyBase(CopyPixels) 拷贝一份独立副本用于写盘，写完释放副本；不释放入参 iCogImage。
        /// </summary>
        public static bool SaveOriImage(ICogImage iCogImage, string imgName = null)
        {
           
            LogHelper.Info($"开始保存图片");
            GlobalVariables.Stopwatch.Restart();
            if (iCogImage == null) return false;

            string rootPath = SettingConfig.BaseInfo.GetItemValue("baseType", "ImagePath")?.ToString();
            if (string.IsNullOrWhiteSpace(rootPath)) return false;

            CogImageFile cogImageFile = null;
            ICogImage img = null;   // 自己拷贝的副本，归本方法释放
            bool result = false;

            try
            {
                DateTime now = DateTime.Now;
                string dayDir = Path.Combine(rootPath, now.ToString("yyyy年MM月dd日"));
                string fileDirPath = Path.Combine(dayDir, "原图");
                if (!Directory.Exists(fileDirPath))//判断文件夹是否存在
                {
                    Directory.CreateDirectory(fileDirPath);//创建文件夹
                }
                if (string.IsNullOrWhiteSpace(imgName))
                {
                    imgName = now.ToString("HHmmss_fff");
                }

                string strImageName = Path.Combine(fileDirPath, imgName + ".bmp");
             
                // 深拷贝像素：独立副本，与 iCogImage 生命周期无关（CogImage8Grey 拷出来还是 CogImage8Grey）
                img = iCogImage.CopyBase(CogImageCopyModeConstants.CopyPixels);

                lock (m_Lock)
                {
                    cogImageFile = new CogImageFile();
                    cogImageFile.Open(strImageName, CogImageFileModeConstants.Write); // 写模式新建文件
                    cogImageFile.Append(img);                                         // 写副本
                    result = true;
                }
            }
            catch (Exception ex)
            {
                LogHelper.Error($"保存视觉图片异常:{ex.Message}", Color: false);
                result = false;
            }
            finally
            {
                // 资源各自独立释放：Close 失败不影响图像释放，cogImageFile 未创建也不影响图像释放
                if (cogImageFile != null) { try { cogImageFile.Close(); } catch { } }
                if (img != null) { try { DisposeCogImage(img); } catch { } }
                GlobalVariables.Stopwatch.Stop();
                LogHelper.Info($"保存图片完成,耗时:{GlobalVariables.Stopwatch.ElapsedMilliseconds}");
            }
         
            return result;
        }

        /// <summary>清理文件名非法字符</summary>
        //private static string SanitizeFileName(string name)
        //{
        //    if (string.IsNullOrEmpty(name)) return "";
        //    char[] invalid = Path.GetInvalidFileNameChars();
        //    var sb = new StringBuilder(name.Length);
        //    for (int i = 0; i < name.Length; i++)
        //        if (Array.IndexOf(invalid, name[i]) < 0) sb.Append(name[i]);
        //    return sb.ToString().Trim();
        //}



        public static void DisposeCogImage(object img)
        {
            if (img is IDisposable d)
            {
                try { d.Dispose(); } catch { }
            }
        }


    }
}
