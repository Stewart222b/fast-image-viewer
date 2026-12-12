using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;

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
            // Cmd+W and the system title bar can close directly in a fullscreen
            // Space. Let AppKit leave it before hiding the resident window.
            if (MacNativeAppearance.DeferFullscreenCommand(window, FullscreenCommand.Close)) return;
            if (window.WindowState == WindowState.FullScreen) window.WindowState = WindowState.Normal;
            window.Hide();
        }

        internal static bool ShouldHideWindow(bool enabled, bool quitting, WindowCloseReason reason)
        {
            return enabled && !quitting && (reason == WindowCloseReason.WindowClosing || reason == WindowCloseReason.Undefined);
        }

        private static WindowIcon CreateIcon()
        {
            using (var stream = AssetLoader.Open(new Uri("avares://FastImageViewer/macos/MenuBarIcon.png")))
                return new WindowIcon(stream);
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
