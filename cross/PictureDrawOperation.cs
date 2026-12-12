using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace FastImageViewer.Desktop
{
    // A recorded draw can outlive the cache lease on the UI thread. An SKImage
    // made from an immutable bitmap retains its pixel storage without copying it.
    internal sealed class PictureDrawOperation : ICustomDrawOperation
    {
        private readonly SKImage image;
        private readonly uint imageId;
        private readonly int turns;
        private readonly bool flip;
        private readonly BitmapInterpolationMode mode;
        private readonly FittedImageCache fitted;

        public Rect Bounds { get; }

        public PictureDrawOperation(SKBitmap pixels, Rect bounds, int turns, bool flip, BitmapInterpolationMode mode, FittedImageCache fitted)
        {
            image = SKImage.FromBitmap(pixels);
            imageId = image.UniqueId;
            Bounds = bounds;
            this.turns = turns;
            this.flip = flip;
            this.mode = mode;
            this.fitted = fitted;
        }

        public void Render(ImmediateDrawingContext context)
        {
            var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (feature == null)
            {
                using var source = SKBitmap.FromImage(image);
                using var bitmap = AvaloniaImages.FromOriented(source, turns, flip, 0);
                context.DrawBitmap(bitmap, Bounds);
                return;
            }

            using var lease = feature.Lease();
            var canvas = lease.SkCanvas;
            using var paint = lease.CurrentOpacity < 1
                ? new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(255 * lease.CurrentOpacity)) }
                : null;
            var matrix = canvas.TotalMatrix;
            bool aligned = IsPixelAligned(matrix);
            if (!aligned && fitted != null && lease.GrContext == null && TryDrawFitted(canvas, matrix, paint)) return;
            Draw(canvas, Bounds.ToSKRect(), aligned ? SKSamplingOptions.Default : mode.ToSKSamplingOptions(), paint);
        }

        private bool TryDrawFitted(SKCanvas canvas, SKMatrix matrix, SKPaint paint)
        {
            if (matrix.SkewX != 0 || matrix.SkewY != 0 || matrix.ScaleX <= 0 || matrix.ScaleY <= 0) return false;
            var rect = matrix.MapRect(Bounds.ToSKRect());
            int x = (int)Math.Floor(rect.Left), y = (int)Math.Floor(rect.Top);
            int width = (int)Math.Ceiling(rect.Right) - x, height = (int)Math.Ceiling(rect.Bottom) - y;
            if (width <= 0 || height <= 0 || (long)width * height > FittedImageCache.Budget / 4 ||
                (long)width * height >= (long)image.Width * image.Height) return false;

            // For an opaque photo, cache just the covered pixel centres. This
            // allows a plain copy on every redraw. Leave exact half-pixel ties
            // to Skia because their coverage depends on the edge and rotation.
            var covered = SKRectI.Round(rect);
            bool opaque = image.AlphaType == SKAlphaType.Opaque && covered.Width > 0 && covered.Height > 0 &&
                Math.Abs(rect.Left - covered.Left) < .5f && Math.Abs(rect.Top - covered.Top) < .5f &&
                Math.Abs(rect.Right - covered.Right) < .5f && Math.Abs(rect.Bottom - covered.Bottom) < .5f;
            if (opaque)
            {
                x = covered.Left;
                y = covered.Top;
                width = covered.Width;
                height = covered.Height;
            }
            // Preserve fractional edge positions and DPI exactly. The same image at
            // a different size, orientation or subpixel offset needs a fresh raster.
            rect.Offset(-x, -y);
            var key = new FittedImageCache.Key(imageId, rect, turns, flip);
            using var raster = fitted.Find(key) ?? Rasterize(key, width, height, opaque);
            using var restore = new SKAutoCanvasRestore(canvas);
            canvas.ResetMatrix();
            canvas.DrawImage(raster, x, y, SKSamplingOptions.Default, paint);
            return true;
        }

        private SKImage Rasterize(FittedImageCache.Key key, int width, int height, bool opaque)
        {
            var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, opaque ? SKAlphaType.Opaque : SKAlphaType.Premul);
            try
            {
                using (var canvas = new SKCanvas(bitmap))
                {
                    if (!opaque) canvas.Clear(SKColors.Transparent);
                    Draw(canvas, key.Destination, mode.ToSKSamplingOptions(), null);
                }
                return fitted.Store(key, bitmap);
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
        }

        private void Draw(SKCanvas canvas, SKRect rect, SKSamplingOptions sampling, SKPaint paint)
        {
            if (!flip && turns == 0)
            {
                canvas.DrawImage(image, rect, sampling, paint);
                return;
            }
            using var restore = new SKAutoCanvasRestore(canvas);
            canvas.Translate(rect.MidX, rect.MidY);
            if (flip) canvas.Scale(-1, 1);
            if (turns != 0) canvas.RotateDegrees(turns * 90);
            bool swap = (turns & 1) != 0;
            float halfWidth = (swap ? rect.Height : rect.Width) / 2;
            float halfHeight = (swap ? rect.Width : rect.Height) / 2;
            canvas.DrawImage(image, new SKRect(-halfWidth, -halfHeight, halfWidth, halfHeight), sampling, paint);
        }

        private bool IsPixelAligned(SKMatrix matrix)
        {
            if (matrix.SkewX != 0 || matrix.SkewY != 0) return false;
            bool swap = (turns & 1) != 0;
            if (Math.Abs(Bounds.Width * matrix.ScaleX - (swap ? image.Height : image.Width)) > .0001 ||
                Math.Abs(Bounds.Height * matrix.ScaleY - (swap ? image.Width : image.Height)) > .0001) return false;
            double x = Bounds.X * matrix.ScaleX + matrix.TransX;
            double y = Bounds.Y * matrix.ScaleY + matrix.TransY;
            return Math.Abs(x - Math.Round(x)) < .0001 && Math.Abs(y - Math.Round(y)) < .0001;
        }

        public bool Equals(ICustomDrawOperation other)
        {
            return other is PictureDrawOperation op && imageId == op.imageId &&
                Bounds == op.Bounds && turns == op.turns && flip == op.flip && mode == op.mode;
        }

        public bool HitTest(Point point) => Bounds.Contains(point);
        public void Dispose() => image.Dispose();
    }
}
