using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform;
using FastImageViewer.Desktop;
using SkiaSharp;

namespace FastImageViewer.CrossTests
{
    internal static class ResidentLifecycleTests
    {
        internal static void RunAll(string artifacts)
        {
            string root = Path.Combine(Path.GetFullPath(artifacts), "resident-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                TestIconAssets();
                TestPreference(root);
                TestEnabledCloseAndWarmRestore(root);
                TestDisabledClose(root);
                TestCloseReasons();
                TestUnsavedSettingStillHides(root);
                TestDisableThenClose(root);
                TestQuitWhileEnabled(root);
                TestFinderOpenWhileHidden(root);
            }
            finally
            {
                try { Directory.Delete(root, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static void TestIconAssets()
        {
            using var windowStream = AssetLoader.Open(new Uri("avares://FastImageViewer/WindowIcon.png"));
            using var window = SKBitmap.Decode(windowStream);
            Check(window != null && window.Width == 256 && window.Height == 256, "window loads the small icon");
            Check(window.GetPixel(0, 0).Alpha == 0 && window.GetPixel(128, 128).Alpha == 255,
                "window icon has rounded corners and a solid center");

            using var trayStream = AssetLoader.Open(new Uri("avares://FastImageViewer/macos/MenuBarIcon.png"));
            using var tray = SKBitmap.Decode(trayStream);
            Check(tray != null && tray.Width == 32 && tray.Height == 32, "menu bar has a 2x template");
            Check(tray.GetPixel(0, 0).Alpha == 0 && tray.Pixels.Any(p => p.Alpha == 255),
                "menu bar template has both transparent and opaque pixels");
        }

        private static void TestPreference(string root)
        {
            string path = Path.Combine(root, "preference", "keep-running-on-close.txt");
            var preference = new DesktopResidentPreference(path);
            Check(!preference.Load(), "missing preference defaults to false");
            Check(preference.Save(true) && new DesktopResidentPreference(path).Load(), "enabled preference persists");
            Check(preference.Save(false) && !new DesktopResidentPreference(path).Load(), "disabled preference persists");
            string blocker = Path.Combine(root, "file-blocker");
            File.WriteAllText(blocker, "not a directory");
            var failing = new DesktopResidentPreference(Path.Combine(blocker, "keep-running-on-close.txt"));
            Check(!failing.Save(true), "preference save failure is reported");
            Check(!failing.Load(), "preference save failure defaults safely off");
        }

        private static void TestEnabledCloseAndWarmRestore(string root)
        {
            var preference = new DesktopResidentPreference(Path.Combine(root, "warm", "keep-running-on-close.txt"));
            Check(preference.Save(true), "prepare enabled preference");
            var activation = new DesktopActivation(new[] { "/startup/does-not-exist.png" });
            var window = new ViewerWindow(activation, residentPreference: preference);
            object cache = Field(window, "imageCache");
            window.Show();
            int request = (int)Field(window, "requestId");
            using (var controller = new MacResidentController(null, window, false))
            {
                window.Close();
                Check(!window.IsVisible, "enabled close hides the window");
                Check(!(bool)Field(window, "closed"), "hidden window is not closed");
                Check(ReferenceEquals(cache, Field(window, "imageCache")), "hidden window keeps image cache warm");
                window.Show();
                Check(window.IsVisible, "same window can be shown again");
                Check(ReferenceEquals(cache, Field(window, "imageCache")), "restore reuses the existing cache");
                Check((int)Field(window, "requestId") == request, "restore does not replay startup paths");
                window.WindowState = WindowState.FullScreen;
                window.Close();
                Check(!window.IsVisible, "closing fullscreen hides the resident window");
                controller.ShowWindow();
                Check(window.IsVisible && window.WindowState == WindowState.Normal,
                    "resident close reopens in normal mode just like the red button");
                Check(ReferenceEquals(cache, Field(window, "imageCache")), "fullscreen close keeps image cache warm");
            }
            window.Close();
        }

        private static void TestDisabledClose(string root)
        {
            var preference = new DesktopResidentPreference(Path.Combine(root, "disabled", "keep-running-on-close.txt"));
            var window = new ViewerWindow(new DesktopActivation(null), residentPreference: preference);
            using (var controller = new MacResidentController(null, window, false))
            {
                window.Show();
                window.Close();
                Check((bool)Field(window, "closed"), "disabled close follows normal close lifecycle");
            }
        }

        private static void TestUnsavedSettingStillHides(string root)
        {
            string blocker = Path.Combine(root, "session-blocker");
            File.WriteAllText(blocker, "not a directory");
            var preference = new DesktopResidentPreference(Path.Combine(blocker, "keep-running-on-close.txt"));
            var window = new ViewerWindow(new DesktopActivation(null), residentPreference: preference);
            window.Show();
            using (var controller = new MacResidentController(null, window, false))
            {
                Check(!controller.Enabled, "controller starts from the unsaved default");
                ClickResidentItem(window);
                Check(window.ResidentEnabled, "failed save still applies for this session");
                Check(controller.Enabled, "controller follows the unsaved session setting");
                Check(ResidentItems(window).Cast<MenuItem>().All(item => item.IsChecked), "both menus show the unsaved setting");
                var message = (TextBlock)Field(window, "messageText");
                Check(message.Text.Contains("未能保存"), "save failure is explained");
                window.Close();
                Check(!window.IsVisible, "unsaved enabled setting hides the window");
                Check(!(bool)Field(window, "closed"), "unsaved enabled setting does not close the window");
            }
            window.Close();
        }

        private static void TestDisableThenClose(string root)
        {
            var preference = new DesktopResidentPreference(Path.Combine(root, "toggle-off", "keep-running-on-close.txt"));
            Check(preference.Save(true), "prepare setting that will be turned off");
            var window = new ViewerWindow(new DesktopActivation(null), residentPreference: preference);
            window.Show();
            using (var controller = new MacResidentController(null, window, false))
            {
                Check(controller.Enabled, "saved setting starts enabled");
                ClickResidentItem(window);
                Check(!window.ResidentEnabled && !controller.Enabled, "turning the setting off updates the controller");
                Check(ResidentItems(window).Cast<MenuItem>().All(item => !item.IsChecked), "both menus clear the setting");
                window.Close();
                Check((bool)Field(window, "closed"), "turning the setting off lets the close button exit");
            }
        }

        private static void TestQuitWhileEnabled(string root)
        {
            var preference = new DesktopResidentPreference(Path.Combine(root, "quit", "keep-running-on-close.txt"));
            Check(preference.Save(true), "prepare setting for explicit quit");
            var window = new ViewerWindow(new DesktopActivation(null), residentPreference: preference);
            window.Show();
            using (var controller = new MacResidentController(null, window, false))
            {
                FindMenuItem(window, "退出应用").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                window.Close();
                Check((bool)Field(window, "closed"), "quit closes the window while keep-running is on");
            }
        }

        private static void TestFinderOpenWhileHidden(string root)
        {
            var preference = new DesktopResidentPreference(Path.Combine(root, "finder", "keep-running-on-close.txt"));
            Check(preference.Save(true), "prepare setting for a hidden reopen");
            var window = new ViewerWindow(new DesktopActivation(new[] { "/startup/does-not-exist.png" }), residentPreference: preference);
            window.Show();
            using (var controller = new MacResidentController(null, window, false))
            {
                int request = (int)Field(window, "requestId");
                window.Close();
                Check(!(bool)Field(window, "closed"), "window is hidden before the Finder open");
                window.QueueFileActivation(new[] { "/finder/another.png" });
                Check(window.IsVisible, "Finder open shows the same window");
                Check((int)Field(window, "requestId") == request + 1, "Finder open does not replay the startup file");
            }
            window.Close();
        }

        private static IList ResidentItems(ViewerWindow window)
        {
            return (IList)Field(window, "residentItems");
        }

        private static void ClickResidentItem(ViewerWindow window)
        {
            ((MenuItem)ResidentItems(window)[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }

        private static MenuItem FindMenuItem(ViewerWindow window, string header)
        {
            var canvas = (ImageCanvas)Field(window, "canvas");
            return canvas.ContextMenu.Items.OfType<MenuItem>().Single(item => (string)item.Header == header);
        }

        private static void TestCloseReasons()
        {
            Check(MacResidentController.ShouldHideWindow(true, false, WindowCloseReason.WindowClosing), "normal close is retained");
            Check(MacResidentController.ShouldHideWindow(true, false, WindowCloseReason.Undefined), "undefined close is retained");
            Check(!MacResidentController.ShouldHideWindow(false, false, WindowCloseReason.WindowClosing), "disabled close is allowed");
            Check(!MacResidentController.ShouldHideWindow(true, true, WindowCloseReason.WindowClosing), "explicit quit is allowed");
            Check(!MacResidentController.ShouldHideWindow(true, false, WindowCloseReason.ApplicationShutdown), "application shutdown is allowed");
            Check(!MacResidentController.ShouldHideWindow(true, false, WindowCloseReason.OSShutdown), "OS shutdown is allowed");
        }

        private static object Field(object target, string name)
        {
            return target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
    }
}
