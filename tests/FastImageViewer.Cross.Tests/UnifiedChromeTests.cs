using System;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FastImageViewer.Desktop;

namespace FastImageViewer.CrossTests
{
    internal static class UnifiedChromeTests
    {
        public static void RunAll()
        {
            var window = new ViewerWindow(new string[0]);
            try
            {
                window.Width = 700;
                window.Show();
                Dispatcher.UIThread.RunJobs();

                var toolbar = (Control)Field(window, "toolbar");
                var open = window.GetVisualDescendants().OfType<Button>()
                    .First(button => (ToolTip.GetTip(button) as string ?? "").StartsWith("打开图片", StringComparison.Ordinal));
                var left = (StackPanel)toolbar.GetVisualChildren().OfType<StackPanel>().First();
                var right = toolbar.GetVisualDescendants().OfType<StackPanel>().Last();
                var openBounds = BoundsInWindow(open, window);
                var leftBounds = BoundsInWindow(left, window);
                var rightBounds = BoundsInWindow(right, window);

                if (OperatingSystem.IsMacOS())
                {
                    Check(window.ExtendClientAreaToDecorationsHint, "macOS extends client content into native titlebar");
                    Check(Math.Abs(window.ExtendClientAreaTitleBarHeightHint - 40) < 0.01, "macOS titlebar hint stays 40pt");
                    Check(openBounds.Left >= 88, "first toolbar action clears the native traffic-light area");
                    Check(Math.Abs(toolbar.Bounds.Height - 40) < 0.01, "single toolbar remains 40pt high");
                    Check(rightBounds.Right <= window.Bounds.Width + 0.01, "trailing actions fit within the minimum window width");
                    Check(leftBounds.Right <= rightBounds.Left, "toolbar action groups do not overlap at 700pt minimum width");
                    Check(WindowDecorationProperties.GetElementRole(toolbar) == WindowDecorationsElementRole.TitleBar,
                        "toolbar background is draggable titlebar space");
                    Check(WindowDecorationProperties.GetElementRole(open) == WindowDecorationsElementRole.User,
                        "toolbar buttons retain normal click behavior");
                    var zoom = (TextBox)Field(window, "zoomInput");
                    Check(WindowDecorationProperties.GetElementRole(zoom) == WindowDecorationsElementRole.User,
                        "zoom entry retains normal text interaction");
                }
                else
                {
                    Check(!window.ExtendClientAreaToDecorationsHint, "non-macOS window decorations remain unchanged");
                    Check(left.Margin.Left == 6, "non-macOS toolbar keeps its original left inset");
                }
            }
            finally { window.Close(); }
        }

        private static object Field(ViewerWindow window, string name)
        {
            return window.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
        }

        private static Rect BoundsInWindow(Control control, ViewerWindow window)
        {
            Point? origin = control.TranslatePoint(new Point(0, 0), window);
            if (!origin.HasValue) throw new Exception("toolbar control is not attached to the window");
            return new Rect(origin.Value, control.Bounds.Size);
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
    }
}
