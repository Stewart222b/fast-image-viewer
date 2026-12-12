using System;
using FastImageViewer.Core;
using SkiaSharp;

namespace FastImageViewer.Imaging
{
    public static class ImageOrientation
    {
        public static SKBitmap Apply(SKBitmap source, int exifQuarterTurns, bool flipHorizontal, int userQuarterTurns)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            int turns = ExifOrientation.CombinedTurns(exifQuarterTurns, flipHorizontal, userQuarterTurns);
            if (source.ColorType == SKColorType.Bgra8888 &&
                (source.AlphaType == SKAlphaType.Unpremul || source.AlphaType == SKAlphaType.Opaque))
            {
                var result = Transform(source, turns, flipHorizontal);
                // The native pixel pointer alone does not root its managed owner.
                GC.KeepAlive(source);
                return result;
            }

            var converted = new SKBitmap(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            using (var canvas = new SKCanvas(converted))
                canvas.DrawBitmap(source, 0, 0);
            if (turns == 0 && !flipHorizontal) return converted;
            using (converted) return Transform(converted, turns, flipHorizontal);
        }

        public static SKBitmap Rotate(SKBitmap source, int quarterTurns) => Apply(source, 0, false, quarterTurns);
        public static SKBitmap FlipHorizontal(SKBitmap source) => Apply(source, 0, true, 0);

        // Materialize pixels only when exporting or using a non-Skia renderer.
        // A single pass keeps straight alpha and arbitrary source row padding.
        private static unsafe SKBitmap Transform(SKBitmap source, int turns, bool flip)
        {
            int width = source.Width, height = source.Height;
            bool swap = (turns & 1) != 0;
            var dest = new SKBitmap(swap ? height : width, swap ? width : height,
                SKColorType.Bgra8888, SKAlphaType.Unpremul);
            byte* src = (byte*)source.GetPixels();
            byte* dst = (byte*)dest.GetPixels();
            int srcStride = source.RowBytes, dstStride = dest.RowBytes;

            if (!swap)
            {
                bool reverse = (turns == 2) ^ flip;
                for (int y = 0; y < height; y++)
                {
                    uint* from = (uint*)(src + y * srcStride);
                    uint* to = (uint*)(dst + (turns == 2 ? height - 1 - y : y) * dstStride);
                    if (reverse)
                        for (int x = 0; x < width; x++) to[width - 1 - x] = from[x];
                    else
                        Buffer.MemoryCopy(from, to, dstStride, width * 4);
                }
                return dest;
            }

            // Transpose a small block at a time so adjacent columns reuse cache
            // lines instead of touching one pixel per row across the entire image.
            const int block = 32;
            bool reverseX = (turns == 1) ^ flip;
            for (int top = 0; top < height; top += block)
            for (int left = 0; left < width; left += block)
            {
                int bottom = Math.Min(top + block, height);
                int right = Math.Min(left + block, width);
                for (int x = left; x < right; x++)
                {
                    int row = turns == 1 ? x : width - 1 - x;
                    uint* to = (uint*)(dst + row * dstStride);
                    for (int y = top; y < bottom; y++)
                        to[reverseX ? height - 1 - y : y] = ((uint*)(src + y * srcStride))[x];
                }
            }
            return dest;
        }
    }
}
