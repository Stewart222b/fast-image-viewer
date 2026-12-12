using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FastImageViewer
{
    // The viewport works in original image pixels; the bitmap can be a bounded preview.
    public sealed class ImageSurface : FrameworkElement
    {
        public static readonly DependencyProperty BackgroundProperty = System.Windows.Controls.Panel.BackgroundProperty.AddOwner(
            typeof(ImageSurface), new FrameworkPropertyMetadata(Brushes.WhiteSmoke, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty CheckerBrushProperty = DependencyProperty.Register("CheckerBrush", typeof(Brush), typeof(ImageSurface),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public Brush Background { get { return (Brush)GetValue(BackgroundProperty); } set { SetValue(BackgroundProperty, value); } }
        public Brush CheckerBrush { get { return (Brush)GetValue(CheckerBrushProperty); } set { SetValue(CheckerBrushProperty, value); } }
        public readonly Viewport View = new Viewport();
        private BitmapSource source;
        private Matrix orientation = Matrix.Identity;
        private bool swapped;
        public bool HasImage { get { return source != null; } }
        // Keep the public oriented-bitmap view for callers that need pixels.
        // Rendering only needs the decoded source and its drawing transform.
        internal Lazy<BitmapSource> DisplayPixels { get; private set; }
        public BitmapSource Bitmap { get { return HasImage ? DisplayPixels.Value : null; } }
        public event Action ViewChanged;
        public event Action<int> Navigate;
        public event Action ToggleActualSize;
        private bool pixelMode;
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
        public bool IsDragging { get; private set; }
        private Point lastPoint;
        private bool checkerboard;
        private readonly DrawingBrush checker;
        private readonly WheelZoom wheelZoom;
        private readonly WheelNavigation wheelNavigation = new WheelNavigation();
        private bool renderingSubscribed;
        public bool IsZoomAnimating { get { return wheelZoom.IsActive; } }
        private static double Timestamp { get { return (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency; } }

        public ImageSurface()
        {
            wheelZoom = new WheelZoom(View);
            Focusable = true;
            ClipToBounds = true;
            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(56, 56, 56)), null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
            drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(68, 68, 68)), null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
            drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(68, 68, 68)), null, new RectangleGeometry(new Rect(8, 8, 8, 8))));
            checker = new DrawingBrush(drawing) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 16, 16), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
            checker.Freeze();
            SizeChanged += delegate { CancelWheelZoom(); View.DeviceScale = DpiScale; View.Resize(ActualWidth, ActualHeight); Changed(); };
            Unloaded += delegate { CancelWheelZoom(); wheelNavigation.Reset(); };
            LostMouseCapture += delegate
            {
                if (IsDragging) InvalidateVisual();
                IsDragging = false;
                Cursor = HasImage ? Cursors.Hand : Cursors.Arrow;
            };
        }

        public double DpiScale
        {
            get
            {
                var source = PresentationSource.FromVisual(this);
                return source == null || source.CompositionTarget == null ? 1 : source.CompositionTarget.TransformToDevice.M11;
            }
        }

        public void SetImage(BitmapSource bitmap, int width, int height, bool preserveView = false)
        {
            SetImage(bitmap, width, height, preserveView, 0, false);
        }

        internal void SetImage(BitmapSource bitmap, int width, int height, bool preserveView, int turns, bool flip)
        {
            CancelWheelZoom();
            source = bitmap;
            swapped = (turns & 1) != 0;
            var matrix = Matrix.Identity;
            matrix.Rotate(turns * 90);
            if (flip) matrix.Scale(-1, 1);
            orientation = matrix;
            // Capture the frozen source and matrix by value. A clipboard worker
            // can finish this snapshot even after navigation replaces the view.
            DisplayPixels = new Lazy<BitmapSource>(delegate
            {
                if (matrix.IsIdentity) return bitmap;
                var transformed = new TransformedBitmap(bitmap, new MatrixTransform(matrix));
                transformed.Freeze();
                return transformed;
            });
            View.DeviceScale = DpiScale;
            View.SetImage(swapped ? height : width, swapped ? width : height, preserveView);
            Cursor = Cursors.Hand;
            Changed();
        }

        public void ClearImage()
        {
            CancelWheelZoom();
            wheelNavigation.Reset();
            source = null;
            DisplayPixels = null;
            if (IsMouseCaptured) ReleaseMouseCapture();
            Cursor = Cursors.Arrow;
            Changed();
        }

        public void Fit() { CancelWheelZoom(); View.DeviceScale = DpiScale; View.Fit(); Changed(); }
        public void ActualSize()
        {
            CancelWheelZoom();
            View.DeviceScale = DpiScale;
            View.ActualSize();
            View.ZoomAt(1 / DpiScale, ActualWidth / 2, ActualHeight / 2);
            Changed();
        }
        public void Zoom(double factor) { CancelWheelZoom(); if (!HasImage) return; View.ZoomAt(factor, ActualWidth / 2, ActualHeight / 2); Changed(); }
        public void Pan(double x, double y) { CancelWheelZoom(); if (!HasImage) return; View.Pan(x, y); Changed(); }
        public void ToggleCheckerboard() { checkerboard = !checkerboard; InvalidateVisual(); }
        public void Changed() { InvalidateVisual(); if (ViewChanged != null) ViewChanged(); }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Background, null, new Rect(RenderSize));
            if (!HasImage) return;
            var rect = new Rect(View.OffsetX, View.OffsetY, View.ImageWidth * View.Scale, View.ImageHeight * View.Scale);
            if (!rect.IntersectsWith(new Rect(RenderSize))) return;
            if (checkerboard) dc.DrawRectangle(CheckerBrush ?? checker, null, rect);
            var mode = PixelMode ? BitmapScalingMode.NearestNeighbor :
                (IsZoomAnimating || IsDragging ? BitmapScalingMode.LowQuality : BitmapScalingMode.HighQuality);
            if (RenderOptions.GetBitmapScalingMode(this) != mode) RenderOptions.SetBitmapScalingMode(this, mode);
            if (orientation.IsIdentity)
            {
                dc.DrawImage(source, rect);
                return;
            }
            var matrix = orientation;
            matrix.Translate(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
            var transform = new MatrixTransform(matrix);
            transform.Freeze();
            double width = swapped ? rect.Height : rect.Width;
            double height = swapped ? rect.Width : rect.Height;
            dc.PushTransform(transform);
            dc.DrawImage(source, new Rect(-width / 2, -height / 2, width, height));
            dc.Pop();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!HasImage) return;
            ProcessWheel(e.Delta, e.GetPosition(this), (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
            e.Handled = true;
        }

        public void ProcessWheel(int delta, Point anchor, bool navigate)
        {
            if (!HasImage || delta == 0) return;
            if (navigate)
            {
                CancelWheelZoom();
                int steps = wheelNavigation.Add(delta);
                for (int i = 0; i < Math.Abs(steps); i++)
                    if (Navigate != null) Navigate(Math.Sign(steps));
                return;
            }
            wheelNavigation.Reset();
            wheelZoom.Process(delta, anchor, Timestamp, SystemParameters.ClientAreaAnimation);
            UpdateRenderingSubscription();
            Changed();
        }

        public void AdvanceWheelZoom(double timestamp)
        {
            bool changed = wheelZoom.Tick(timestamp);
            UpdateRenderingSubscription();
            if (changed) Changed();
        }

        public void CancelWheelZoom()
        {
            bool active = wheelZoom.IsActive;
            wheelZoom.Cancel();
            UpdateRenderingSubscription();
            if (active) InvalidateVisual();
        }

        private void UpdateRenderingSubscription()
        {
            if (wheelZoom.IsActive == renderingSubscribed) return;
            if (wheelZoom.IsActive) CompositionTarget.Rendering += RenderWheelZoom;
            else CompositionTarget.Rendering -= RenderWheelZoom;
            renderingSubscribed = wheelZoom.IsActive;
        }

        private void RenderWheelZoom(object sender, EventArgs e) { AdvanceWheelZoom(Timestamp); }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
            CancelWheelZoom();
            Focus();
            if (e.ChangedButton == MouseButton.XButton1 || e.ChangedButton == MouseButton.XButton2)
            {
                if (Navigate != null) Navigate(e.ChangedButton == MouseButton.XButton1 ? -1 : 1);
                e.Handled = true;
            }
            if (!HasImage || e.ChangedButton != MouseButton.Left) return;
            if (e.ClickCount == 2)
            {
                if (ToggleActualSize != null) ToggleActualSize();
            }
            else
            {
                lastPoint = e.GetPosition(this);
                IsDragging = CaptureMouse();
                Cursor = Cursors.ScrollAll;
            }
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!IsDragging) return;
            Point point = e.GetPosition(this);
            Pan(point.X - lastPoint.X, point.Y - lastPoint.Y);
            lastPoint = point;
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.ChangedButton == MouseButton.Left && IsMouseCaptured) ReleaseMouseCapture();
        }
    }
}
