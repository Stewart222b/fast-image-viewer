using System;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using FastImageViewer.Desktop;

namespace FastImageViewer.CrossTests
{
    internal static class FullscreenChromeTests
    {
        public static void RunAll()
        {
            var window = new ViewerWindow(new string[0]);
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();

                Call(window, "ToggleFullscreen");
                Check(window.WindowState == WindowState.FullScreen, "F11 enters fullscreen");
                CheckChrome(window, true, "fullscreen keeps chrome visible");

                // Simulate AppKit's native green-button exit, which changes WindowState without
                // going through ToggleFullscreen.
                window.WindowState = WindowState.Normal;
                CheckChrome(window, true, "native fullscreen exit keeps chrome visible");
                Call(window, "ToggleFullscreen");
                Check(window.WindowState == WindowState.FullScreen, "F11 after native exit re-enters fullscreen");

                Call(window, "ToggleChrome");
                CheckChrome(window, false, "T hides all chrome hosts");
                Call(window, "ToggleChrome");
                CheckChrome(window, true, "T restores all chrome hosts");

                Call(window, "OnPreviewKey", window, new KeyEventArgs { Key = Key.Escape });
                Check(window.WindowState != WindowState.FullScreen, "Escape exits fullscreen based on actual state");
                Call(window, "ToggleChrome");
                Call(window, "OnPreviewKey", window, new KeyEventArgs { Key = Key.Escape });
                CheckChrome(window, true, "Escape restores manually hidden chrome");
                window.WindowState = WindowState.Maximized;
                Call(window, "ToggleFullscreen");
                Call(window, "ToggleFullscreen");
                Check(window.WindowState == WindowState.Maximized, "fullscreen returns to the previous maximized state");
            }
            finally { window.Close(); }
        }

        private static ViewerWindow SmallWindow(out ImageCanvas canvas)
        {
            var window = new ViewerWindow(Array.Empty<string>()) { Width = 700, Height = 440 };
            window.Show();
            canvas = (ImageCanvas)Field(window, "canvas");
            canvas.SetImage(new WriteableBitmap(new PixelSize(2, 2), new Vector(96, 96),
                PixelFormat.Bgra8888, AlphaFormat.Premul), 1499, 1073);
            canvas.Focus();
            Pump(window);
            return window;
        }

        private static void Pump(ViewerWindow window)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }

        private static void Press(ViewerWindow window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            window.KeyPress(key, modifiers, PhysicalKey.None, null);
            window.KeyRelease(key, modifiers, PhysicalKey.None, null);
            Pump(window);
        }

        public static void ModeVisibility()
        {
            var window = SmallWindow(out var canvas);
            try
            {
                Size original = canvas.Bounds.Size;
                Press(window, Key.F11);
                Press(window, Key.T);
                CheckChrome(window, false, "fullscreen can use the entire screen");
                Check(canvas.Bounds.Size == window.ClientSize, "fullscreen should leave no dead strip");
                Press(window, Key.Escape);
                Check(window.WindowState == WindowState.Normal, "Escape returns to normal");
                CheckChrome(window, true, "fullscreen T must not hide the normal toolbar");
                Check(canvas.Bounds.Size == original, "original layout returns after fullscreen");

                Press(window, Key.T);
                CheckChrome(window, false, "T hides normal controls");
                if (OperatingSystem.IsMacOS())
                    Check(canvas.TranslatePoint(default, window)?.Y >= 38, "normal traffic lights do not cover the image");
                window.WindowState = WindowState.FullScreen;
                Pump(window);
                CheckChrome(window, true, "native fullscreen starts with accessible controls");
                window.WindowState = WindowState.Normal;
                Pump(window);
                CheckChrome(window, false, "native exit restores the previous normal preference");
                Press(window, Key.Escape);
                CheckChrome(window, true, "Escape reveals hidden normal controls");

                window.WindowState = WindowState.FullScreen;
                Press(window, Key.T);
                window.WindowState = WindowState.Normal;
                Pump(window);
                CheckChrome(window, true, "native exit restores visible controls");
            }
            finally { window.Close(); }
        }

        public static void ZoomEditing()
        {
            var window = SmallWindow(out var canvas);
            try
            {
                var zoom = (TextBox)Field(window, "zoomInput");
                double scale = canvas.View.Scale;
                zoom.Focus();
                Pump(window);
                canvas.Focus();
                Pump(window);
                Check(canvas.View.IsFit && Math.Abs(canvas.View.Scale - scale) < 1e-10,
                    "focus alone must not commit a rounded percentage");
                zoom.Focus();
                window.Height += 110;
                Pump(window);
                canvas.Focus();
                Check(canvas.View.IsFit && canvas.View.Scale > scale, "a resize must keep auto fit");
                zoom.Focus();
                zoom.Text = "125.5%";
                window.Width += 80;
                Pump(window);
                Check(zoom.Text == "125.5%", "resize keeps the user's draft");
                Press(window, Key.Escape);
                Check(canvas.IsFocused && canvas.View.IsFit, "Escape cancels an edit");
                zoom.Focus();
                zoom.Text = "125.5%";
                Press(window, Key.Enter);
                Check(Math.Abs(canvas.View.Scale * canvas.DpiScale - 1.255) < 1e-8, "Enter uses the unrounded draft");
            }
            finally { window.Close(); }
        }

        public static void KeyboardAndLayout()
        {
            var window = SmallWindow(out var canvas);
            try
            {
                var zoom = (TextBox)Field(window, "zoomInput");
                zoom.Focus();
                zoom.Text = "133%";
                Press(window, Key.F11);
                Check(window.WindowState == WindowState.FullScreen, "F11 works from the zoom editor");
                Check(canvas.IsFocused && Math.Abs(canvas.View.Scale * canvas.DpiScale - 1.33) < 1e-8,
                    "fullscreen commits the draft once and transfers keyboard focus");
                canvas.Pan(48.5, -75.5);
                var pixel = canvas.View.ImagePointAt(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2);
                window.Width = 1440;
                window.Height = 900;
                Pump(window);
                Press(window, Key.I);
                var panel = (Border)Field(window, "panel");
                Check(panel.IsVisible, "info panel opens");
                Press(window, Key.Escape);
                Check(!panel.IsVisible && window.WindowState == WindowState.FullScreen,
                    "Escape dismisses the side panel first");
                Press(window, Key.T);
                Press(window, Key.F11);
                window.Width = 700;
                window.Height = 440;
                Pump(window);
                var after = canvas.View.ImagePointAt(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2);
                Check(Math.Abs(after.X - pixel.X) < 1e-7 && Math.Abs(after.Y - pixel.Y) < 1e-7,
                    "fullscreen, panel and toolbar transitions preserve the center pixel");
                CheckChrome(window, true, "return to small window");
                if (OperatingSystem.IsMacOS())
                {
                    Press(window, Key.F, RawInputModifiers.Control | RawInputModifiers.Meta);
                    Check(window.WindowState == WindowState.FullScreen, "Control+Command+F toggles fullscreen");
                    Press(window, Key.Escape);
                    Check(window.WindowState == WindowState.Normal, "Escape leaves fullscreen");
                }
            }
            finally { window.Close(); }
        }

        private static void CheckChrome(ViewerWindow window, bool visible, string message)
        {
            foreach (string name in new[] { "toolbar", "toolbarHost", "statusBar", "statusHost" })
            {
                var control = Field(window, name) as Control;
                if (control != null && control.IsVisible != visible)
                    throw new Exception(message + ": " + name + " visibility was " + control.IsVisible);
            }
        }

        private static object Field(ViewerWindow window, string name)
        {
            return window.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static void Call(ViewerWindow window, string name, params object[] args)
        {
            window.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(window, args);
        }
    }
}
