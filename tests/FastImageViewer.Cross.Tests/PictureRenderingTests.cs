using System;
using System.IO;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using FastImageViewer.Core;
using FastImageViewer.Desktop;
using FastImageViewer.Imaging;
using SkiaSharp;

namespace FastImageViewer.CrossTests
{
    internal static class PictureRenderingTests
    {
        public static void Orientations()
        {
            using var pixels = new SKBitmap(3, 2, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            var colors = new[] { SKColors.Red, SKColors.Green, SKColors.Blue, SKColors.Transparent,
                SKColors.Yellow, new SKColor(200, 100, 50, 128) };
            for (int i = 0; i < colors.Length; i++) pixels.SetPixel(i % 3, i / 3, colors[i]);
            var canvas = new ImageCanvas { CanvasBrush = Brushes.White };
            for (int exif = 1; exif <= 8; exif++)
            for (int rotation = 0; rotation < 4; rotation++)
            {
                ExifOrientation.Map(exif, out int turns, out bool flip);
                using var expected = ImageOrientation.Apply(pixels, turns, flip, rotation);
                canvas.SetPixels(pixels, 3, 2, turns, flip, rotation);
                Check(canvas.View.ImageWidth == expected.Width && canvas.View.ImageHeight == expected.Height,
                    "oriented view dimensions");
                using var actual = Render(canvas, expected.Width, expected.Height);
                for (int y = 0; y < expected.Height; y++)
                for (int x = 0; x < expected.Width; x++)
                {
                    var color = expected.GetPixel(x, y);
                    if (color.Alpha == 0) color = SKColors.White;
                    else if (color.Alpha == 128) color = new SKColor(227, 177, 152);
                    Near(actual.GetPixel(x, y), color, $"EXIF {exif}, rotation {rotation}, pixel {x},{y}");
                }
            }
            canvas.ClearImage();
            Check(pixels.GetPixel(0, 0) == SKColors.Red, "rotation must preserve cached pixels");
        }

        public static void ExportPixels()
        {
            // Non-square, padded rows spanning partial transpose blocks.
            var info = new SKImageInfo(37, 35, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            using var source = new SKBitmap(info, info.RowBytes + 16);
            for (int y = 0; y < source.Height; y++)
            for (int x = 0; x < source.Width; x++)
                source.SetPixel(x, y, new SKColor((byte)(x * 5), (byte)(y * 7), 100, (byte)(x % 2 == 0 ? 128 : 255)));

            for (int exif = 1; exif <= 8; exif++)
            for (int rotation = -1; rotation <= 2; rotation++)
            {
                ExifOrientation.Map(exif, out int turns, out bool flip);
                using var output = ImageOrientation.Apply(source, turns, flip, rotation);
                for (int y = 0; y < source.Height; y++)
                for (int x = 0; x < source.Width; x++)
                {
                    int dx = x, dy = y, w = source.Width, h = source.Height;
                    void Rotate() => (dx, dy, w, h) = (h - 1 - dy, dx, h, w);
                    for (int i = 0; i < turns; i++) Rotate();
                    if (flip) dx = w - 1 - dx;
                    for (int i = 0; i < (rotation + 4) % 4; i++) Rotate();
                    Check(output.Width == w && output.Height == h && output.GetPixel(dx, dy) == source.GetPixel(x, y),
                        "export must apply EXIF, mirror and user rotation in order");
                }
            }
        }

        public static void Checkerboard()
        {
            var canvas = new ImageCanvas { CanvasBrush = Brushes.White, CheckerDark = Brushes.Red, CheckerLight = Brushes.Blue };
            using var pixels = new SKBitmap(32, 32);
            pixels.Erase(SKColors.Transparent);
            canvas.SetPixels(pixels, 32, 32, 0, false, 0);
            canvas.ToggleCheckerboard();
            using (var frame = Render(canvas, 32, 32))
            {
                Near(frame.GetPixel(3, 3), SKColors.Red, "first tile");
                Near(frame.GetPixel(11, 3), SKColors.Blue, "alternating tile");
                Near(frame.GetPixel(11, 11), SKColors.Red, "diagonal tile");
                Near(frame.GetPixel(19, 3), SKColors.Red, "repeated tile");
            }
            canvas.Pan(5, 0);
            canvas.CheckerLight = Brushes.Lime;
            using (var frame = Render(canvas, 32, 32))
            {
                Near(frame.GetPixel(3, 3), SKColors.White, "outside image");
                Near(frame.GetPixel(11, 3), SKColors.Lime, "pattern anchored to viewport after pan and theme change");
            }
            canvas.ClearImage();
        }

        public static void Toolbar()
        {
            var canvas = new ImageCanvas();
            using var pixels = new SKBitmap(2, 2);
            pixels.Erase(SKColors.Red);
            pixels.SetPixel(1, 0, SKColors.Blue);
            pixels.SetPixel(1, 1, SKColors.Blue);
            canvas.SetPixels(pixels, 800, 1200, 0, true, 1);
            canvas.Measure(new Size(100, 100));
            canvas.Arrange(new Rect(0, 0, 100, 100));
            canvas.Zoom(4);
            foreach (bool bottom in new[] { false, true })
            {
                var bar = new ImageToolbarBackdrop(canvas, bottom) { BaseBrush = Brushes.White, Effect = null };
                using var frame = Render(bar, 100, 40);
                Near(frame.GetPixel(50, 20), bottom ? SKColors.Red : SKColors.Blue, "rotated, mirrored toolbar sample");
            }
            canvas.ClearImage();
        }

        public static void FitAndZoom()
        {
            using var source = new SKBitmap(100, 80, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            source.Erase(SKColors.Red);
            source.SetPixel(50, 40, SKColors.Green);
            using var replacement = new SKBitmap(100, 80);
            replacement.Erase(SKColors.Blue);
            var canvas = new ImageCanvas { CanvasBrush = Brushes.White };
            canvas.SetPixels(source, 100, 80, 0, false, 0);
            using (var initial = Render(canvas, 20, 20))
            using (var repeat = Render(canvas, 20, 20))
            {
                Near(initial.GetPixel(3, 3), SKColors.Red, "fit shows source");
                Near(repeat.GetPixel(3, 3), SKColors.Red, "fit repeat shows source");
                Near(repeat.GetPixel(3, 1), SKColors.White, "fit preserves margins");
            }
            canvas.SetPixels(replacement, 100, 80, 0, false, 0);
            using (var frame = Render(canvas, 20, 20))
                Near(frame.GetPixel(3, 3), SKColors.Blue, "different source with same dimensions");
            canvas.SetPixels(source, 100, 80, 0, false, 1);
            using (var frame = Render(canvas, 20, 20))
                Near(frame.GetPixel(1, 3), SKColors.White, "rotation changes fit");
            canvas.SetPixels(source, 100, 80, 0, false, 0);
            using (var frame = Render(canvas, 30, 20))
                Near(frame.GetPixel(5, 1), SKColors.Red, "window resize changes fit");
            canvas.ActualSize();
            using (var frame = Render(canvas, 30, 20))
                Near(frame.GetPixel(15, 10), SKColors.Green, "1:1 recovers the original single pixel");
            canvas.PixelMode = true;
            canvas.Zoom(4);
            using (var frame = Render(canvas, 30, 20))
            {
                Near(frame.GetPixel(18, 13), SKColors.Green, "pixel mode preserves the magnified pixel");
                Near(frame.GetPixel(19, 13), SKColors.Red, "pixel mode preserves a sharp edge");
            }
            canvas.ClearImage();
        }

        public static void FractionalFit()
        {
            // Compare the cached raster with the same view sampled directly,
            // including fractional edges, display scaling and transparent pixels.
            var canvas = new ImageCanvas { CanvasBrush = Brushes.White };
            foreach (var alpha in new[] { SKAlphaType.Opaque, SKAlphaType.Unpremul })
            {
                using var source = new SKBitmap(91, 67, SKColorType.Bgra8888, alpha);
                for (int y = 0; y < source.Height; y++)
                for (int x = 0; x < source.Width; x++)
                    source.SetPixel(x, y, new SKColor((byte)(x * 2), (byte)(y * 3), 24,
                        alpha == SKAlphaType.Opaque ? (byte)255 : (byte)(x + y)));
                foreach (double scale in new[] { 1, 1.5, 2 })
                for (int rotation = 0; rotation < 4; rotation++)
                {
                    canvas.SetPixels(source, 91, 67, 0, true, rotation);
                    using var first = Render(canvas, 42, 36, scale);
                    using var cached = Render(canvas, 42, 36, scale);
                    canvas.Zoom(1); // Same geometry, manual zoom bypasses the fit cache.
                    using var direct = Render(canvas, 42, 36, scale);
                    for (int y = 0; y < direct.Height; y++)
                    for (int x = 0; x < direct.Width; x++)
                    {
                        Check(first.GetPixel(x, y) == cached.GetPixel(x, y), "fit cache changed the first frame");
                        Near(cached.GetPixel(x, y), direct.GetPixel(x, y),
                            $"fit vs. direct {scale}x, {alpha}, rotation {rotation}, pixel {x},{y}");
                    }
                }
                canvas.ClearImage();
            }
        }

        public static void GestureQuality()
        {
            var canvas = new ImageCanvas();
            using var source = new SKBitmap(32, 32);
            for (int y = 0; y < source.Height; y++)
            for (int x = 0; x < source.Width; x++)
                source.SetPixel(x, y, ((x + y) & 1) == 0 ? SKColors.White : SKColors.Black);
            canvas.SetPixels(source, 32, 32, 0, false, 0);
            canvas.Measure(new Size(32, 32));
            canvas.Arrange(new Rect(0, 0, 32, 32));
            canvas.ActualSize();
            canvas.Zoom(1.25);
            using var reference = Render(canvas, 32, 32);
            canvas.ActualSize();
            canvas.ProcessTrackpadMagnify(.25, new Point(16, 16));
            using var moving = Render(canvas, 32, 32);
            typeof(ImageCanvas).GetMethod("AdvanceWheelZoom", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(canvas, new object[] { double.MaxValue });
            using var final = Render(canvas, 32, 32);
            bool different = false;
            for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++)
            {
                var expected = reference.GetPixel(x, y);
                different |= moving.GetPixel(x, y) != expected;
                Check(final.GetPixel(x, y) == expected, "pinch must finish with full quality at the same position");
            }
            Check(different, "moving gesture uses a cheaper filter");
            canvas.ClearImage();
        }

        public static void Lifetime()
        {
            using var cache = new FittedImageCache();
            var first = new FittedImageCache.Key(1, new SKRect(0, 0, 3, 2), 0, false);
            var pixels = new SKBitmap(3, 2);
            pixels.Erase(SKColors.Lime);
            using var frame = cache.Store(first, pixels);
            using (var raster = frame.PeekPixels())
                Check(raster.GetPixels() == pixels.GetPixels(), "recording must not copy pixels");
            using (var hit = cache.Find(first))
                Check(hit != null && hit.UniqueId == frame.UniqueId, "identical fit reuses storage");
            for (uint id = 2; id <= 10; id++)
                using (cache.Store(first with { ImageId = id }, new SKBitmap(3, 2))) { }
            Check(cache.Find(first) == null, "least recently used frame must be evicted");
            var large = new FittedImageCache.Key(20, new SKRect(0, 0, 2048, 2049), 0, false);
            using (cache.Store(large, new SKBitmap(2048, 2049))) { }
            using (cache.Store(large with { ImageId = 21 }, new SKBitmap(2048, 2049))) { }
            Check(cache.Find(large) == null, "byte budget evicts a large raster before reaching the count limit");
            cache.Dispose();
            using var surviving = frame.PeekPixels();
            Check(surviving.GetPixelColor(0, 0) == SKColors.Lime, "queued frame survives eviction and detachment");
        }

        private static SKBitmap Render(Control control, int width, int height, double scale = 1)
        {
            control.Measure(new Size(width, height));
            control.Arrange(new Rect(0, 0, width, height));
            using var target = new RenderTargetBitmap(new PixelSize((int)(width * scale), (int)(height * scale)),
                new Vector(96 * scale, 96 * scale));
            target.Render(control);
            using var stream = new MemoryStream();
            target.Save(stream, PngBitmapEncoderOptions.Default);
            stream.Position = 0;
            return SKBitmap.Decode(stream);
        }

        private static void Near(SKColor actual, SKColor expected, string message)
        {
            Check(Math.Abs(actual.Red - expected.Red) <= 2 && Math.Abs(actual.Green - expected.Green) <= 2 &&
                Math.Abs(actual.Blue - expected.Blue) <= 2 && actual.Alpha == expected.Alpha,
                $"{message}: {actual} vs {expected}");
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
    }
}
