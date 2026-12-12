using System;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FastImageViewer.Desktop;

namespace FastImageViewer.CrossTests
{
    internal static class MenuRegressionTests
    {
        public static void TestMoreMenuAndCanvasContextMenu()
        {
            var window = new ViewerWindow(new string[0]);
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                var more = window.GetVisualDescendants().OfType<Button>()
                    .First(button => (ToolTip.GetTip(button) as string) == "更多操作");
                var moreMenu = more.ContextMenu;
                var canvas = (ImageCanvas)window.GetType().GetField("canvas", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
                var canvasMenu = canvas.ContextMenu;
                Check(moreMenu != null && canvasMenu != null && !Object.ReferenceEquals(moreMenu, canvasMenu),
                    "toolbar and canvas own independent context menus");
                foreach (var menu in new[] { moreMenu, canvasMenu })
                {
                    var items = menu.Items.OfType<MenuItem>().ToArray();
                    Check(items.All(item => !item.Header.ToString().Contains("    ")), "shortcuts are separate from command labels");
                    var actual = items.Single(item => item.Header.ToString() == "实际像素");
                    Check(actual.InputGesture.Key == Key.D0 && actual.InputGesture.KeyModifiers == KeyModifiers.None, "actual-size shortcut displays zero");
                    var paste = items.Single(item => item.Header.ToString() == "粘贴图片");
                    Check(paste.InputGesture.Key == Key.V && paste.InputGesture.KeyModifiers ==
                        (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control), "paste shortcut preserves platform modifier");
                    Check(items.Any(i => i.InputGesture?.Key == Key.Enter && i.InputGesture.KeyModifiers == KeyModifiers.Control),
                        "both menus show Ctrl+Enter for file location");
                    var fullscreen = items.Single(i => i.InputGesture?.Key == Key.F11);
                    window.WindowState = WindowState.FullScreen;
                    Check((string)fullscreen.Header == "退出全屏", "menu offers exit while fullscreen");
                    window.WindowState = WindowState.Normal;
                    Check((string)fullscreen.Header == "进入全屏", "menu offers entry in normal mode");
                }

                for (int i = 0; i < 3; i++)
                {
                    TryOpen(moreMenu, () => more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
                    Check(more.ContextMenu == moreMenu, "toolbar keeps its attached menu");
                    TryOpen(canvasMenu, () => canvasMenu.Open(canvas));
                    Check(canvas.ContextMenu == canvasMenu, "canvas keeps its attached menu");
                    TryOpen(moreMenu, () => more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
                }

                var preserveItems = (System.Collections.IList)window.GetType().GetField("preserveItems", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
                Check(preserveItems.Count == 2, "both menus participate in keep-view synchronization");
                var displayModes = (System.Collections.IList)window.GetType().GetField("pixelModeItems", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
                Check(displayModes.Count == 2, "each menu has a pixel-mode item");
                ((MenuItem)displayModes[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                foreach (MenuItem item in displayModes) Check(item.IsChecked, "pixel-mode state syncs to both menus");
                ((MenuItem)preserveItems[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                foreach (MenuItem item in preserveItems) Check(item.IsChecked, "keep-view state syncs to both menus");
            }
            finally { window.Close(); }
        }

        private static void TryOpen(ContextMenu menu, Action open)
        {
            try
            {
                open();
                Dispatcher.UIThread.RunJobs();
            }
            catch (InvalidOperationException ex)
            {
                // Avalonia.Headless has no native popup implementation. Reaching this
                // platform boundary means the owner validation in ContextMenu.Open passed.
                if (ex.Message.IndexOf("Unable to create IPopupImpl", StringComparison.Ordinal) < 0) throw;
            }
            finally { menu.Close(); Dispatcher.UIThread.RunJobs(); }
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
    }
}
