using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace VisionControlNet.Common
{
    public class IniFile
    {
        [DllImport("kernel32.dll")]
        private static extern long WritePrivateProfileString(string section, string key, string value, string filepath);

        [DllImport("kernel32.dll")]
        private static extern int GetPrivateProfileString(string section, string key, string def, StringBuilder returnvalue, int buffersize, string filepath);


        /// <summary>
        /// 写入数据至INI文件
        /// </summary>
        /// <param name="section"></param>
        /// <param name="key"></param>
        /// <param name="Value"></param>
        /// <param name="Path"></param>
        public static void WriteINI(string section, string key, string Value, string Path)
        {
            WritePrivateProfileString(section, key, Value, Path);
        }
        /// <summary>
        /// 写入数据至INI文件
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="section"></param>
        /// <param name="key"></param>
        /// <param name="Value"></param>
        /// <param name="Path"></param>
        public static void WriteINI<T>(string section, string key, T Value, string Path) where T : struct
        {
            WriteINI(section, key, Value.ToString(), Path);
        }
        /// <summary>
        /// 从INI文件读取数据
        /// </summary>
        /// <param name="section"></param>
        /// <param name="key"></param>
        /// <param name="Standard"></param>
        /// <param name="Path"></param>
        /// <returns></returns>
        public static string GetINI(string section, string key, string Standard, string Path)
        {
            StringBuilder temp = new StringBuilder(500);
            GetPrivateProfileString(section, key, Standard, temp, 255, Path);

            return temp.ToString();
        }

        public static bool GetOCRData(string section, string Path,out Dictionary<int,string> ocr) 
        {
            ocr = new Dictionary<int, string>();
            try
            {
                int num = File.ReadAllLines(Path).Count();
                for (int i =1; i < num; i++)
                {
                    int n = i-1;
                   string result =  GetINI(section, n.ToString(), "",Path);
                    ocr.Add(n, result);
                }

                return true;

            }
            catch (Exception ex)
            {
                return false;

            }
        }
    }
}
