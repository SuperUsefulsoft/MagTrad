using System;
using System.Collections.Generic;
using System.Drawing;

namespace ImageTranslate
{
    /// <summary>One image on screen, with what has been read, translated and drawn so far.</summary>
    public sealed class Page : IDisposable
    {
        public readonly string Path;
        public PageJob Job;
        public OcrOutput Reading;
        public List<string> Translated;
        public Bitmap Plain, Translation;
        /// <summary>True once there is something to show: a picture, or the reason why there is none.</summary>
        public bool Ready;
        public string Status = "", Error;
        public bool Busy, Failed;

        public Page(string path) { Path = path; }

        public Bitmap Picture(bool original) => original ? Plain : Translation ?? Plain;

        public void Dispose()
        {
            Plain?.Dispose(); Translation?.Dispose();
            Plain = Translation = null;
        }
    }
}
