using System;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Input;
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
                Call(window, "ApplyChrome");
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
