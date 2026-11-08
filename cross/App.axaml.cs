using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using System.Collections.Generic;
using System;
using Avalonia.Controls;

namespace FastImageViewer.Desktop
{
    public sealed class App : Application
    {
        public App() { Name = "Fast Image Viewer"; }
        private MacResidentController residentController;

        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                ViewerWindow window = null;
                var activation = new DesktopActivation(desktop.Args);
                bool macOS = OperatingSystem.IsMacOS();
                var residentPreference = macOS ? new DesktopResidentPreference() : null;
                var activatable = this.TryGetFeature<IActivatableLifetime>();
                if (activatable != null)
                {
                    // Subscribe before creating/showing the window: macOS may deliver the
                    // document activation before the normal startup arguments are ready.
                    activatable.Activated += delegate(object sender, ActivatedEventArgs e)
                    {
                        if (e.Kind == ActivationKind.Reopen)
                        {
                            if (window != null)
                            {
                                if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                                if (!window.IsVisible) window.Show();
                                window.Activate();
                            }
                            return;
                        }
                        var fileArgs = e as FileActivatedEventArgs;
                        if (fileArgs == null) return;
                        var paths = new List<string>();
                        foreach (IStorageItem file in fileArgs.Files ?? new IStorageItem[0])
                        {
                            string path = file.TryGetLocalPath();
                            if (!string.IsNullOrWhiteSpace(path)) paths.Add(path);
                        }
                        if (paths.Count == 0) return;
                        if (window == null) activation.QueueFileActivation(paths.ToArray());
                        else window.QueueFileActivation(paths.ToArray());
                    };
                }

                window = new ViewerWindow(activation, residentPreference: residentPreference);
                desktop.MainWindow = window;
                if (macOS)
                {
                    // Leave Avalonia's application menu in place. Its Quit item
                    // closes with ApplicationShutdown, which is not intercepted.
                    // A window menu containing only "退出应用" would replace the
                    // whole menu bar, including Hide and the standard Quit item.
                    residentController = new MacResidentController(desktop, window);
                    desktop.Exit += delegate { residentController?.Dispose(); };
                }
            }
            base.OnFrameworkInitializationCompleted();
        }
    }
}
