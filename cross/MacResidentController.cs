using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using SkiaSharp;

namespace FastImageViewer.Desktop
{
    internal sealed class MacResidentController : IDisposable
    {
        private readonly IClassicDesktopStyleApplicationLifetime desktop;
        private readonly ViewerWindow window;
        private readonly TrayIcon tray;
        private bool enabled;
        private bool quitting;

        public MacResidentController(IClassicDesktopStyleApplicationLifetime desktop, ViewerWindow window, bool installTray = true)
        {
            this.desktop = desktop;
            this.window = window;
            enabled = window.ResidentEnabled;
            TrayIcon created = null;
            if (installTray) try
            {
                created = new TrayIcon { ToolTipText = "Fast Image Viewer", IsVisible = enabled, Icon = CreateIcon() };
                MacOSProperties.SetIsTemplateIcon(created, true);
                var trayMenu = new NativeMenu();
                var show = new NativeMenuItem("显示窗口");
                show.Click += delegate { ShowWindow(); };
                trayMenu.Add(show);
                trayMenu.Add(new NativeMenuItemSeparator());
                var trayQuit = new NativeMenuItem("退出应用");
                trayQuit.Click += delegate { Quit(); };
                trayMenu.Add(trayQuit);
                created.Menu = trayMenu;
                TrayIcon.SetIcons(Application.Current, new TrayIcons { created });
            }
            catch (Exception)
            {
                try { created?.Dispose(); } catch (Exception) { }
                created = null;
            }
            tray = created;
            window.ResidentPreferenceChanged += OnResidentPreferenceChanged;
            window.QuitRequested += OnQuitRequested;
            window.Closing += OnClosing;
        }

        private void OnResidentPreferenceChanged(bool value) { SetEnabled(value); }

        private void OnQuitRequested() { Quit(); }

        public bool Enabled { get { return enabled; } }

        public bool SetEnabled(bool enabled)
        {
            this.enabled = enabled;
            if (tray != null) tray.IsVisible = enabled;
            return true;
        }

        public void ShowWindow()
        {
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            if (!window.IsVisible) window.Show();
            window.Activate();
        }

        public void Quit()
        {
            if (quitting) return;
            quitting = true;
            if (tray != null) tray.IsVisible = false;
            desktop?.Shutdown();
        }

        private void OnClosing(object sender, WindowClosingEventArgs e)
        {
            if (!ShouldHideWindow(enabled, quitting, e.CloseReason)) return;
            e.Cancel = true;
            window.Hide();
        }

        internal static bool ShouldHideWindow(bool enabled, bool quitting, WindowCloseReason reason)
        {
            return enabled && !quitting && (reason == WindowCloseReason.WindowClosing || reason == WindowCloseReason.Undefined);
        }

        private static WindowIcon CreateIcon()
        {
            using (var surface = SKSurface.Create(new SKImageInfo(32, 32, SKColorType.Bgra8888, SKAlphaType.Premul)))
            {
                var canvas = surface.Canvas;
                canvas.Clear(SKColors.Transparent);
                using (var paint = new SKPaint { Color = SKColors.White, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.2f, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round })
                {
                    canvas.DrawRoundRect(new SKRect(5, 4, 27, 28), 3, 3, paint);
                    canvas.DrawLine(7, 10, 25, 10, paint);
                    canvas.DrawCircle(10, 7, 0.8f, paint);
                    canvas.DrawLine(9, 23, 14, 17, paint);
                    canvas.DrawLine(14, 17, 18, 21, paint);
                    canvas.DrawLine(18, 21, 21, 18, paint);
                    canvas.DrawLine(21, 18, 24, 23, paint);
                }
                using (var image = surface.Snapshot())
            using (var data = image.Encode(SKEncodedImageFormat.Png, 100))
            using (var stream = new MemoryStream(data.ToArray()))
                return new WindowIcon(stream);
            }
        }

        public void Dispose()
        {
            window.ResidentPreferenceChanged -= OnResidentPreferenceChanged;
            window.QuitRequested -= OnQuitRequested;
            window.Closing -= OnClosing;
            if (tray != null)
            {
                tray.IsVisible = false;
                tray.Dispose();
            }
        }
    }
}
