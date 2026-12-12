using System;
using System.Collections.Generic;
using SkiaSharp;

namespace FastImageViewer.Desktop
{
    // Software rendering has no GPU texture cache. Keep a few exact, uncomposited
    // fit-to-window rasters. Zooming and pixel mode always use the decoded source.
    internal sealed class FittedImageCache : IDisposable
    {
        internal const long Budget = 32L * 1024 * 1024;
        private const int Capacity = 8;
        internal readonly record struct Key(uint ImageId, SKRect Destination, int Turns, bool Flip);
        private readonly List<(Key Key, SKBitmap Bitmap)> entries = new(Capacity);
        private long bytes;
        private bool disposed;

        // Each draw gets its own native reference. The UI may detach the canvas
        // and clear the cache while the render thread is still using that frame.
        internal SKImage Find(Key key)
        {
            lock (entries)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    if (entry.Key != key) continue;
                    entries.RemoveAt(i);
                    entries.Add(entry);
                    return SKImage.FromBitmap(entry.Bitmap);
                }
            }
            return null;
        }

        internal SKImage Store(Key key, SKBitmap bitmap)
        {
            bitmap.SetImmutable();
            var result = SKImage.FromBitmap(bitmap);
            lock (entries)
            {
                if (disposed || bitmap.ByteCount > Budget)
                {
                    bitmap.Dispose();
                    return result;
                }
                while (entries.Count >= Capacity || bytes + bitmap.ByteCount > Budget)
                {
                    var oldest = entries[0].Bitmap;
                    entries.RemoveAt(0);
                    bytes -= oldest.ByteCount;
                    oldest.Dispose();
                }
                entries.Add((key, bitmap));
                bytes += bitmap.ByteCount;
            }
            return result;
        }

        public void Dispose()
        {
            lock (entries)
            {
                disposed = true;
                foreach (var entry in entries) entry.Bitmap.Dispose();
                entries.Clear();
                bytes = 0;
            }
        }
    }
}
