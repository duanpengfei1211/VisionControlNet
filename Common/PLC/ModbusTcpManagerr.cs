using Common;
using ICTCommunication;
using ICTCommunication.Core;
using ICTCommunication.ModBus;
using Sunny.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using Vision.MES;
using VisionControlNet.Tool;

namespace VisionControlNet.Common.PLC
{
    /// <summary>
    /// ModbusTcp 基础类
    /// </summary>
    public class ModbusTcpManagerr:BasePLC
    {
        public ModbusTcpNet modbusTcpNet;
        bool isCheckNet = true;
        public ModbusTcpManagerr()
        {
            AppDomain.CurrentDomain.ProcessExit += (s, e) => Dispose();
        }
        /// <summary>
        /// PLC IP
        /// </summary>
        public override string IP { get; set; }

        /// <summary>
        /// PLC Port口
        /// </summary>
        public override int Port { get; set; }

        /// <summary>
        /// PLC是否链接
        /// </summary>
        public override bool IsConnected { get; set; }

        public Action<string, bool> changePLC = null;
         Task task = null;

        /// <summary>
        /// 启动上位机与PLC通讯
        /// </summary>
        public override async Task<bool> Connect(Action<string,bool> action)
        {
            try
            {
                changePLC = action;
                string IpAddress = SettingConfig.PlcFile.GetItemValue("baseType", "IPAddress")?.ToString();
                string Port = SettingConfig.PlcFile.GetItemValue("baseType", "PortAddress")?.ToString();
                if (!string.IsNullOrEmpty(IpAddress) && IPAddress.TryParse(IpAddress, out _) && int.TryParse(Port, out int _Port))
                {
                    this.IP = IpAddress;
                    this.Port  = _Port;
                    modbusTcpNet = new ModbusTcpNet(this.IP, this.Port);
                    OperateResult connect =await modbusTcpNet.ConnectServerAsync();
                    modbusTcpNet.DataFormat =DataFormat.CDAB;
                    modbusTcpNet.AddressStartWithZero = true;
                    modbusTcpNet.IsStringReverse = true;

                    if (connect.IsSuccess)
                    {

                        IsConnected = true;
                        LogHelper.Info("软件与PLC通信正常启动");
                        changePLC?.Invoke(IP, true);
                        task = Task.Run(async () => { await CheckNet(); });
                        return true;
                    }
                    else
                    {
                        IsConnected = false;
                        changePLC?.Invoke(IP,false);
                        LogHelper.Error($"软件与PLC通信失败=>ErrorCode:{connect.ErrorCode} Message:{connect.Message}");
                        task = Task.Run(async () => { await CheckNet(); });
                        return false;
                    }
                }
                else 
                {
                    IsConnected = false;
                    changePLC?.Invoke(IP, false);
                    LogHelper.Error("PLCip地址格式有误");
                    return false;
                }


            }
            catch (Exception ex)
            {
                IsConnected = false;
                LogHelper.Error("软件与PLC通信异常：" + ex.ToString());
                changePLC?.Invoke(IP, false);
                return false;
            }



        }
        private async Task CheckNet()
        {
            while (isCheckNet)
            {
                var connect = await RequestTool.PingNetAddress(this.IP);
                if (connect)
                {
                    if (!IsConnected)
                    {
                        
                        OperateResult operateResult = await modbusTcpNet.ConnectServerAsync();
                        if (operateResult.IsSuccess)
                        {
                            LogHelper.Info("软件与PLC重试通信正常");
                            IsConnected = true;
                            changePLC?.Invoke(IP, true);
                            goto a;
                        }
                    }
                    goto a;
                }
                else
                {
                    if (IsConnected)
                    {
                        changePLC?.Invoke(IP, false);
                        IsConnected = false;
                    }

                }
            a:
                await Task.Delay(1000);
            }
        }

        //数据读写
        public override void WritePLCShort(string Address, short value, bool writeLog = true)
        {
            try
            {
                if (IsConnected)
                {
                    if (!string.IsNullOrEmpty(Address))
                    {
                        var result = modbusTcpNet.WriteOneRegister(Address, value);
                        if (result.IsSuccess)
                        {
                            if (writeLog)
                            {
                                LogHelper.Info("Send PLC Data >>> " + Address + ":" + value);
                            }
                        }
                        else
                        {
                            LogHelper.Error("Send PLC Data >>> " + Address + ":" + value + $" 发送失败=>ErrorCode:{result.ErrorCode} Message:{result.Message}");
                        }

                    }
                }
                else
                {
                    LogHelper.Error("PLC未连接");
                }
            }
            catch (Exception ex)
            {
                LogHelper.Error("往PLC寄存器地址里面写入数据失败" + ex.ToString());
            }
        }

        /// <summary>
        /// 往PLC寄存器地址里面写入数据
        /// </summary>
        /// <param name="Address">寄存器地址</param>
        /// <param name="value">需要写入寄存器的值</param>
        public override void WritePLCInt(string Address, int value, bool writeLog = true)
        {
            try
            {
                if (IsConnected)
                {
                    if (!string.IsNullOrEmpty(Address))
                    {
                        var result = modbusTcpNet.Write(Address, value);
                        if (result.IsSuccess)
                        {
                            if (writeLog)
                            {
                                LogHelper.Info("Send PLC Data >>> " + Address + ":" + value);
                            }


                        }
                        else
                        {
                            LogHelper.Error("Send PLC Data >>> " + Address + ":" + value + $" 发送失败=>ErrorCode:{result.ErrorCode} Message:{result.Message}");
                        }

                    }
                }
                else
                {
                    LogHelper.Error("PLC未连接");
                }
            }
            catch (Exception ex)
            {
                LogHelper.Error("往PLC寄存器地址里面写入数据失败" + ex.ToString());
            }
        }
        /// <summary>
        /// 往PLC寄存器地址里面写入数据
        /// </summary>
        /// <param name="Address">寄存器地址</param>
        /// <param name="value">需要写入寄存器的值</param>
        public override void WritePLCFloat(string Address, float value, bool writeLog = true)
        {
            try
            {
                if (IsConnected)
                {
                    if (!string.IsNullOrEmpty(Address))
                    {
                        var result = modbusTcpNet.Write(Address, value);
                        if (result.IsSuccess)
                        {
                            if (writeLog)
                            {
                                LogHelper.Info("Send PLC Data >>> " + Address + ":" + value);
                            }


                        }
                        else
                        {
                            LogHelper.Error("Send PLC Data >>> " + Address + ":" + value + $" 发送失败=>ErrorCode:{result.ErrorCode} Message:{result.Message}");
                        }

                    }
                }
                else
                {
                    LogHelper.Error("PLC未连接");
                }
            }
            catch (Exception ex)
            {
                LogHelper.Error("往PLC寄存器地址里面写入数据失败" + ex.ToString());
            }
        }

        /// <summary>
        /// 往PLC寄存器地址里面写入数据
        /// </summary>
        /// <param name="Address">寄存器地址</param>
        /// <param name="value">需要写入寄存器的值</param>
        public override void WritePLCString(string Address, string value, int length = 30, bool writeLog = true)
        {
            try
            {
                if (IsConnected)
                {
                    if (!string.IsNullOrEmpty(Address))
                    {
                        var result = modbusTcpNet.Write(Address, value, length, Encoding.ASCII);// 写入寄存器100为45678
                        if (result.IsSuccess)
                        {
                            if (writeLog)
                            {
                                LogHelper.Info("Send PLC Data >>> " + Address + ":" + value);
                            }


                        }
                        else
                        {
                            LogHelper.Error("Send PLC Data >>> " + Address + ":" + value + $" 发送失败=>ErrorCode:{result.ErrorCode} Message:{result.Message}");
                        }

                    }
                }
                else
                {
                    LogHelper.Error("PLC未连接");
                }
            }
            catch (Exception ex)
            {
                LogHelper.Error ("往PLC寄存器地址里面写入数据失败" + ex.ToString());
            }
        }

        public override uint? ReadUInt32(string address, bool writeLog = false)
        {
            try
            {
                if (IsConnected)
                {
                    var result = modbusTcpNet.ReadUInt32(address);
                    if (result.IsSuccess)
                    {
                        if (writeLog)
                        {
                            LogHelper.Info("Read PLC Data <<< " + address + ":" + result.Content);

                        }

                        return result.Content;
                    }
                    else
                    {
                        LogHelper.Error("Read PLC Data <<< " + address + $" 读取失败=>ErrorCode:{result.ErrorCode} Message:{result.Message}");

                    }
                }
                else
                {
                    LogHelper.Error("PLC未连接");
                }
                return null;
            }
            catch (Exception ex)
            {
                LogHelper.Error( $"PLC读取异常:{ex.Message}");
                return null;
            }
        }
        public override ushort? ReadUInt16(string address, bool writeLog = false)
        {
            try
            {
                if (IsConnected)
                {
                    var result = modbusTcpNet.ReadUInt16(address);
                    if (result.IsSuccess)
                    {
                        if (writeLog && result.Content != 0)
                        {
                            LogHelper.Info("Read PLC Data <<< " + address + ":" + result.Content);

                        }

                        return result.Content;
                    }
                    else
                    {
                        LogHelper.Error("Read PLC Data <<< " + address + $" 读取失败=>ErrorCode:{result.ErrorCode} Message:{result.Message}");

                    }
                }
                else
                {
                    LogHelper.Error("PLC未连接");
                }
                return null;
            }
            catch (Exception ex)
            {
                LogHelper.Error($"PLC读取异常:{ex.Message}");
                return null;
            }
        }
        public override float? ReadFloat(string address, bool writeLog = false)
        {
            try
            {
                if (IsConnected)
                {
                    var result = modbusTcpNet.ReadFloat(address);
                    if (result.IsSuccess)
                    {
                        if (writeLog)
                        {
                            LogHelper.Info("Read PLC Data <<< " + address + ":" + result.Content);

                        }

                        return result.Content;
                    }
                    else
                    {
                        LogHelper.Error("Read PLC Data <<< " + address + $" 读取失败=>ErrorCode:{result.ErrorCode} Message:{result.Message}");

                    }
                }
                else
                {
                    LogHelper.Error("PLC未连接");
                }
                return null;
            }
            catch (Exception ex)
            {
                LogHelper.Error( $"PLC读取异常:{ex.Message}");
                return null;
            }
        }

        public override double? ReadDouble(string address, bool writeLog = true)
        {
            try
            {
                if (IsConnected)
                {
                    var result = modbusTcpNet.ReadDouble(address);
                    if (result.IsSuccess)
                    {
                        if (writeLog)
                        {
                            LogHelper.Info("Read PLC Data <<< " + address + ":" + result.Content);

                        }

                        return result.Content;
                    }
                    else
                    {
                        LogHelper.Error("Read PLC Data <<< " + address + $" 读取失败=>ErrorCode:{result.ErrorCode} Message:{result.Message}");

                    }
                }
                else
                {
                    LogHelper.Error("PLC未连接");
                }
                return null;
            }
            catch (Exception ex)
            {
                LogHelper.Error($"PLC读取异常:{ex.Message}");
                return null;
            }
        }


        public override  string ReadString(string address, ushort length = 30, bool writeLog = true)
        {
            try
            {
                if (IsConnected )
                {
                    var result = modbusTcpNet.ReadString(address, length, Encoding.ASCII);
                    if (result.IsSuccess)
                    {
                        if (writeLog)
                        {
                            LogHelper.Info("Read PLC Data <<< " + address + ":" + result.Content);

                        }

                        return result.Content?.Replace("\0", "");
                    }
                    else
                    {
                        LogHelper.Error("Read PLC Data <<< " + address + $" 读取失败=>ErrorCode:{result.ErrorCode} Message:{result.Message}");

                    }
                }
                else
                {
                    LogHelper.Error("PLC未连接");
                }
                return null;
            }
            catch (Exception ex)
            {
                LogHelper.Error( $"PLC读取异常:{ex.Message}");
                return null;
            }
        }


        /// <summary>
        /// 注销
        /// </summary>
        public override void Dispose()
        {
            isCheckNet = false;
            modbusTcpNet?.ConnectClose();
            LogHelper.Info("ModbusTCP连接已关闭");
        }

    }
}
