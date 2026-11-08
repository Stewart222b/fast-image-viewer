using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FastImageViewer.Desktop
{
    /// <summary>A clipped, image-sampled surface behind the macOS toolbar.</summary>
    internal sealed class ImageToolbarBackdrop : Control
    {
        private readonly ImageCanvas canvas;
        private readonly bool bottom;
        public static readonly StyledProperty<IBrush> BaseBrushProperty = AvaloniaProperty.Register<ImageToolbarBackdrop, IBrush>(nameof(BaseBrush));
        public IBrush BaseBrush { get { return GetValue(BaseBrushProperty); } set { SetValue(BaseBrushProperty, value); } }

        static ImageToolbarBackdrop()
        {
            AffectsRender<ImageToolbarBackdrop>(BaseBrushProperty);
        }

        internal ImageToolbarBackdrop(ImageCanvas canvas)
            : this(canvas, false)
        {
        }

        internal ImageToolbarBackdrop(ImageCanvas canvas, bool bottom)
        {
            this.canvas = canvas;
            this.bottom = bottom;
            ClipToBounds = true;
            IsHitTestVisible = false;
            Effect = new BlurEffect { Radius = 18 };
            canvas.ViewChanged += InvalidateVisual;
        }

        public override void Render(DrawingContext context)
        {
            var bounds = new Rect(Bounds.Size);
            using (context.PushClip(bounds))
            {
                // Always make the effect input opaque; no desktop pixels can leak
                // through when there is no image or the image has alpha.
                context.FillRectangle(BaseBrush, bounds);
                canvas.DrawToolbarImage(context, bounds, bottom);
            }
        }
    }
}
