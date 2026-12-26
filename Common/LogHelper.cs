using Cognex.VisionPro.CalibFix;
using System;
using System.Drawing;
using System.IO;
using System.Text;
using VisionControlNet.Tool;

namespace Common
{
    public static class LogHelper
    {
        private static readonly object FileLock = new object();

        public static event Action<DateTime, string,bool> LogEvent;

        private const string DefaultLogRoot = "Log";
        /// <summary>
        /// 日志模式
        /// </summary>
        public enum LogModule
        {
            System,
            Machine,
            Camera,
        }
        public static string GetLogRoot()
        { 
            return SettingConfig.BaseInfo.GetItemValue("baseType", "LogPath")?.ToString() ;
        }

        public static void Debug(string message,  Exception ex = null,  bool showUi = false, LogModule module = LogModule.System, bool Color = true)
        {
            Write("DEBUG", Color, module, message, ex, showUi);
        }

        public static void Info(string message, Exception ex = null,bool showUi = true, LogModule module = LogModule.Machine, bool Color = true)
        {
            Write("INFO", Color, module, message, ex, showUi);
        }

        public static void Warn(string message,  Exception ex = null,bool showUi = false,LogModule module = LogModule.Machine ,bool Color = true)
        {
            Write("WARN", Color, module, message, ex, showUi);
        }

        public static void Error(string message,  Exception ex = null, bool showUi = true,LogModule module = LogModule.Machine, bool Color = true)
        {
            Write("ERROR", Color, module, message, ex, showUi);
        }

        public static void Fatal( string message,  Exception ex = null,bool showUi = true,LogModule module = LogModule.Machine, bool Color = true)
        { 
            Write("FATAL", Color, module, message, ex, showUi);
        }

        private static void Write(string level, bool Color, LogModule module,string message,Exception ex,bool showUi)
        {
            if (string.IsNullOrEmpty(message) && ex == null)
                return;

            DateTime now = DateTime.Now;

            string moduleName = module.ToString();

            string fullMessage =
                $"{now:yyyy-MM-dd HH:mm:ss.fff} " +
                $"[{level}] [{moduleName}] {message}";

            if (ex != null)
                fullMessage += Environment.NewLine + ex;

            if (showUi) 
            {
                RaiseUiEvent(now, fullMessage, Color);
            }
                

            try
            {
                string root = GetLogRoot();

              
                string dayDir = Path.Combine(root, now.ToString("yyyy-MM-dd"));
                string moduleDir = Path.Combine(dayDir, moduleName);
                string filePath = Path.Combine(moduleDir, now.ToString("HH") + "Hour.txt");

                lock (FileLock)
                {
                    Directory.CreateDirectory(moduleDir);
                    File.AppendAllText(
                        filePath,
                        fullMessage + Environment.NewLine,
                        Encoding.UTF8);
                }
            }
            catch (Exception logEx)
            {
                Console.WriteLine(
                    $"日志写入失败：{logEx}；原始内容：{fullMessage}");
            }
        }

        private static void RaiseUiEvent(DateTime time,string message,bool result)
        {
            Action<DateTime, string, bool> handler;

            lock (FileLock)
            {
                handler = LogEvent;
            }

            try
            {
                handler?.Invoke(time, message, result);
            }
            catch (Exception uiEx)
            {
                Console.WriteLine($"日志 UI 回调失败：{uiEx}");
            }
        }
    }
}
