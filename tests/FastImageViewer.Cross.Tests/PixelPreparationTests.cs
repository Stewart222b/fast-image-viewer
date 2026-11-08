using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using FastImageViewer.Desktop;
using SkiaSharp;

namespace FastImageViewer.CrossTests
{
    internal static class PixelPreparationTests
    {
        private static readonly MethodInfo Prepare = typeof(ImageCanvas).Assembly
            .GetType("FastImageViewer.Desktop.AvaloniaImages")
            .GetMethod("FromOriented", BindingFlags.Public | BindingFlags.Static);

        public static void TestDirectCopy()
        {
            using (var source = new SKBitmap(new SKImageInfo(2, 1, SKColorType.Bgra8888, SKAlphaType.Unpremul)))
            {
                source.SetPixel(0, 0, new SKColor(20, 40, 60, 128));
                source.SetPixel(1, 0, new SKColor(200, 150, 100, 255));
                var output = (WriteableBitmap)Prepare.Invoke(null, new object[] { source, 0, false, 0 });
                try
                {
                    CheckPixel(output, 0, 0, new SKColor(20, 40, 60, 128));
                    CheckPixel(output, 1, 0, new SKColor(200, 150, 100, 255));
                }
                finally { output.Dispose(); }
                Check(source.GetPixel(0, 0).Alpha == 128, "disposing output leaves source pixels alive");
            }
        }

        public static void TestTransforms()
        {
            using (var source = new SKBitmap(new SKImageInfo(2, 1, SKColorType.Bgra8888, SKAlphaType.Unpremul)))
            {
                source.SetPixel(0, 0, new SKColor(255, 0, 0, 128));
                source.SetPixel(1, 0, new SKColor(0, 0, 255, 255));
                CheckOutput(source, 0, true, 0, 2, 1, new SKColor(0, 0, 255, 255), new SKColor(255, 0, 0, 128));
                CheckOutput(source, 0, false, 1, 1, 2, new SKColor(255, 0, 0, 128), new SKColor(0, 0, 255, 255));
                Check(source.GetPixel(0, 0).Red == 255 && source.GetPixel(0, 0).Alpha == 128,
                    "transform preparation does not mutate cached source");
            }
        }

        public static void TestFormatFallback()
        {
            foreach (var color in new[] { SKColorType.Rgba8888, SKColorType.Bgra8888 })
            using (var source = new SKBitmap(new SKImageInfo(2, 1, color, SKAlphaType.Premul)))
            {
                source.SetPixel(0, 0, new SKColor(100, 150, 200, 128));
                source.SetPixel(1, 0, SKColors.Blue);
                using (var output = (WriteableBitmap)Prepare.Invoke(null, new object[] { source, 0, false, 0 }))
                {
                    CheckPixel(output, 0, 0, source.GetPixel(0, 0));
                    CheckPixel(output, 1, 0, SKColors.Blue);
                }
                Check(source.GetPixel(1, 0) == SKColors.Blue, "fallback preserves source");
            }
        }

        // Optional microbenchmark; measures CPU pixel preparation, not decode or end-to-end FPS.
        public static void Benchmark()
        {
            using (var source = new SKBitmap(new SKImageInfo(8000, 4000, SKColorType.Bgra8888, SKAlphaType.Unpremul)))
            {
                source.Erase(SKColors.CornflowerBlue);
                var from = typeof(ImageCanvas).Assembly.GetType("FastImageViewer.Desktop.AvaloniaImages")
                    .GetMethod("From", BindingFlags.Public | BindingFlags.Static);
                Action oldPath = () => {
                    using (var clone = FastImageViewer.Imaging.ImageOrientation.Apply(source, 0, false, 0))
                    using (var result = (WriteableBitmap)from.Invoke(null, new object[] { clone })) { }
                };
                Action newPath = () => {
                    using (var result = (WriteableBitmap)Prepare.Invoke(null, new object[] { source, 0, false, 0 })) { }
                };
                oldPath(); newPath();
                var oldTimes = new double[7]; var newTimes = new double[7];
                for (int i = 0; i < oldTimes.Length; i++)
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew(); oldPath(); watch.Stop(); oldTimes[i] = watch.Elapsed.TotalMilliseconds;
                    watch.Restart(); newPath(); watch.Stop(); newTimes[i] = watch.Elapsed.TotalMilliseconds;
                }
                Array.Sort(oldTimes); Array.Sort(newTimes);
                Console.WriteLine("PIXEL BENCH 8000x4000, 7 samples, median: old={0:F2} ms new={1:F2} ms; removed intermediate clone=128000000 bytes", oldTimes[3], newTimes[3]);
            }
        }

        private static void CheckOutput(SKBitmap source, int exif, bool flip, int turns,
            int width, int height, SKColor first, SKColor second)
        {
            var output = (WriteableBitmap)Prepare.Invoke(null, new object[] { source, exif, flip, turns });
            try
            {
                if (output.PixelSize.Width != width || output.PixelSize.Height != height)
                    throw new Exception("oriented output dimensions differ");
                CheckPixel(output, 0, 0, first);
                CheckPixel(output, width == 1 ? 0 : 1, height == 1 ? 0 : 1, second);
            }
            finally { output.Dispose(); }
        }

        private static void CheckPixel(WriteableBitmap bitmap, int x, int y, SKColor expected)
        {
            using (var buffer = bitmap.Lock())
            {
                IntPtr pixel = IntPtr.Add(buffer.Address, y * buffer.RowBytes + x * 4);
                if (Marshal.ReadByte(pixel, 0) != expected.Blue || Marshal.ReadByte(pixel, 1) != expected.Green ||
                    Marshal.ReadByte(pixel, 2) != expected.Red || Marshal.ReadByte(pixel, 3) != expected.Alpha)
                    throw new Exception("prepared BGRA pixel differs: " + Marshal.ReadByte(pixel, 2) + "," + Marshal.ReadByte(pixel, 1) + "," + Marshal.ReadByte(pixel, 0) + "," + Marshal.ReadByte(pixel, 3) + " expected " + expected);
            }
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
    }
}
