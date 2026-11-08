using System;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FastImageViewer.Desktop;

namespace FastImageViewer.CrossTests;

internal static class TrackpadTests
{
    public static void RunAll()
    {
        TestPanAndWheelSeparation();
        TestRoutedMagnifyEvent();
        TestMagnifyIncrementAndAnchor();
        TestBoundsAndInvalidInput();
        TestScrollRoutingAndPopup();
        TestHeadlessAttachNoOp();
    }

    private static void TestPanAndWheelSeparation()
    {
        using var fixture = new Fixture();
        fixture.Canvas.ActualSize();
        double scale = fixture.Canvas.View.Scale;
        double x = fixture.Canvas.View.OffsetX;
        double y = fixture.Canvas.View.OffsetY;
        fixture.Canvas.ProcessTrackpadPan(2.25, -3.5);
        Near(fixture.Canvas.View.OffsetX, x + 2.25, "trackpad pan keeps fractional horizontal delta");
        Near(fixture.Canvas.View.OffsetY, y - 3.5, "trackpad pan keeps fractional vertical delta");
        Near(fixture.Canvas.View.Scale, scale, "trackpad pan leaves image scale unchanged");
        Check(!fixture.Canvas.IsZoomAnimating, "trackpad pan has no wheel animation");
        fixture.Canvas.ProcessWheel(120, new Point(40, 40), false);
        Check(fixture.Canvas.IsZoomAnimating, "ordinary wheel still animates zoom");
        fixture.Canvas.ProcessTrackpadPan(-0.5, 0.75);
        Check(!fixture.Canvas.IsZoomAnimating, "trackpad pan cancels unfinished wheel zoom");
        int navigations = 0;
        fixture.Canvas.Navigate += delegate { navigations++; };
        fixture.Canvas.ProcessWheel(120, new Point(40, 40), true);
        fixture.Canvas.ProcessTrackpadPan(1, 1);
        Check(navigations == 1, "trackpad pan does not trigger wheel navigation");
    }

    private static void TestMagnifyIncrementAndAnchor()
    {
        using var fixture = new Fixture();
        fixture.Canvas.ActualSize();
        Point anchor = new Point(117.25, 91.75);
        var pixel = fixture.Canvas.View.ImagePointAt(anchor.X, anchor.Y);
        fixture.Canvas.ProcessTrackpadMagnify(0.1, anchor);
        Near(fixture.Canvas.View.Scale, 1.1, "pinch increment maps to 1 + magnification delta");
        var after = fixture.Canvas.View.ImagePointAt(anchor.X, anchor.Y);
        Near(after.X, pixel.X, "pinch holds horizontal image point under cursor");
        Near(after.Y, pixel.Y, "pinch holds vertical image point under cursor");
        fixture.Canvas.ProcessTrackpadMagnify(-0.1, anchor);
        Near(fixture.Canvas.View.Scale, 0.99, "negative pinch delta zooms out multiplicatively");
        Check(!fixture.Canvas.IsZoomAnimating, "pinch zoom is applied directly without wheel easing");
    }

    private static void TestRoutedMagnifyEvent()
    {
        if (!OperatingSystem.IsMacOS()) return;
        using var fixture = new Fixture();
        fixture.Canvas.ActualSize();
        var anchor = new Point(111, 93);
        var pointer = new Avalonia.Input.Pointer(1, PointerType.Touch, true);
        var args = new PointerDeltaEventArgs(InputElement.PointerTouchPadGestureMagnifyEvent, fixture.Canvas, pointer,
            fixture.Window, anchor, 1, new PointerPointProperties(), KeyModifiers.None, new Vector(0.12, 0.12));
        fixture.Canvas.RaiseEvent(args);
        Near(fixture.Canvas.View.Scale, 1.12, "routed trackpad magnify event applies AppKit incremental delta");
        Check(args.Handled, "routed trackpad magnify event is marked handled");
    }

    private static void TestBoundsAndInvalidInput()
    {
        using var fixture = new Fixture();
        fixture.Canvas.ActualSize();
        fixture.Canvas.ProcessTrackpadMagnify(100, new Point(20, 30));
        Near(fixture.Canvas.View.Scale, 32, "pinch respects maximum zoom");
        double scale = fixture.Canvas.View.Scale;
        double x = fixture.Canvas.View.OffsetX;
        double y = fixture.Canvas.View.OffsetY;
        fixture.Canvas.ProcessTrackpadMagnify(double.NaN, new Point(20, 30));
        fixture.Canvas.ProcessTrackpadMagnify(-1, new Point(20, 30));
        fixture.Canvas.ProcessTrackpadPan(double.PositiveInfinity, 1);
        Near(fixture.Canvas.View.Scale, scale, "invalid gesture leaves zoom unchanged");
        Near(fixture.Canvas.View.OffsetX, x, "invalid pan leaves horizontal offset unchanged");
        Near(fixture.Canvas.View.OffsetY, y, "invalid pan leaves vertical offset unchanged");
    }

    private static void TestScrollRoutingAndPopup()
    {
        using var fixture = new Fixture();
        fixture.Canvas.ActualSize();
        MethodInfo tryPan = typeof(ImageCanvas).Assembly.GetType("FastImageViewer.Desktop.TrackpadScrollRouter")
            .GetMethod("TryPan", BindingFlags.Static | BindingFlags.NonPublic);
        Point topLeft = fixture.Canvas.TranslatePoint(new Point(20, 20), fixture.Window).Value;
        RenderForHitTest(fixture.Window);
        bool consumed = (bool)tryPan.Invoke(null, new object[] { fixture.Window, fixture.Canvas, topLeft.X, topLeft.Y, 1.5, -2.5 });
        Check(consumed, "precise trackpad scroll over the image canvas is consumed (point=" + topLeft + ", canvas=" + fixture.Canvas.Bounds + ", window=" + fixture.Window.Bounds + ", hit=" + fixture.Window.InputHitTest(topLeft)?.GetType().Name + ", visual=" + fixture.Window.GetVisualAt(topLeft)?.GetType().Name + ")");
        double x = fixture.Canvas.View.OffsetX;
        double y = fixture.Canvas.View.OffsetY;
        Check(!(bool)tryPan.Invoke(null, new object[] { fixture.Window, fixture.Canvas, topLeft.X, topLeft.Y, double.NaN, 1 }),
            "non-finite native scroll is passed through");
        Near(fixture.Canvas.View.OffsetX, x, "invalid native scroll cannot change horizontal offset");
        Near(fixture.Canvas.View.OffsetY, y, "invalid native scroll cannot change vertical offset");
        fixture.Canvas.ContextMenu = new ContextMenu();
        fixture.Canvas.ContextMenu.Open(fixture.Canvas);
        Check(!(bool)tryPan.Invoke(null, new object[] { fixture.Window, fixture.Canvas, topLeft.X, topLeft.Y, 1, 1 }),
            "open canvas context menu does not leak scroll into the image");
        fixture.Canvas.ContextMenu.Close();
        Control toolbar = new Border { Width = fixture.Window.Bounds.Width, Height = 40 };
        // A top-level toolbar target must not be mistaken for the image canvas.
        var layout = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(new GridLength(1, GridUnitType.Star)) } };
        layout.Children.Add(toolbar);
        var canvas = fixture.Canvas;
        fixture.Window.Content = null;
        Dispatcher.UIThread.RunJobs();
        Grid.SetRow(canvas, 1);
        layout.Children.Add(canvas);
        fixture.Window.Content = layout;
        Dispatcher.UIThread.RunJobs();
        RenderForHitTest(fixture.Window);
        Check(!(bool)tryPan.Invoke(null, new object[] { fixture.Window, fixture.Canvas, 20d, 20d, 1, 1 }),
            "toolbar area does not consume trackpad scroll");
    }

    private static void TestHeadlessAttachNoOp()
    {
        using var fixture = new Fixture();
        Type bridge = typeof(ImageCanvas).Assembly.GetType("FastImageViewer.Desktop.MacTrackpadScroll");
        object result = bridge.GetMethod("Attach", BindingFlags.Static | BindingFlags.Public)
            .Invoke(null, new object[] { fixture.Window, fixture.Canvas });
        Check(result == null,
            "headless or non-macOS windows attach no native monitor");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Near(double actual, double expected, string message)
    {
        Check(Math.Abs(actual - expected) < 1e-6, message + ": " + actual + " != " + expected);
    }

    private sealed class Fixture : IDisposable
    {
        public readonly Window Window;
        public readonly ImageCanvas Canvas;

        public Fixture()
        {
            if (Application.Current == null)
                AppBuilder.Configure<Application>().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true }).SetupWithoutStarting();
            Canvas = new ImageCanvas();
            Window = new Window { Width = 300, Height = 240, Content = Canvas };
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            RenderForHitTest(Window);
            Canvas.SetImage(new WriteableBitmap(new PixelSize(2, 2), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul), 1200, 800);
        }

        public void Dispose()
        {
            Canvas.ClearImage();
            Window.Close();
        }
    }

    private static void RenderForHitTest(Window window)
    {
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        using (window.CaptureRenderedFrame()) { }
        Dispatcher.UIThread.RunJobs();
    }
}
