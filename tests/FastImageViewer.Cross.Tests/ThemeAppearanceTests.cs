using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FastImageViewer.Desktop;
using SkiaSharp;

namespace FastImageViewer.CrossTests
{
    internal static class ThemeAppearanceTests
    {
        public static void RunAll(string artifacts)
        {
            if (Application.Current == null)
                AppBuilder.Configure<App>().UseSkia()
                    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                    .SetupWithoutStarting();

            string root = Path.Combine(Path.GetFullPath(artifacts), "theme-appearance-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                TestMenuColorsAndContrast(root);
                TestThemeSwitchPreservesImageState(root);
                TestPreferenceRestoresInNewWindow(root);
                TestSaveFailureStillAppliesTheme(root);
            }
            finally
            {
                try { Directory.Delete(root, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static void TestMenuColorsAndContrast(string root)
        {
            var window = Create(root, "appearance");
            try
            {
                var menu = ThemeMenu(window);
                foreach (DesktopThemeMode mode in new[] { DesktopThemeMode.Dark, DesktopThemeMode.Light, DesktopThemeMode.System })
                {
                    ClickTheme(window, mode);
                    Dispatcher.UIThread.RunJobs();
                    foreach (var pair in menu)
                        foreach (var item in pair.Value)
                            Check(item.IsChecked == (pair.Key == mode), "both theme menus stay synchronized for " + mode);
                }

                ClickTheme(window, DesktopThemeMode.Dark);
                Dispatcher.UIThread.RunJobs();
                var canvas = Field<ImageCanvas>(window, "canvas");
                var filename = Field<TextBlock>(window, "filename");
                var metadata = Field<TextBlock>(window, "metadata");
                var toolbar = Field<Panel>(window, "toolbar");
                var chrome = ((ISolidColorBrush)toolbar.Background).Color;
                Check(Contrast(Foreground(filename), chrome) >= 4.5, "dark toolbar filename text has 4.5:1 contrast");
                Check(Contrast(Foreground(metadata), chrome) >= 4.5, "dark status text has 4.5:1 contrast");
                var icon = FindToolIcon(window);
                Check(icon != null && Contrast(((ISolidColorBrush)icon.Foreground).Color, chrome) >= 3,
                    "dark toolbar icons have 3:1 contrast");

                Call(window, "TogglePanel", "help");
                Dispatcher.UIThread.RunJobs();
                var panel = Field<StackPanel>(window, "panelBody");
                Check(panel.Children.Count > 0, "help panel is present for themed text checks");
                var panelHeading = (Grid)panel.Children[0];
                Check(Contrast(Foreground((TextBlock)panelHeading.Children[0]), chrome) >= 4.5,
                    "dark panel heading text has 4.5:1 contrast");
                Check(canvas.CanvasBrush is ISolidColorBrush, "canvas background uses a theme brush");
            }
            finally { window.Close(); }
        }

        private static void TestThemeSwitchPreservesImageState(string root)
        {
            var window = Create(root, "image-state");
            SKBitmap source = new SKBitmap(17, 11);
            source.Erase(SKColors.CornflowerBlue);
            try
            {
                Call(window, "SetClipboardImage", source);
                var canvas = Field<ImageCanvas>(window, "canvas");
                Call(window, "Rotate", 1);
                canvas.ActualSize();
                canvas.Zoom(1.7);
                canvas.Pan(23, -14);

                object bitmap = Field<object>(canvas, "pixels");
                object clipboardImage = Field<object>(window, "clipboardImage");
                var view = canvas.View;
                double scale = view.Scale, offsetX = view.OffsetX, offsetY = view.OffsetY;
                int requestId = Field<int>(window, "requestId");

                foreach (DesktopThemeMode mode in new[] { DesktopThemeMode.Dark, DesktopThemeMode.Light, DesktopThemeMode.System, DesktopThemeMode.Dark })
                {
                    ClickTheme(window, mode);
                    Dispatcher.UIThread.RunJobs();
                    Check(ReferenceEquals(bitmap, Field<object>(canvas, "pixels")), "canvas bitmap survives theme change " + mode);
                    Check(ReferenceEquals(clipboardImage, Field<object>(window, "clipboardImage")), "clipboard source survives theme change " + mode);
                    Near(view.Scale, scale, "scale survives theme change " + mode);
                    Near(view.OffsetX, offsetX, "horizontal offset survives theme change " + mode);
                    Near(view.OffsetY, offsetY, "vertical offset survives theme change " + mode);
                    Check(Field<int>(window, "requestId") == requestId, "image request id survives theme change " + mode);
                }
            }
            finally
            {
                window.Close();
                if (!ReferenceEquals(source, FieldOrNull<SKBitmap>(window, "clipboardImage"))) source.Dispose();
            }
        }

        private static void TestPreferenceRestoresInNewWindow(string root)
        {
            string path = Path.Combine(root, "restore", "desktop-theme.txt");
            var preference = new DesktopThemePreference(path);
            var first = new ViewerWindow(new string[0], null, preference);
            try { ClickTheme(first, DesktopThemeMode.Dark); }
            finally { first.Close(); }

            var second = new ViewerWindow(new string[0], null, new DesktopThemePreference(path));
            try
            {
                Check(Field<DesktopThemeMode>(second, "themeMode") == DesktopThemeMode.Dark, "new window restores saved dark mode");
                Check(second.RequestedThemeVariant == ThemeVariant.Dark, "new window requests dark theme variant");
            }
            finally { second.Close(); }
        }

        private static void TestSaveFailureStillAppliesTheme(string root)
        {
            string blocker = Path.Combine(root, "preference-parent-is-a-file");
            File.WriteAllText(blocker, "block");
            var window = new ViewerWindow(new string[0], null,
                new DesktopThemePreference(Path.Combine(blocker, "desktop-theme.txt")));
            try
            {
                ClickTheme(window, DesktopThemeMode.Dark);
                Dispatcher.UIThread.RunJobs();
                Check(Field<DesktopThemeMode>(window, "themeMode") == DesktopThemeMode.Dark, "theme applies when preference save fails");
                Check(window.RequestedThemeVariant == ThemeVariant.Dark, "dark variant applies when preference save fails");
                Check(Field<Border>(window, "message").IsVisible, "save failure displays a message");
                Check(Field<TextBlock>(window, "messageText").Text.Contains("未能保存偏好"), "save failure message explains preference was not saved");
            }
            finally { window.Close(); }
        }

        private static ViewerWindow Create(string root, string name)
        {
            var window = new ViewerWindow(new string[0], null,
                new DesktopThemePreference(Path.Combine(root, name, "desktop-theme.txt")));
            window.Show();
            Dispatcher.UIThread.RunJobs();
            return window;
        }

        private static Dictionary<DesktopThemeMode, List<MenuItem>> ThemeMenu(ViewerWindow window)
        {
            return Field<Dictionary<DesktopThemeMode, List<MenuItem>>>(window, "themeItems");
        }

        private static void ClickTheme(ViewerWindow window, DesktopThemeMode mode)
        {
            var items = ThemeMenu(window)[mode];
            Check(items.Count == 2, "theme choice exists in both menus");
            items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }

        private static ToolIcon FindToolIcon(Control root)
        {
            if (root is ToolIcon icon) return icon;
            foreach (var child in root.GetVisualChildren())
                if (child is Control control)
                {
                    var result = FindToolIcon(control);
                    if (result != null) return result;
                }
            return null;
        }

        private static Color Foreground(TextBlock text)
        {
            return ((ISolidColorBrush)text.Foreground).Color;
        }

        private static double Contrast(Color foreground, Color background)
        {
            double first = Luminance(foreground), second = Luminance(background);
            return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
        }

        private static double Luminance(Color color)
        {
            return 0.2126 * Linear(color.R / 255.0) + 0.7152 * Linear(color.G / 255.0) + 0.0722 * Linear(color.B / 255.0);
        }

        private static double Linear(double value)
        {
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        private static T Field<T>(object target, string name)
        {
            return (T)target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(target);
        }

        private static T FieldOrNull<T>(object target, string name) where T : class
        {
            return target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(target) as T;
        }

        private static object Call(object target, string name, params object[] arguments)
        {
            return target.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(target, arguments);
        }

        private static void Near(double actual, double expected, string message)
        {
            Check(Math.Abs(actual - expected) < 1e-9, message + ": " + actual + " != " + expected);
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
    }
}
