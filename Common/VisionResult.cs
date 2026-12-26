using Cognex.VisionPro;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Common
{
    /// <summary>
    /// 视觉结果类
    /// </summary>
    public class VisionResult
    {
        public virtual ICogImage img { set; get; } = null;
        public virtual bool Result { set; get; } = false;
        public virtual ICogRecord Record { set; get; } = null;
        public Dictionary<string, (string,bool)> Value { set; get; }
        
        public virtual void Dispose()
        {
            img.CopyBase(CogImageCopyModeConstants.CopyPixels);
            if (img != null)
            {
                img = null;
               // ImageTool.DisposeCogImage(img);
            }
           
            if (Record != null)
            {
                Record = null;
            }



        }
    }

}
