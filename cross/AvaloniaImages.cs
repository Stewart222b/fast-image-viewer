using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using FastImageViewer.Imaging;
using SkiaSharp;

namespace FastImageViewer.Desktop
{
    internal static class AvaloniaImages
    {
        public static WriteableBitmap FromOriented(SKBitmap bitmap, int exifQuarterTurns, bool flipHorizontal, int userQuarterTurns)
        {
            if (bitmap == null) throw new System.ArgumentNullException("bitmap");
            if (exifQuarterTurns % 4 == 0 && !flipHorizontal && userQuarterTurns % 4 == 0 &&
                bitmap.ColorType == SKColorType.Bgra8888 && bitmap.AlphaType == SKAlphaType.Unpremul)
                return From(bitmap);

            using (var oriented = ImageOrientation.Apply(bitmap, exifQuarterTurns, flipHorizontal, userQuarterTurns))
                return From(oriented);
        }

        public static WriteableBitmap From(SKBitmap bitmap)
        {
            var image = new WriteableBitmap(new PixelSize(bitmap.Width, bitmap.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
            using (var buffer = image.Lock())
                PixelCopy.CopyBgra(bitmap, buffer.Address, buffer.RowBytes);
            return image;
        }
    }
}
