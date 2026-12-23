using Common;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading.Tasks;

namespace Vision.MES
{
    class RequestTool
    {
        public static string PostSend(string url, string json)
        {
            string Result = string.Empty;
            try
            {
                HttpWebRequest Request = (HttpWebRequest)WebRequest.Create(url);
                Request.Method = "Post";
                Request.Accept = "*";
                Request.ReadWriteTimeout = 2000;
                Request.CachePolicy = new HttpRequestCachePolicy(HttpRequestCacheLevel.NoCacheNoStore);
                Request.ContentType = "application/json;charset=utf-8";
                Request.Timeout = 2000;

                Encoding encoding = Encoding.UTF8;
                byte[] data = encoding.GetBytes(json);
                Request.ContentLength = data.Length;
                Stream stream = Request.GetRequestStream();
                stream.Write(data, 0, data.Length);
                stream.Close();

                HttpWebResponse response = (HttpWebResponse)Request.GetResponse();
                using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                {
                    Result = reader.ReadToEnd();
                }
                response.Close();
            }
            catch (WebException webEx)
            {
                Result = $"Error: {webEx.Status} - {webEx.Message}";
            }
            catch (Exception ex)
            {
                Result = $"Error: {ex.Message}";
            }
            return Result;



        }

        public static string PostSendByHttp(string url, string json)
        {
            string Result = string.Empty;
            try
            {
                HttpWebRequest Request = (HttpWebRequest)WebRequest.Create(url);
                Request.Method = "Post";
                Request.Accept = "*";
                Request.ReadWriteTimeout = 1000;
                Request.CachePolicy = new HttpRequestCachePolicy(HttpRequestCacheLevel.NoCacheNoStore);
                Request.ContentType = "application/json;charset=utf-8";
                Request.Timeout = 1000;

                Encoding encoding = Encoding.UTF8;
                byte[] data = encoding.GetBytes(json);
                Request.ContentLength = data.Length;
                Stream stream = Request.GetRequestStream();
                stream.Write(data, 0, data.Length);
                stream.Close();

                HttpWebResponse response = (HttpWebResponse)Request.GetResponse();
                using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                {
                    Result = reader.ReadToEnd();
                }
                response.Close();
            }
            catch (WebException webEx)
            {
                Result = $"Error: {webEx.Status} - {webEx.Message}";
            }
            catch (Exception ex)
            {
                Result = $"Error: {ex.Message}";
            }
            return Result;



        }


        /// <summary>
        /// ping 具体的网址看能否ping通
        /// </summary>
        /// <param name="strNetAdd"></param>
        /// <returns></returns>
        public static async Task<bool> PingNetAddress(string strNetAdd, int timeOut = 3000, int count = 1)
        {
            bool Flage = false;
            Ping ping = new Ping();
            try
            {
                for (int i = 0; i < count; i++)
                {
                    PingReply pr = await ping.SendPingAsync(strNetAdd, timeOut);

                    if (pr.Status == IPStatus.Success)
                    {
                        Flage = true;
                        break;
                    }
                    else
                    {
                        Flage = false;
                        if (pr.Status == IPStatus.TimedOut)
                        {

                            LogHelper.Error($"IP=>{strNetAdd}超时,网络正在重新Ping......");

                        }
                        else
                        {
                            LogHelper.Error($"IP=>{strNetAdd}{pr.Status},网络正在重新Ping......");

                        }
                        await Task.Delay(1000);

                    }
                }
            }
            catch (Exception ex)
            {
                Flage = false;
                LogHelper.Error($"Ping{strNetAdd}网络发生异常{ex.Message}");
            }
            return Flage;
        }
    }
}
