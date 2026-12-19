using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace BoosterBot.Helpers
{
    internal readonly struct OcrWordHit
    {
        public readonly string Text;
        public readonly string LineText;
        public readonly int CenterX;
        public readonly int CenterY;

        public OcrWordHit(string text, string lineText, int centerX, int centerY)
        {
            Text = text;
            LineText = lineText;
            CenterX = centerX;
            CenterY = centerY;
        }
    }

    internal sealed class WindowsOcrHelper
    {
        private readonly OcrEngine? _engine;

        public bool IsAvailable => _engine != null;

        public WindowsOcrHelper()
        {
            try
            {
                var enLang = new Language("en-US");
                if (OcrEngine.IsLanguageSupported(enLang))
                    _engine = OcrEngine.TryCreateFromLanguage(enLang);

                _engine ??= OcrEngine.TryCreateFromUserProfileLanguages();
            }
            catch
            {
                _engine = null;
            }
        }

        public string RecognizeCropText(byte[] bgra, int frameWidth, int frameHeight, int frameStride, Rectangle cropRect, int upscaleFactor = 2)
        {
            if (_engine == null)
                return string.Empty;

            var result = RunOcrOnCrop(bgra, frameWidth, frameHeight, frameStride, cropRect, upscaleFactor);
            if (result == null || result.Lines.Count == 0)
                return string.Empty;

            var parts = new List<string>(result.Lines.Count);
            foreach (var line in result.Lines)
            {
                if (!string.IsNullOrWhiteSpace(line.Text))
                    parts.Add(line.Text.Trim());
            }

            return string.Join(" | ", parts);
        }

        public List<OcrWordHit> RecognizeCropWords(byte[] bgra, int frameWidth, int frameHeight, int frameStride, Rectangle cropRect, int upscaleFactor = 2)
        {
            var hits = new List<OcrWordHit>();
            if (_engine == null)
                return hits;

            var result = RunOcrOnCrop(bgra, frameWidth, frameHeight, frameStride, cropRect, upscaleFactor);
            if (result == null)
                return hits;

            double invScale = 1.0 / Math.Max(1, upscaleFactor);
            foreach (var line in result.Lines)
            {
                var lineText = line.Text?.Trim() ?? string.Empty;
                foreach (var word in line.Words)
                {
                    if (string.IsNullOrWhiteSpace(word.Text))
                        continue;

                    var rect = word.BoundingRect;
                    int cx = cropRect.X + (int)Math.Round((rect.X + rect.Width / 2.0) * invScale);
                    int cy = cropRect.Y + (int)Math.Round((rect.Y + rect.Height / 2.0) * invScale);
                    hits.Add(new OcrWordHit(word.Text.Trim(), lineText, cx, cy));
                }
            }

            return hits;
        }

        private OcrResult? RunOcrOnCrop(byte[] bgra, int frameWidth, int frameHeight, int frameStride, Rectangle cropRect, int upscaleFactor)
        {
            if (_engine == null)
                return null;

            int x1 = Math.Clamp(cropRect.Left, 0, frameWidth - 1);
            int y1 = Math.Clamp(cropRect.Top, 0, frameHeight - 1);
            int x2 = Math.Clamp(cropRect.Right, x1 + 1, frameWidth);
            int y2 = Math.Clamp(cropRect.Bottom, y1 + 1, frameHeight);

            int cropW = x2 - x1;
            int cropH = y2 - y1;
            if (cropW <= 2 || cropH <= 2)
                return null;

            int scale = Math.Clamp(upscaleFactor, 1, 3);
            int outW = cropW * scale;
            int outH = cropH * scale;

            using var srcBmp = new Bitmap(cropW, cropH, PixelFormat.Format32bppArgb);
            var srcRect = new Rectangle(0, 0, cropW, cropH);
            BitmapData srcData = srcBmp.LockBits(srcRect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                int copyBytes = cropW * 4;
                for (int y = 0; y < cropH; y++)
                {
                    int srcOffset = (y1 + y) * frameStride + (x1 * 4);
                    IntPtr dstPtr = IntPtr.Add(srcData.Scan0, y * srcData.Stride);
                    Marshal.Copy(bgra, srcOffset, dstPtr, copyBytes);
                }
            }
            finally
            {
                srcBmp.UnlockBits(srcData);
            }

            using var scaledBmp = new Bitmap(outW, outH, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(scaledBmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(srcBmp, new Rectangle(0, 0, outW, outH), srcRect, GraphicsUnit.Pixel);
            }

            var outRect = new Rectangle(0, 0, outW, outH);
            BitmapData outData = scaledBmp.LockBits(outRect, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            byte[] outBytes;
            try
            {
                int rowBytes = outW * 4;
                outBytes = new byte[rowBytes * outH];
                for (int y = 0; y < outH; y++)
                {
                    IntPtr srcPtr = IntPtr.Add(outData.Scan0, y * outData.Stride);
                    Marshal.Copy(srcPtr, outBytes, y * rowBytes, rowBytes);
                }
            }
            finally
            {
                scaledBmp.UnlockBits(outData);
            }

            using var softBmp = SoftwareBitmap.CreateCopyFromBuffer(
                outBytes.AsBuffer(),
                BitmapPixelFormat.Bgra8,
                outW,
                outH,
                BitmapAlphaMode.Premultiplied);

            return _engine.RecognizeAsync(softBmp).AsTask().GetAwaiter().GetResult();
        }
    }
}
