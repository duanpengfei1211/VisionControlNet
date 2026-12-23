using Sunny.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Common
{
    /// <summary>
    /// PLC基类
    /// </summary>
    public abstract class BasePLC
    {
        #region PLC配置属性
        /// <summary>
        /// PLC IP
        /// </summary>
        public abstract string IP { get; set; }

        /// <summary>
        /// PLC Port口
        /// </summary>
        public abstract int Port { get; set; }

        /// <summary>
        /// PLC是否链接
        /// </summary>
        public abstract bool IsConnected { get; set; }
        #endregion

        /// <summary>
        /// 注销
        /// </summary>
        /// <returns></returns>
        public abstract void Dispose();

        #region PLC 开关及读写方法

        #region 链接/断开
        /// <summary>
        /// PLC链接
        /// </summary>
        /// <returns></returns>
        public abstract Task<bool> Connect(Action<string, bool> action);
        #endregion

        #region 数值读写
        public virtual void WritePLCUShort(string Address, ushort value, bool writeLog = true) { }
        public virtual void WritePLCUInt(string Address, uint value, bool writeLog = true) { }
        public virtual void WritePLCFloat(string Address, float value, bool writeLog = true) { }
        public virtual void WritePLCString(string Address, string value, int length = 30, bool writeLog = true) { }
        public virtual void WritePLCDouble(string Address, double value, bool writeLog = true) { }

        #endregion

        #region 数组读写
        public virtual uint? ReadUInt32(string address, bool writeLog = true) { return null; }
        public virtual ushort? ReadUInt16(string address, bool writeLog = true) { return null; }
        public virtual float? ReadFloat(string address, bool writeLog = true) { return null; }
        public virtual double? ReadDouble(string address, bool writeLog = true) { return null; }
        public virtual string ReadString(string address, ushort length = 30, bool writeLog = true) { return null; }

        #endregion

        #endregion

    }
}
