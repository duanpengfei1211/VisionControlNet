
using Sunny.UI;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using VisionControlNet;
using VisionControlNet.camera;
using VisionControlNet.Model;
using VisionProControl;
using VisionProControlDLL;


namespace Common
{
    public class GlobalVariables
    {


        #region 全局变量

        public static BasePLC basePLC;

        public static Stopwatch Stopwatch =new Stopwatch();
        /// <summary>
        /// 设备lock
        /// </summary>
        public static readonly object DeviceLock = new object();

        /// <summary>
        /// 软件版本
        /// </summary>
        public static string SW_Version = "2026_1222_Version1.0";


        public static int balidIndex = 0;

        public static string CreateVppFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Vpp");

        /// <summary>
        /// 存储相机对象集合
        /// </summary>
        public static List<HikCamera> _camera = new List<HikCamera>();

        /// <summary>
        /// 存储视觉运行流程对象
        /// </summary>
        public static List<CameraProcess> _VisionTools = new List<CameraProcess>();
        /// <summary>
        /// 存储机台画面显示控件的集合
        /// </summary>
        public static ConcurrentDictionary<string, VisionProControlV3> DirControl = new ConcurrentDictionary<string, VisionProControlV3>();

        /// <summary>
        /// 存储机台设别状态控件的集合
        /// </summary>
        public static List<DeviceStatus> DeviceList = new List<DeviceStatus>();


        /// <summary>
        /// 视觉展示数据集合
        /// </summary>
        public static string[] VisionDataShow = new string[] {"视觉引导结果",
            "视觉补偿X坐标" , "视觉补偿Y坐标" , "视觉补偿R坐标" , "视觉复检结果"  };


        /// <summary>
        /// 存储OCR对比结果
        /// </summary>
        public static Dictionary<int, string> Ocr = new Dictionary<int, string>();


        #endregion






        #region  全局方法
        /// <summary>
        /// 返回相机配置文件的个数
        /// </summary>
        public static int CameraNum { get { return File.ReadAllLines(Path.Combine(Application.StartupPath, "CameraFile", "Camera.ini")).Count() - 1; } }

        /// <summary>
        /// 更新指示灯状态
        /// </summary>
        /// <param name="isConnect"></param>
        public static void UpdateDeviceState(string nameOrIp, bool isConnected)
        {
            lock (GlobalVariables.DeviceLock)
            {
                var dev = GlobalVariables.DeviceList.FirstOrDefault(d => string.Equals(d.Name, nameOrIp, StringComparison.OrdinalIgnoreCase));
                if (dev != null)
                {
                    dev.State = isConnected;
                    if (dev.Light != null)
                    {
                        dev.Light.State = isConnected ? UILightState.On : UILightState.Off;
                    }
                }
                   
            }
        }
        #endregion
    }
}
