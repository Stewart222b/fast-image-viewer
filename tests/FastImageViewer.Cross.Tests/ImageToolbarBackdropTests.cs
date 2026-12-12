using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using FastImageViewer.Desktop;
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace FastImageViewer.CrossTests
{
    internal static class ImageToolbarBackdropTests
    {
        public static void RunAll()
        {
            var canvas = new ImageCanvas();
            canvas.Measure(new Size(100, 100));
            canvas.Arrange(new Rect(0, 0, 100, 100));
            var top = CreateBackdrop(canvas, false, 100, 40);
            var bottom = CreateBackdrop(canvas, true, 100, 40);

            // In fit mode the image is fully inside the stage. Neither bar may
            // pull its edge pixels into the non-overlapping toolbar band.
            canvas.SetImage(SolidBitmap(255, 0, 0), 1200, 800);
            Check(IsNeutral(SampledColor(top)), "a fit image contained in the stage must not bleed into the top toolbar gap");
            Check(IsNeutral(SampledColor(bottom)), "a fit image contained in the stage must not bleed into the bottom toolbar gap");

            // Top and bottom source rows differ, proving that the lower band
            // samples its own adjacent image pixels rather than copying the top.
            canvas.SetImage(VerticalBitmap(), 1200, 800);
            canvas.Zoom(3);
            Check(SampledColor(top).Red > 180, "image overlap above the stage must appear in the top toolbar");
            Check(SampledColor(bottom).Blue > 180, "image overlap below the stage must appear in the bottom toolbar");

            // A portrait image leaves horizontal letterbox gutters; those stay
            // opaque neutral even while its vertical geometry crosses the band.
            canvas.SetImage(SolidBitmap(0, 255, 0), 400, 1200);
            canvas.Pan(0, -80);
            Check(IsNeutral(SampledColor(top, 5)), "horizontal letterbox area must not be filled with stretched image edges");
            Check(SampledColor(top, 50).Green > 150, "the actual image intersection should be sampled");

            canvas.SetImage(SolidBitmap(0, 0, 255), 1200, 800);
            canvas.Pan(0, -60);
            var before = new { canvas.View.Scale, canvas.View.OffsetX, canvas.View.OffsetY, canvas.View.IsFit };
            Check(SampledColor(top).Blue > 180, "backdrop should follow a replacement image");
            canvas.ClearImage();
            Check(IsNeutral(SampledColor(top)), "clearing the image should reveal the opaque neutral base");
            Check(canvas.View.Scale == before.Scale && canvas.View.OffsetX == before.OffsetX && canvas.View.OffsetY == before.OffsetY && canvas.View.IsFit == before.IsFit,
                "drawing the backdrop must not alter fit or pan state");

            // The decoded bitmap is 2x2 while its logical source is 1200x800.
            canvas.SetImage(SolidBitmap(255, 0, 0), 1200, 800);
            canvas.Pan(0, -60);
            Check(SampledColor(top).Red > 180, "downsampled 2x2 bitmap should map to its 1200x800 logical image geometry");
            canvas.ClearImage();
        }

        private static Control CreateBackdrop(ImageCanvas canvas, bool bottom, int width, int height)
        {
            var type = typeof(ImageCanvas).Assembly.GetType("FastImageViewer.Desktop.ImageToolbarBackdrop", true);
            var args = bottom ? new object[] { canvas, true } : new object[] { canvas };
            var backdrop = (Control)Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic, null, args, null);
            Check(backdrop.ClipToBounds, "backdrop must clip to toolbar strip");
            Check(!backdrop.IsHitTestVisible, "backdrop must not intercept toolbar input");
            backdrop.Effect = null; // isolate geometry from blur sampling
            type.GetProperty("BaseBrush").SetValue(backdrop, new SolidColorBrush(Color.FromRgb(30, 30, 30)));
            backdrop.Measure(new Size(width, height));
            backdrop.Arrange(new Rect(0, 0, width, height));
            return backdrop;
        }

        private static WriteableBitmap SolidBitmap(byte red, byte green, byte blue)
        {
            return Bitmap(new byte[] { red, green, blue, red, green, blue, red, green, blue, red, green, blue });
        }

        private static WriteableBitmap VerticalBitmap()
        {
            return Bitmap(new byte[] { 255, 0, 0, 255, 0, 0, 0, 0, 255, 0, 0, 255 });
        }

        private static WriteableBitmap Bitmap(byte[] rgbRows)
        {
            var bitmap = new WriteableBitmap(new PixelSize(2, 2), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
            using (var framebuffer = bitmap.Lock())
            {
                byte[] pixels = new byte[framebuffer.RowBytes * framebuffer.Size.Height];
                for (int y = 0; y < 2; y++)
                {
                    for (int x = 0; x < 2; x++)
                    {
                        int src = (y * 2 + x) * 3;
                        int dst = y * framebuffer.RowBytes + x * 4;
                        pixels[dst] = rgbRows[src + 2]; pixels[dst + 1] = rgbRows[src + 1];
                        pixels[dst + 2] = rgbRows[src]; pixels[dst + 3] = 255;
                    }
                }
                Marshal.Copy(pixels, 0, framebuffer.Address, pixels.Length);
            }
            return bitmap;
        }

        private static SKColor SampledColor(Control backdrop, int x = 50)
        {
            using (var target = new RenderTargetBitmap(new PixelSize(100, 40), new Vector(96, 96)))
            using (var stream = new MemoryStream())
            {
                target.Render(backdrop);
                target.Save(stream, PngBitmapEncoderOptions.Default);
                stream.Position = 0;
                using (var pixels = SKBitmap.Decode(stream)) return pixels.GetPixel(x, 20);
            }
        }

        private static bool IsNeutral(SKColor color)
        {
            return Math.Abs(color.Red - 30) < 12 && Math.Abs(color.Green - 30) < 12 && Math.Abs(color.Blue - 30) < 12;
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
    }
}
