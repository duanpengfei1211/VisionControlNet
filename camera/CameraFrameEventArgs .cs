using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace VisionControlNet.Camera
{
    public sealed class CameraFrameEventArgs : EventArgs
    {
        public byte[] Data { get; }
        public int Length { get; }
        public int Width { get; }
        public int Height { get; }
        public uint PixelType { get; }

        public CameraFrameEventArgs(byte[] data, int length, int width, int height, uint pixelType)
        {
            Data = data;
            Length = length;
            Width = width;
            Height = height;
            PixelType = pixelType;
        }
    }
}
