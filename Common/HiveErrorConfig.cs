using Model;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace VisionNet2._0.Hive
{
    /// <summary>
    /// HIVE报警数据配置项
    /// </summary>
    class HiveErrorConfig
    {

        //单例对象
        public static HiveErrorConfig thisConfig;

        public ConcurrentDictionary<string, ErrorDataMode> errorConfigMap = new ConcurrentDictionary<string, ErrorDataMode>();
        /// <summary>
        /// 单例模式
        /// </summary>
        public static HiveErrorConfig GetInstance()
        {
            if (thisConfig == null)
            {
                thisConfig = new HiveErrorConfig();
            }
            return thisConfig;
        }


        public HiveErrorConfig()
        {
            errorConfigMap.TryAdd("1096", new ErrorDataMode("F-001", "error", "前门打开报警", "Open Front Door Error", "Machine alarm"));//前门打开报警
            errorConfigMap.TryAdd("1098", new ErrorDataMode("F-002", "error",  "后门打开报警", "Open Back Door Error", "Machine alarm"));//后门打开报警

            errorConfigMap.TryAdd("1010", new ErrorDataMode("M-001", "error", "料盘升降伺服报警", "Tray Elevator Servo Error", "Machine alarm"));//料盘升降伺服报警
            errorConfigMap.TryAdd("1012", new ErrorDataMode("M-002", "error" ,  "保压伺服报警", "Pressure Servo Error", "Machine alarm"));//保压伺服报警
            errorConfigMap.TryAdd("1014", new ErrorDataMode("M-003", "error", "撕膜伺服报警", "Removing Film Servo Error", "Machine alarm"));//撕膜伺服报警
            errorConfigMap.TryAdd("1016", new ErrorDataMode("M-004", "error", "上下搬运伺服报警", "Loading And Unloading Servo Error", "Machine alarm"));//上下搬运伺服报警
            errorConfigMap.TryAdd("1018", new ErrorDataMode("C-001", "error", "上料托盘气缸报警", "Feeding Tray Cylinder Error", "Machine alarm"));//上料托盘气缸报警
            errorConfigMap.TryAdd("1020", new ErrorDataMode("C-002", "error", "取料料盘阻挡气缸报警", "Feeding Tray Stop Cylinder Error", "Machine alarm"));//取料料盘阻挡气缸报警
            errorConfigMap.TryAdd("1022", new ErrorDataMode("C-003", "error", "取料顶盘气缸报警", "Feeding Tray Top Cylinder Error", "Machine alarm"));//取料顶盘气缸报警
            errorConfigMap.TryAdd("1024", new ErrorDataMode("C-004", "error", "取料定位气缸报警", "Feeding Tray Positioning Cylinder Error", "Machine alarm"));//取料定位气缸报警
            errorConfigMap.TryAdd("1026", new ErrorDataMode("C-005", "error", "取料侧定位气缸报警", "Feeding Tray Side Positioning Cylinder Error", "Machine alarm"));//取料侧定位气缸报警
            errorConfigMap.TryAdd("1028", new ErrorDataMode("C-006", "error", "取料料盘错位气缸报警", "Feeding Tray Array Cylinder Error", "Machine alarm"));//取料料盘错位气缸报警
            errorConfigMap.TryAdd("1030", new ErrorDataMode("C-007", "error", "TE上料变距气缸报警", "TE Loading Variable Pitch Cylinder Error", "Machine alarm"));//TE上料变距气缸报警
            errorConfigMap.TryAdd("1032", new ErrorDataMode("C-008", "error", "TE上料1#夹气缸报警", "TE Loading 1# Clamping Cylinder Error", "Machine alarm"));//TE上料1#夹气缸报警

            errorConfigMap.TryAdd("1034", new ErrorDataMode("C-009", "error", "TE上料2#夹气缸报警", "TE Loading 2# Clamping Cylinder Error", "Machine alarm"));//TE上料2#夹气缸报警
            errorConfigMap.TryAdd("1036", new ErrorDataMode("C-010", "error", "TE下料1#上下气缸报警", "TE Unloading 1# Reciprocate Cylinder Error", "Machine alarm"));//TE下料1#上下气缸报警
            errorConfigMap.TryAdd("1038", new ErrorDataMode("C-011", "error", "TE下料2#上下气缸报警", "TE Unloading 2# Reciprocate Cylinder Error", "Machine alarm"));//TE下料2#上下气缸报警
            errorConfigMap.TryAdd("1040", new ErrorDataMode("C-012", "error", "TE下料1#夹气缸报警", "TE Unloading 1# Clamping Cylinder Error", "Machine alarm"));//TE下料1#夹气缸报警
            errorConfigMap.TryAdd("1042", new ErrorDataMode("C-013", "error", "TE下料2#夹气缸报警", "TE Unloading 2# Clamping Cylinder Error", "Machine alarm"));//TE下料2#夹气缸报警
            errorConfigMap.TryAdd("1044", new ErrorDataMode("C-014", "error", "撕膜顶升气缸报警", "Removing Film Top Cylinder Error", "Machine alarm"));//撕膜顶升气缸报警
            errorConfigMap.TryAdd("1046", new ErrorDataMode("C-015", "error", "撕膜旋转气缸报警", "Removing Film Rotation Cylinder Error", "Machine alarm"));//撕膜旋转气缸报警
            errorConfigMap.TryAdd("1048", new ErrorDataMode("C-016", "error", "夹膜气缸报警", "Clamping Film Cylinder Error", "Machine alarm"));//夹膜气缸报警
            errorConfigMap.TryAdd("1050", new ErrorDataMode("C-017", "error", "TE平移气缸报警", "TE Removing Cylinder Error", "Machine alarm"));//TE平移气缸报警
            errorConfigMap.TryAdd("1052", new ErrorDataMode("C-018", "error", "TE撕膜变距气缸报警", "TE Removing Film Variable Pitch Cylinder Error", "Machine alarm"));//TE撕膜变距气缸报警
            errorConfigMap.TryAdd("1054", new ErrorDataMode("C-019", "error", "TE夹持气缸报警", "TE Clamping Cylinder Error", "Machine alarm"));//TE夹持气缸报警

            errorConfigMap.TryAdd("1056", new ErrorDataMode("U-001", "error" , "圆盘1位1#真空报警", "Dish Num.1 1# Vacuum Error", "Machine alarm"));//圆盘1位1#真空报警
            errorConfigMap.TryAdd("1058", new ErrorDataMode("U-002", "error", "圆盘1位2#真空报警", "Dish Num.1 2# Vacuum Error", "Machine alarm"));//圆盘1位2#真空报警
            errorConfigMap.TryAdd("1060", new ErrorDataMode("U-003", "error", "圆盘2位1#真空报警", "Dish Num.2 1# Vacuum Error", "Machine alarm"));//圆盘2位1#真空报警
            errorConfigMap.TryAdd("1062", new ErrorDataMode("U-004", "error", "圆盘2位2#真空报警", "Dish Num.2 2# Vacuum Error", "Machine alarm"));//圆盘2位2#真空报警
            errorConfigMap.TryAdd("1064", new ErrorDataMode("U-005", "error", "圆盘3位1#真空报警", "Dish Num.3 1# Vacuum Error", "Machine alarm"));//圆盘3位1#真空报警
            errorConfigMap.TryAdd("1066", new ErrorDataMode("U-006", "error", "圆盘3位2#真空报警", "Dish Num.3 2# Vacuum Error", "Machine alarm"));//圆盘3位2#真空报警
            errorConfigMap.TryAdd("1068", new ErrorDataMode("U-007", "error", "圆盘4位1#真空报警", "Dish Num.4 1# Vacuum Error", "Machine alarm"));//圆盘4位1#真空报警
            errorConfigMap.TryAdd("1070", new ErrorDataMode("U-008", "error", "圆盘4位2#真空报警", "Dish Num.4 2# Vacuum Error", "Machine alarm"));//圆盘4位2#真空报警

            errorConfigMap.TryAdd("1072", new ErrorDataMode("U-009", "error", "上料吸料盘1#真空报警", "Loading Nozzle 1# Vacuum Error", "Machine alarm"));//上料吸料盘1#真空报警
            errorConfigMap.TryAdd("1074", new ErrorDataMode("U-010", "error", "上料吸料盘2#真空报警", "Loading Nozzle 2# Vacuum Error", "Machine alarm"));//上料吸料盘2#真空报警
            errorConfigMap.TryAdd("1076", new ErrorDataMode("U-011", "error", "上料吸料盘3#真空报警", "Loading Nozzle 3# Vacuum Error", "Machine alarm"));//上料吸料盘3#真空报警
            errorConfigMap.TryAdd("1078", new ErrorDataMode("U-012", "error", "上料吸料盘4#真空报警", "Loading Nozzle 4# Vacuum Error", "Machine alarm"));//上料吸料盘4#真空报警

            errorConfigMap.TryAdd("1080", new ErrorDataMode("M-005", "error", "料盘升降伺服CW极限报警", "Tray Removing CW Action Extreme Error", "Machine alarm"));//料盘升降伺服CW极限报警
            errorConfigMap.TryAdd("1082", new ErrorDataMode("M-006", "error", "料盘升降伺服CWW极限报警", "Tray Removing CWW Action Extreme Error", "Machine alarm"));//料盘升降伺服CWW极限报警
            errorConfigMap.TryAdd("1084", new ErrorDataMode("M-007", "error", "TE保压伺服CW极限报警", "TE Pressure Servo CW Action Extreme Error", "Machine alarm"));//TE保压伺服CW极限报警
            errorConfigMap.TryAdd("1086", new ErrorDataMode("M-008", "error", "TE保压伺服CWW极限报警", "TE Pressure Servo CWW Action Extreme Error", "Machine alarm"));//TE保压伺服CWW极限报警
            errorConfigMap.TryAdd("1088", new ErrorDataMode("M-009", "error", "撕膜伺服CW极限报警", "Removing Film Servo CW Action Extreme Error", "Machine alarm"));//撕膜伺服CW极限报警
            errorConfigMap.TryAdd("1090", new ErrorDataMode("M-010", "error", "撕膜伺服CWW极限报警", "Removing Film Servo CWW Action Extreme Error", "Machine alarm"));//撕膜伺服CWW极限报警
            errorConfigMap.TryAdd("1092", new ErrorDataMode("M-011", "error", "TE搬运伺服CW极限报警", "Loading And Unloading Servo CW Action Extreme Error", "Machine alarm"));//TE搬运伺服CW极限报警
            errorConfigMap.TryAdd("1094", new ErrorDataMode("M-012", "error", "TE搬运伺服CWW极限报警", "Loading And Unloading Servo CWW Action Extreme Error", "Machine alarm"));

        }
    }
}
