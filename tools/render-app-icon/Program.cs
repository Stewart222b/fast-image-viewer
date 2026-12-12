using System;
using System.Diagnostics;
using System.IO;
using SkiaSharp;

namespace FastImageViewer.IconGen
{
    // Build-time only. Shipping the pre-rendered sizes keeps icon generation,
    // the large source PNG and the macOS tools out of the window startup path.
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (!OperatingSystem.IsMacOS() || args.Length > 1)
            {
                Console.Error.WriteLine("Run on macOS: RenderAppIcon [project-root]");
                return 2;
            }

            string root = Path.GetFullPath(args.Length == 0 ? "." : args[0]);
            string mac = Path.Combine(root, "cross", "macos");
            string source = Path.Combine(mac, "AppIcon.png");
            using var master = SKBitmap.Decode(source);
            if (master == null || master.Width != 1024 || master.Height != 1024 || master.AlphaType != SKAlphaType.Opaque)
                throw new InvalidDataException("Expected an opaque 1024 × 1024 PNG at " + source);
            master.SetImmutable();

            // Downsample the artwork before applying a platform-specific mask
            // so the edge stays crisp even on the smallest taskbar sizes.
            using var artwork = SKImage.FromBitmap(master);
            ExportMac(artwork, Path.Combine(mac, "AppIcon.icns"));
            File.WriteAllBytes(Path.Combine(mac, "MenuBarIcon.png"), MenuBarTemplate());
            File.WriteAllBytes(Path.Combine(root, "cross", "WindowIcon.png"), Render(artwork, 256, true));
            ExportWindows(artwork, Path.Combine(root, "src", "AppIcon.ico"));
            return 0;
        }

        private static byte[] Render(SKImage artwork, int size, bool round)
        {
            var info = new SKImageInfo(size, size, SKColorType.Bgra8888, round ? SKAlphaType.Premul : SKAlphaType.Opaque);
            using var surface = SKSurface.Create(info);
            var canvas = surface.Canvas;
            var bounds = new SKRect(0, 0, size, size);
            if (round)
            {
                canvas.Clear(SKColors.Transparent);
                using var tile = new SKRoundRect(bounds, size * .22f, size * .22f);
                canvas.ClipRoundRect(tile, antialias: true);
            }
            canvas.DrawImage(artwork, bounds, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            using var frame = surface.Snapshot();
            using var png = frame.Encode(SKEncodedImageFormat.Png, 100);
            return png.ToArray();
        }

        private static void ExportMac(SKImage artwork, string output)
        {
            // Supply an opaque square for every scale. Finder and Dock apply
            // the platform mask and edge treatment to the complete tile.
            var temp = Directory.CreateTempSubdirectory("fast-image-viewer-icon-");
            try
            {
                string set = temp.CreateSubdirectory("AppIcon.iconset").FullName;
                foreach (int points in new[] { 16, 32, 128, 256, 512 })
                {
                    string name = Path.Combine(set, $"icon_{points}x{points}");
                    File.WriteAllBytes(name + ".png", Render(artwork, points, false));
                    File.WriteAllBytes(name + "@2x.png", Render(artwork, points * 2, false));
                }

                var start = new ProcessStartInfo("/usr/bin/iconutil")
                {
                    ArgumentList = { "-c", "icns", set, "-o", output },
                    UseShellExecute = false
                };
                using var process = Process.Start(start);
                process.WaitForExit();
                if (process.ExitCode != 0) throw new IOException("iconutil failed to create " + output);
            }
            finally { temp.Delete(true); }
        }

        private static byte[] MenuBarTemplate()
        {
            // The status item uses only alpha. Keep the tilted slide, the sun
            // and one continuous ridge legible at 16 points in either theme.
            using var surface = SKSurface.Create(new SKImageInfo(32, 32, SKColorType.Bgra8888, SKAlphaType.Premul));
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            canvas.Translate(16, 16);
            canvas.RotateDegrees(-8);
            using var ink = new SKPaint
            {
                Color = SKColors.White, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.5f
            };
            using var slide = new SKRoundRect(new SKRect(-12.5f, -10, 12.5f, 10), 4, 4);
            canvas.DrawRoundRect(slide, ink);
            ink.Style = SKPaintStyle.Fill;
            canvas.DrawCircle(5.7f, -4, 2.7f, ink);
            using var ridge = new SKPath();
            ridge.MoveTo(-13, -1.5f);
            ridge.CubicTo(-7, -3, -4, 4, 1, 3.6f);
            ridge.CubicTo(5, 3.4f, 9, .8f, 13, .2f);
            ridge.LineTo(13, 11);
            ridge.LineTo(-13, 11);
            ridge.Close();
            canvas.ClipRoundRect(slide, antialias: true);
            canvas.DrawPath(ridge, ink);
            using var frame = surface.Snapshot();
            using var png = frame.Encode(SKEncodedImageFormat.Png, 100);
            return png.ToArray();
        }

        private static void ExportWindows(SKImage artwork, string output)
        {
            // ICO directory followed by PNG payloads. Zero denotes 256 px in
            // the one-byte width and height fields.
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
            var images = Array.ConvertAll(sizes, size => Render(artwork, size, true));
            using var stream = File.Create(output);
            using var writer = new BinaryWriter(stream);
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                byte side = sizes[i] == 256 ? (byte)0 : (byte)sizes[i];
                writer.Write(side);
                writer.Write(side);
                writer.Write((ushort)0);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write(images[i].Length);
                writer.Write(offset);
                offset += images[i].Length;
            }
            foreach (byte[] image in images) writer.Write(image);
        }
    }
}
