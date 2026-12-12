using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using FastImageViewer.Desktop;
using FastImageViewer.Imaging;
using SkiaSharp;

namespace FastImageViewer.CrossTests
{
    // Drive the real window. Record both input-to-ready and input-to-an-offscreen
    // Skia frame. Neither includes GPU presentation, vsync or process startup.
    internal static class ViewerBenchmarks
    {
        const int FileCount = 20000;
        const int Samples = 12;
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        public static void Run(string output, bool metal)
        {
            if (metal && !OperatingSystem.IsMacOS())
                throw new PlatformNotSupportedException("--metal requires macOS.");
            // An explicit location lets two builds read the very same files. Never
            // overwrite an existing directory or delete a caller-supplied location.
            string fixtures = Environment.GetEnvironmentVariable("FIV_BENCHMARK_FIXTURES");
            bool temporary = string.IsNullOrWhiteSpace(fixtures);
            string root = Path.GetFullPath(temporary
                ? Path.Combine(output, "viewer-bench-" + Guid.NewGuid().ToString("N") + ".noindex") : fixtures);
            try
            {
                var folder = Path.Combine(root, "album");
                string Photo(int i) => Path.Combine(folder, "photo" + i + ".jpg");
                var other = Path.Combine(root, "other", "single.jpg");
                var pair = Path.Combine(root, "pair");
                var first = Path.Combine(pair, "1.jpg");
                var second = Path.Combine(pair, "2.jpg");
                var large = Path.Combine(root, "single", "large.jpg");
                var portrait = Path.Combine(root, "portrait");
                var left = Path.Combine(portrait, "1.jpg");
                var right = Path.Combine(portrait, "2.jpg");
                if (!Directory.Exists(root))
                {
                    Directory.CreateDirectory(folder);
                    Directory.CreateDirectory(Path.GetDirectoryName(other));
                    Directory.CreateDirectory(pair);
                    Directory.CreateDirectory(Path.GetDirectoryName(large));
                    var small = Jpeg(320, 180, SKColors.Teal);
                    File.WriteAllBytes(other, small);
                    for (int i = 0; i < FileCount; i++) File.WriteAllBytes(Photo(i), small);
                    File.WriteAllBytes(first, Jpeg(5000, 3200, SKColors.OrangeRed));
                    File.WriteAllBytes(second, Jpeg(5000, 3200, SKColors.RoyalBlue));
                    File.WriteAllBytes(large, Jpeg(8000, 4000, SKColors.DarkOrange));
                    Directory.CreateDirectory(portrait);
                    File.WriteAllBytes(left, CrossTests.InsertExif(File.ReadAllBytes(first), 6));
                    File.WriteAllBytes(right, CrossTests.InsertExif(File.ReadAllBytes(second), 6));
                }
                if (!File.Exists(other) || !File.Exists(large) || !File.Exists(first) || !File.Exists(second) || !File.Exists(left) || !File.Exists(right) ||
                    Directory.GetFiles(folder, "*.jpg").Length != FileCount)
                    throw new InvalidDataException("Expected a complete viewer benchmark fixture directory.");

                var window = new ViewerWindow(Array.Empty<string>(), themePreference: new DesktopThemePreference(Path.Combine(root, "theme.txt")));
                try
                {
                    window.Show();
                    Dispatcher.UIThread.RunJobs();
                    T Field<T>(string name) => (T)typeof(ViewerWindow).GetField(name, Private).GetValue(window);
                    var canvas = Field<ImageCanvas>("canvas");
                    var cache = Field<ImageLoadCache<Picture>>("imageCache");
                    var rotate = typeof(ViewerWindow).GetMethod("Rotate", Private).CreateDelegate<Action<int>>(window);
                    bool Ready(string path) => canvas.HasImage && Field<Picture>("loaded")?.Path == path;
                    void Open(string path)
                    {
                        window.OpenPaths(new[] { path });
                        PumpUntil(() => Ready(path));
                    }

                    var size = PixelSize.FromSize(canvas.Bounds.Size, 1);
                    using var frame = metal ? null : new RenderTargetBitmap(size, new Vector(96, 96));
                    using var gpuFrame = metal ? new MetalBenchmarkFrame(size) : null;
                    void Render()
                    {
                        if (metal) gpuFrame.Render(canvas);
                        else frame.Render(canvas);
                    }
                    Console.WriteLine($"Release benchmark, {size} canvas, {Samples} samples after warmup, times in ms");
                    void Measure(string label, Action<int> action, Action<int> settle = null, Action prepare = null)
                    {
                        var ready = new double[Samples];
                        var rendered = new double[Samples];
                        var total = new double[Samples];
                        for (int i = -2; i < Samples; i++)
                        {
                            prepare?.Invoke();
                            Dispatcher.UIThread.RunJobs();
                            var watch = Stopwatch.StartNew();
                            action(i + 2);
                            double t1 = watch.Elapsed.TotalMilliseconds;
                            Render();
                            double t2 = watch.Elapsed.TotalMilliseconds;
                            settle?.Invoke(i + 2);
                            if (i < 0) continue;
                            ready[i] = t1;
                            rendered[i] = t2;
                            total[i] = watch.Elapsed.TotalMilliseconds;
                        }
                        Console.WriteLine($"{label}: ready={Median(ready):F4} frame={Median(rendered):F4}" +
                            (settle == null ? "" : $" frame+list={Median(total):F4}"));
                    }

                    // Each selection has a fresh decode, including on the warmup iterations.
                    void WaitForAlbum(int index) => PumpUntil(() =>
                        Field<List<string>>("files").Count == FileCount && Field<int>("index") == index);
                    Measure("open JPEG in 20k (fresh list)", i => Open(Photo(1000 + 157 * i)), i =>
                        WaitForAlbum(1000 + 157 * i), prepare: () => Open(other));
                    Measure("open JPEG in 20k (same folder)", i => Open(Photo(5000 + 157 * i)), i =>
                        WaitForAlbum(5000 + 157 * i));
                    Measure("open 32 MP JPEG (decode cache cleared)", _ => { cache.Clear(); Open(large); });
                    Measure("first rotation of 32 MP", _ => rotate(1), prepare: () =>
                    {
                        cache.Clear();
                        Open(large);
                        Render();
                    });
                    Measure("cycle through 32 MP rotations", _ => rotate(1));
                    void Revisit(string a, string b, bool rotated)
                    {
                        Open(a);
                        PumpUntil(() => Field<List<string>>("files").Count == 2);
                        using (cache.LoadAsync(b).GetAwaiter().GetResult()) { }
                        Measure(rotated ? "revisit cached 16 MP EXIF portrait" : "revisit cached 16 MP", i =>
                        {
                            window.Navigate(i % 2 == 0 ? 1 : -1);
                            PumpUntil(() => Ready(i % 2 == 0 ? b : a));
                            if (canvas.View.ImageWidth != (rotated ? 3200 : 5000))
                                throw new InvalidOperationException("Unexpected photo orientation");
                        });
                    }
                    Revisit(left, right, true);
                    Revisit(first, second, false);
                    canvas.ActualSize();
                    Measure("pan 16 MP at 1:1", i => canvas.Pan(i % 2 == 0 ? 10 : -10, 0));
                    Measure("pinch 16 MP", i => canvas.ProcessTrackpadMagnify(i % 2 == 0 ? .25 : -.2, new Point(552, 338)));
                    var translucent = new SKBitmap(1800, 1100, SKColorType.Bgra8888, SKAlphaType.Unpremul);
                    translucent.Erase(new SKColor(60, 120, 200, 96));
                    typeof(ViewerWindow).GetMethod("SetClipboardImage", Private).Invoke(window, new object[] { translucent });
                    canvas.ActualSize();
                    canvas.ToggleCheckerboard();
                    Measure("pan translucent at 1:1 with checker", i => canvas.Pan(i % 2 == 0 ? 10 : -10, 0));
                }
                finally { window.Close(); }
            }
            finally { if (temporary && Directory.Exists(root)) Directory.Delete(root, true); }
        }

        static double Median(double[] values)
        {
            Array.Sort(values);
            return (values[(values.Length - 1) / 2] + values[values.Length / 2]) * .5;
        }

        static void PumpUntil(Func<bool> ready)
        {
            var watch = Stopwatch.StartNew();
            while (!ready())
            {
                Dispatcher.UIThread.RunJobs();
                if (watch.Elapsed.TotalSeconds > 30) throw new TimeoutException("Viewer did not reach expected state");
                System.Threading.Thread.Yield();
            }
        }

        static byte[] Jpeg(int width, int height, SKColor color)
        {
            using var pixels = new SKBitmap(width, height);
            using var canvas = new SKCanvas(pixels);
            using var gradient = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(width, height),
                new[] { color, SKColors.White, color }, SKShaderTileMode.Clamp);
            using var paint = new SKPaint { Shader = gradient };
            canvas.DrawRect(0, 0, width, height, paint);
            using var encoded = pixels.Encode(SKEncodedImageFormat.Jpeg, 92);
            return encoded.ToArray();
        }
    }
}
