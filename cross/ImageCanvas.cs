using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering;
using Avalonia.Threading;
using FastImageViewer.Core;
using SkiaSharp;

namespace FastImageViewer.Desktop
{
    public sealed class ImageCanvas : Control, ICustomHitTest
    {
        private readonly Viewport view = new Viewport();
        private readonly WheelZoom wheel;
        private readonly WheelNavigation navigation = new WheelNavigation();
        private readonly DispatcherTimer timer;
        public static readonly StyledProperty<IBrush> CanvasBrushProperty = AvaloniaProperty.Register<ImageCanvas, IBrush>(nameof(CanvasBrush), new SolidColorBrush(Color.FromRgb(32, 32, 32)));
        public static readonly StyledProperty<IBrush> CheckerDarkProperty = AvaloniaProperty.Register<ImageCanvas, IBrush>(nameof(CheckerDark), new SolidColorBrush(Color.FromRgb(56, 56, 56)));
        public static readonly StyledProperty<IBrush> CheckerLightProperty = AvaloniaProperty.Register<ImageCanvas, IBrush>(nameof(CheckerLight), new SolidColorBrush(Color.FromRgb(68, 68, 68)));
        public IBrush CanvasBrush { get { return GetValue(CanvasBrushProperty); } set { SetValue(CanvasBrushProperty, value); } }
        public IBrush CheckerDark { get { return GetValue(CheckerDarkProperty); } set { SetValue(CheckerDarkProperty, value); } }
        public IBrush CheckerLight { get { return GetValue(CheckerLightProperty); } set { SetValue(CheckerLightProperty, value); } }

        static ImageCanvas() { AffectsRender<ImageCanvas>(CanvasBrushProperty, CheckerDarkProperty, CheckerLightProperty); }
        private Bitmap bitmap;
        // The window owns these pixels through its cache lease or clipboard.
        private SKBitmap pixels;
        private FittedImageCache fitted;
        private int turns;
        private bool flip;
        private bool pixelMode;
        private bool checkerboard;
        private DrawingBrush checkerBrush;
        private readonly Cursor arrowCursor = new Cursor(StandardCursorType.Arrow);
        private readonly Cursor handCursor = new Cursor(StandardCursorType.Hand);
        private readonly Cursor dragCursor = new Cursor(StandardCursorType.SizeAll);
        private bool dragging;
        private double refineAt;
        private Point lastPoint;
        private TopLevel topLevel;

        public Viewport View { get { return view; } }
        public bool HasImage { get { return bitmap != null || pixels != null; } }
        public bool IsZoomAnimating { get { return wheel.IsActive; } }
        public event Action ViewChanged;
        public event Action<int> Navigate;
        public event Action ToggleActualSize;

        public bool PixelMode
        {
            get { return pixelMode; }
            set
            {
                if (pixelMode == value) return;
                pixelMode = value;
                Changed();
            }
        }

        public double DpiScale
        {
            get
            {
                var top = TopLevel.GetTopLevel(this);
                return top == null || top.RenderScaling <= 0 ? 1 : top.RenderScaling;
            }
        }

        public ImageCanvas()
        {
            this.Bind(CanvasBrushProperty, this.GetResourceObservable("Viewer.Canvas"));
            this.Bind(CheckerDarkProperty, this.GetResourceObservable("Viewer.CheckerDark"));
            this.Bind(CheckerLightProperty, this.GetResourceObservable("Viewer.CheckerLight"));
            wheel = new WheelZoom(view);
            Focusable = true;
            ClipToBounds = true;
            Cursor = arrowCursor;
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            timer.Tick += delegate { AdvanceWheelZoom(Timestamp); };
            if (OperatingSystem.IsMacOS())
                PointerTouchPadGestureMagnify += OnTouchPadMagnify;
        }

        public void SetImage(Bitmap image, int width, int height, bool preserveView = false)
        {
            ReplaceBitmap(image);
            SetImageSize(width, height, preserveView);
        }

        internal void SetPixels(SKBitmap source, int width, int height, int exifTurns, bool flipHorizontal,
            int userTurns, bool preserveView = false)
        {
            ReplaceBitmap(null);
            source.SetImmutable();
            pixels = source;
            flip = flipHorizontal;
            turns = ExifOrientation.CombinedTurns(exifTurns, flip, userTurns);
            bool swapped = (turns & 1) != 0;
            SetImageSize(swapped ? height : width, swapped ? width : height, preserveView);
        }

        private void SetImageSize(int width, int height, bool preserveView)
        {
            CancelWheelZoom();
            view.DeviceScale = DpiScale;
            view.SetImage(width, height, preserveView);
            Cursor = handCursor;
            Changed();
        }

        public void ClearImage()
        {
            CancelWheelZoom();
            navigation.Reset();
            fitted?.Dispose();
            fitted = null;
            ReplaceBitmap(null);
            dragging = false;
            Cursor = arrowCursor;
            Changed();
        }

        public void Fit()
        {
            CancelWheelZoom();
            view.DeviceScale = DpiScale;
            view.Fit();
            Changed();
        }

        public void ActualSize()
        {
            CancelWheelZoom();
            view.DeviceScale = DpiScale;
            view.ActualSize();
            view.ZoomAt(1 / DpiScale, Bounds.Width / 2, Bounds.Height / 2);
            Changed();
        }

        public void Zoom(double factor)
        {
            CancelWheelZoom();
            if (!HasImage) return;
            view.ZoomAt(factor, Bounds.Width / 2, Bounds.Height / 2);
            Changed();
        }

        public void Pan(double x, double y)
        {
            CancelWheelZoom();
            if (!HasImage) return;
            view.Pan(x, y);
            Changed();
        }

        public void ToggleCheckerboard()
        {
            checkerboard = !checkerboard;
            InvalidateVisual();
        }

        public void CancelWheelZoom()
        {
            bool active = wheel.IsActive || refineAt != 0;
            refineAt = 0;
            wheel.Cancel();
            UpdateTimer();
            if (active) InvalidateVisual();
        }

        public void ProcessWheel(double delta, Point anchor, bool navigate)
        {
            if (!HasImage || delta == 0) return;
            if (navigate)
            {
                CancelWheelZoom();
                int steps = navigation.Add((int)Math.Round(delta));
                for (int i = 0; i < Math.Abs(steps); i++)
                    if (Navigate != null) Navigate(Math.Sign(steps));
                return;
            }
            navigation.Reset();
            refineAt = 0;
            wheel.Process(delta, new ImagePoint(anchor.X, anchor.Y), Timestamp, true);
            UpdateTimer();
            Changed();
        }

        /// <summary>Applies a macOS trackpad pan in Avalonia logical points.</summary>
        public void ProcessTrackpadPan(double deltaX, double deltaY)
        {
            if (!HasImage || !IsFinite(deltaX) || !IsFinite(deltaY) || (deltaX == 0 && deltaY == 0)) return;
            view.Pan(deltaX, deltaY);
            TrackpadChanged();
        }

        /// <summary>Applies one incremental macOS trackpad magnification.</summary>
        public void ProcessTrackpadMagnify(double magnification, Point anchor)
        {
            if (!HasImage || !IsFinite(magnification) || magnification <= -1 || !IsFinite(anchor.X) || !IsFinite(anchor.Y)) return;
            view.ZoomAt(1 + magnification, anchor.X, anchor.Y);
            TrackpadChanged();
        }

        private void TrackpadChanged()
        {
            wheel.Cancel();
            navigation.Reset();
            // Match wheel interaction: filter quickly while moving, then
            // redraw at full quality without applying any further movement.
            refineAt = Timestamp + WheelZoom.Duration;
            UpdateTimer();
            Changed();
        }

        private void OnTouchPadMagnify(object sender, PointerDeltaEventArgs e)
        {
            ProcessTrackpadMagnify(e.Delta.X, e.GetPosition(this));
            e.Handled = true;
        }

        public bool HitTest(Point point)
        {
            return point.X >= 0 && point.Y >= 0 && point.X <= Bounds.Width && point.Y <= Bounds.Height;
        }

        public override void Render(DrawingContext context)
        {
            var viewport = new Rect(Bounds.Size);
            var rect = new Rect(view.OffsetX, view.OffsetY, view.ImageWidth * view.Scale, view.ImageHeight * view.Scale);
            if (!HasImage || !rect.Intersects(viewport))
            {
                context.FillRectangle(CanvasBrush, viewport);
                return;
            }
            bool opaque = pixels?.AlphaType == SKAlphaType.Opaque;
            if (!opaque || !rect.Contains(viewport)) context.FillRectangle(CanvasBrush, viewport);
            if (checkerboard && !opaque) DrawChecker(context, rect);
            var mode = pixelMode
                ? BitmapInterpolationMode.None
                : (wheel.IsActive || dragging || refineAt != 0 ? BitmapInterpolationMode.LowQuality : BitmapInterpolationMode.HighQuality);
            DrawPicture(context, rect, mode);
        }

        private void DrawPicture(DrawingContext context, Rect rect, BitmapInterpolationMode mode)
        {
            if (pixels != null)
            {
                var cache = view.IsFit && mode == BitmapInterpolationMode.HighQuality
                    ? fitted ??= new FittedImageCache() : null;
                context.Custom(new PictureDrawOperation(pixels, rect, turns, flip, mode, cache));
                return;
            }
            // Setting the attached property during Render invalidates the visual and aborts the pass.
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = mode }))
                context.DrawImage(bitmap, rect);
        }

        protected override void OnSizeChanged(SizeChangedEventArgs e)
        {
            base.OnSizeChanged(e);
            UpdateViewport(e.NewSize);
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            topLevel = TopLevel.GetTopLevel(this);
            if (topLevel != null) topLevel.ScalingChanged += OnScalingChanged;
            UpdateViewport(Bounds.Size);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            if (topLevel != null) topLevel.ScalingChanged -= OnScalingChanged;
            topLevel = null;
            fitted?.Dispose();
            fitted = null;
            CancelWheelZoom();
            base.OnDetachedFromVisualTree(e);
        }

        private void OnScalingChanged(object sender, EventArgs e)
        {
            UpdateViewport(Bounds.Size);
        }

        private void UpdateViewport(Size size)
        {
            CancelWheelZoom();
            double previousDpi = view.DeviceScale;
            view.DeviceScale = DpiScale;
            if (!view.IsFit && previousDpi != view.DeviceScale)
                view.ZoomAt(previousDpi / view.DeviceScale, view.ViewportWidth / 2, view.ViewportHeight / 2);
            view.Resize(size.Width, size.Height);
            Changed();
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            if (!HasImage) return;
            double steps = e.Delta.Y;
            if (Math.Abs(steps) < 1e-9) steps = e.Delta.X;
            ProcessWheel(steps * 120.0, e.GetPosition(this), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            e.Handled = true;
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            var point = e.GetCurrentPoint(this);
            var properties = point.Properties;
            CancelWheelZoom();
            Focus();
            if (properties.IsXButton1Pressed || properties.IsXButton2Pressed)
            {
                if (Navigate != null) Navigate(properties.IsXButton1Pressed ? -1 : 1);
                e.Handled = true;
                return;
            }
            if (!HasImage || !properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2)
            {
                dragging = false;
                e.Pointer.Capture(null);
                if (ToggleActualSize != null) ToggleActualSize();
            }
            else
            {
                lastPoint = point.Position;
                e.Pointer.Capture(this);
                dragging = true;
                Cursor = dragCursor;
            }
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (!dragging) return;
            var point = e.GetPosition(this);
            double dx = point.X - lastPoint.X;
            double dy = point.Y - lastPoint.Y;
            lastPoint = point;
            if (!HasImage) return;
            view.Pan(dx, dy);
            Changed();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (e.InitialPressMouseButton == MouseButton.Left)
            {
                if (dragging) InvalidateVisual();
                dragging = false;
                e.Pointer.Capture(null);
                Cursor = HasImage ? handCursor : arrowCursor;
            }
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            if (dragging) InvalidateVisual();
            dragging = false;
            Cursor = HasImage ? handCursor : arrowCursor;
            base.OnPointerCaptureLost(e);
        }

        private void AdvanceWheelZoom(double timestamp)
        {
            bool changed = wheel.Tick(timestamp);
            if (refineAt != 0 && timestamp >= refineAt)
            {
                refineAt = 0;
                InvalidateVisual();
            }
            UpdateTimer();
            if (changed) Changed();
        }

        private void UpdateTimer()
        {
            bool active = wheel.IsActive || refineAt != 0;
            if (active && !timer.IsEnabled) timer.Start();
            else if (!active && timer.IsEnabled) timer.Stop();
        }

        private void Changed()
        {
            InvalidateVisual();
            if (ViewChanged != null) ViewChanged();
        }

        /// <summary>Draws only image pixels that geometrically overlap a toolbar band.</summary>
        internal void DrawToolbarImage(DrawingContext context, Rect strip, bool bottom = false)
        {
            if (!HasImage || strip.Width <= 0 || strip.Height <= 0 || view.Scale <= 0) return;
            double bandY = bottom ? view.ViewportHeight : -strip.Height;
            var band = new Rect(0, bandY, Math.Min(strip.Width, view.ViewportWidth), strip.Height);
            var image = new Rect(view.OffsetX, view.OffsetY,
                view.ImageWidth * view.Scale, view.ImageHeight * view.Scale);
            var intersection = image.Intersect(band);
            if (intersection.Width <= 0 || intersection.Height <= 0) return;

            // Use the same transform as the stage. Clipping in toolbar space
            // also covers rotated and mirrored previews without resampling a strip.
            using (context.PushClip(new Rect(intersection.X, intersection.Y - bandY, intersection.Width, intersection.Height)))
                DrawPicture(context, new Rect(image.X, image.Y - bandY, image.Width, image.Height), BitmapInterpolationMode.LowQuality);
        }

        private void ReplaceBitmap(Bitmap image)
        {
            if (bitmap != null) bitmap.Dispose();
            bitmap = image;
            pixels = null;
        }

        private void DrawChecker(DrawingContext context, Rect rect)
        {
            Rect visible = rect.Intersect(new Rect(Bounds.Size));
            if (visible.Width <= 0 || visible.Height <= 0) return;
            if (checkerBrush == null)
            {
                var tile = new DrawingGroup();
                using (var drawing = tile.Open())
                {
                    drawing.FillRectangle(CheckerDark, new Rect(0, 0, 16, 16));
                    drawing.FillRectangle(CheckerLight, new Rect(8, 0, 8, 8));
                    drawing.FillRectangle(CheckerLight, new Rect(0, 8, 8, 8));
                }
                checkerBrush = new DrawingBrush(tile)
                {
                    TileMode = TileMode.Tile,
                    DestinationRect = new RelativeRect(0, 0, 16, 16, RelativeUnit.Absolute)
                };
            }
            // Anchor the pattern to the viewport, even as the image edges move.
            using (context.PushClip(visible))
                context.FillRectangle(checkerBrush, new Rect(Bounds.Size));
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == CheckerDarkProperty || change.Property == CheckerLightProperty)
                checkerBrush = null;
        }

        private static double Timestamp { get { return (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency; } }
        private static bool IsFinite(double value) { return !Double.IsNaN(value) && !Double.IsInfinity(value); }
    }
}
