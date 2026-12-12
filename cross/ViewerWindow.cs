using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using FastImageViewer.Imaging;

namespace FastImageViewer.Desktop
{
    public sealed class ViewerWindow : Window
    {
        private readonly ImageCanvas canvas = new ImageCanvas();
        private readonly TextBlock filename = Text("", 12, "#404040");
        private readonly TextBlock metadata = Text("", 12, "#666666");
        private readonly TextBlock counter = Text("", 12, "#404040");
        private readonly TextBox zoomInput = new TextBox();
        private readonly Button displayMode = new Button();
        private readonly List<MenuItem> smoothModeItems = new List<MenuItem>();
        private readonly List<MenuItem> pixelModeItems = new List<MenuItem>();
        private readonly TextBlock messageText = Text("", 13, "#303030");
        private readonly StackPanel panelBody = new StackPanel();
        private readonly ImageLoadCache<Picture> imageCache;
        private ImageLoadCache<Picture>.Lease imageLease;
        private CancellationTokenSource loadCancellation;
        private int clipboardOperationId;
        private readonly SemaphoreSlim clipboardWriteGate = new SemaphoreSlim(1, 1);
        private readonly DesktopActivation activation;
        private static string OpenShortcut { get { return RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "⌘O" : "Ctrl+O"; } }
        private static string CopyShortcut { get { return RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "⌘C" : "Ctrl+C"; } }
        private static string PasteShortcut { get { return RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "⌘V" : "Ctrl+V"; } }
        private readonly DesktopThemePreference themePreference;
        private readonly DesktopResidentPreference residentPreference;
        private readonly List<MenuItem> residentItems = new List<MenuItem>();
        private bool residentEnabled;
        private bool openedInitialized;
        private DesktopThemeMode themeMode;
        private readonly Dictionary<DesktopThemeMode, List<MenuItem>> themeItems = new Dictionary<DesktopThemeMode, List<MenuItem>>();
        private bool nativeGlass;
        private MacTrackpadScroll macTrackpadScroll;
        private Border welcome;
        private Border message;
        private Border panel;
        private Control toolbar;
        private Border nativeTitleStrip;
        private Button fullscreenButton;
        private readonly List<MenuItem> fullscreenItems = new List<MenuItem>();
        private readonly List<MenuItem> toolbarItems = new List<MenuItem>();
        private Grid toolbarHost;
        private Border toolbarTint;
        private ImageToolbarBackdrop toolbarBackdrop;
        private Control statusBar;
        private Grid statusHost;
        private Border statusTint;
        private ImageToolbarBackdrop statusBackdrop;
        private Button previous;
        private Button next;
        private Button fit;
        private Button actual;
        private ContextMenu commandMenu;
        private List<string> files = new List<string>();
        private ImageFileList directorySnapshot;
        private Picture loaded;
        private SKBitmap clipboardImage;
        private int clipboardWidth, clipboardHeight;
        private bool clipboardIsPreview;
        private readonly IViewerClipboard clipboard;
        private bool preserveZoom;
        private bool fitOnNextImage;
        private readonly List<MenuItem> preserveItems = new List<MenuItem>();
        private readonly List<MenuItem> copyImageItems = new List<MenuItem>();
        private readonly List<MenuItem> revealItems = new List<MenuItem>();
        private int index = -1;
        private int navigationDirection = 1;
        private List<int> pendingMoves;
        private int requestId;
        private int userTurns;
        private bool? displayedPixelMode;
        private bool syncingZoomText;
        private bool zoomTextDirty;
        private bool closed;
        private bool chromeHidden;
        private bool normalChromeHidden;
        private WindowState fullscreenReturnState = WindowState.Normal;
        private string panelKind;
        internal bool ResidentEnabled { get { return residentEnabled; } }
        internal event Action<bool> ResidentPreferenceChanged;
        internal event Action QuitRequested;

        public ViewerWindow(string[] args, IViewerClipboard clipboard = null, DesktopThemePreference themePreference = null)
            : this(new DesktopActivation(args), clipboard, themePreference)
        {
        }

        internal ViewerWindow(DesktopActivation activation, IViewerClipboard clipboard = null, DesktopThemePreference themePreference = null, DesktopResidentPreference residentPreference = null)
        {
            this.activation = activation ?? new DesktopActivation(null);
            this.themePreference = themePreference ?? new DesktopThemePreference();
            this.residentPreference = residentPreference;
            residentEnabled = residentPreference != null && residentPreference.Load();
            themeMode = this.themePreference.Load();
            RequestedThemeVariant = ThemeVariantFor(themeMode);
            this.clipboard = clipboard ?? new SystemViewerClipboard(this);
            imageCache = new ImageLoadCache<Picture>(PictureLoader.Load,
                image => (long)image.Pixels.RowBytes * image.Pixels.Height, image => image.Dispose());
            Title = "Fast Image Viewer";
            // Let Finder and Dock select the right scale and mask from the bundle.
            // Unbundled windows use a smaller, pre-rounded PNG.
            if (!OperatingSystem.IsMacOS() || AppContext.BaseDirectory.IndexOf(".app/Contents/", StringComparison.Ordinal) < 0)
            {
                using (var stream = AssetLoader.Open(new Uri("avares://FastImageViewer/WindowIcon.png")))
                    Icon = new WindowIcon(stream);
            }
            Width = 1100;
            Height = 760;
            MinWidth = 700;
            MinHeight = 440;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            // macOS only makes the native window non-opaque when transparency is
            // requested before the platform window is created, so this must stay
            // in the constructor rather than in Opened.
            if (OperatingSystem.IsMacOS())
            {
                TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
                ExtendClientAreaToDecorationsHint = true;
                ExtendClientAreaTitleBarHeightHint = 40;
            }
            BindResource(this, BackgroundProperty, "Canvas");
            FontFamily = new FontFamily("PingFang SC, Segoe UI, Microsoft YaHei UI, Noto Sans CJK SC, WenQuanYi Micro Hei, DejaVu Sans");
            FontSize = 12;
            UseLayoutRounding = true;

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            root.RowDefinitions.Add(new RowDefinition(new GridLength(1, GridUnitType.Star)));
            root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Content = root;

            toolbar = BuildToolbar();
            toolbarHost = new Grid { Height = 40, ClipToBounds = true };
            // Blur kernels fade at their edges; an opaque underlay keeps those
            // edge pixels sourced from this window rather than the desktop.
            BindResource(toolbarHost, Panel.BackgroundProperty, "Canvas");
            toolbarBackdrop = new ImageToolbarBackdrop(canvas);
            toolbarBackdrop.Bind(ImageToolbarBackdrop.BaseBrushProperty, toolbarBackdrop.GetResourceObservable("Viewer.Canvas"));
            toolbarTint = new Border { IsHitTestVisible = false };
            BindResource(toolbarTint, Border.BackgroundProperty, "ToolbarTint");
            toolbarHost.Children.Add(toolbarBackdrop);
            toolbarHost.Children.Add(toolbarTint);
            toolbarHost.Children.Add(toolbar);
            root.Children.Add(toolbarHost);
            if (OperatingSystem.IsMacOS())
            {
                // The traffic lights stay in the window even with T pressed.
                // Keep a draggable area above the image in normal mode only.
                nativeTitleStrip = new Border { Height = 40, IsVisible = false };
                BindResource(nativeTitleStrip, Border.BackgroundProperty, "Canvas");
                WindowDecorationProperties.SetElementRole(nativeTitleStrip, WindowDecorationsElementRole.TitleBar);
                root.Children.Add(nativeTitleStrip);
            }

            var stage = new Grid();
            stage.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
            stage.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            Grid.SetRow(stage, 1);
            root.Children.Add(stage);
            stage.Children.Add(canvas);
            welcome = BuildWelcome();
            stage.Children.Add(welcome);
            message = new Border
            {
                Padding = new Thickness(18, 12),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsVisible = false,
                MaxWidth = 500,
                Margin = new Thickness(16)
            };
            BindResource(message, Border.BackgroundProperty, "Chrome");
            messageText.TextWrapping = TextWrapping.Wrap;
            messageText.TextAlignment = TextAlignment.Center;
            message.Child = messageText;
            stage.Children.Add(message);
            panel = new Border
            {
                BorderThickness = new Thickness(1, 0, 0, 0),
                Width = 300,
                Padding = new Thickness(16, 12),
                IsVisible = false
            };
            BindResource(panel, Border.BackgroundProperty, "Chrome");
            BindResource(panel, Border.BorderBrushProperty, "Border");
            panel.Child = new ScrollViewer { Content = panelBody, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
            Grid.SetColumn(panel, 1);
            stage.Children.Add(panel);

            statusBar = BuildStatus();
            statusHost = new Grid { Height = 40, ClipToBounds = true };
            BindResource(statusHost, Panel.BackgroundProperty, "Canvas");
            statusBackdrop = new ImageToolbarBackdrop(canvas, true);
            statusBackdrop.Bind(ImageToolbarBackdrop.BaseBrushProperty, statusBackdrop.GetResourceObservable("Viewer.Canvas"));
            statusTint = new Border { IsHitTestVisible = false };
            BindResource(statusTint, Border.BackgroundProperty, "ToolbarTint");
            statusHost.Children.Add(statusBackdrop);
            statusHost.Children.Add(statusTint);
            statusHost.Children.Add(statusBar);
            Grid.SetRow(statusHost, 2);
            root.Children.Add(statusHost);

            commandMenu = BuildCommandMenu();
            UpdateThemeMenu();
            ActualThemeVariantChanged += delegate { ApplyNativeTheme(); };
            canvas.ContextMenu = commandMenu;
            canvas.ViewChanged += UpdateViewStatus;
            canvas.Navigate += Navigate;
            canvas.ToggleActualSize += delegate { if (canvas.View.IsFit) canvas.ActualSize(); else canvas.Fit(); };
            AddHandler(KeyDownEvent, OnPreviewKey, RoutingStrategies.Tunnel);
            DragDrop.SetAllowDrop(this, true);
            AddHandler(DragDrop.DragOverEvent, OnDragOver);
            AddHandler(DragDrop.DropEvent, OnDrop);
            Opened += delegate
            {
                // Hide/Show raises Opened again. Glass, trackpad, and the startup
                // file list must be installed only the first time.
                if (!openedInitialized)
                {
                    openedInitialized = true;
                    if (OperatingSystem.IsMacOS())
                    {
                        nativeGlass = MacNativeAppearance.TryApply(this);
                        MacNativeAppearance.SetToolbarVisible(this, !chromeHidden);
                        macTrackpadScroll = MacTrackpadScroll.Attach(this, canvas);
                        // The native glass surface only composites when Avalonia also
                        // drives the window blur path, so keep AcrylicBlur while the
                        // glass view is installed. Without it the window stays opaque
                        // and paints over the glass.
                        TransparencyLevelHint = new[] { nativeGlass ? WindowTransparencyLevel.AcrylicBlur : WindowTransparencyLevel.None };
                        ApplyThemeSurfaces();
                        ApplyNativeTheme();
                    }
                    string[] initialFiles = this.activation.MarkWindowOpened();
                    if (initialFiles.Length > 0) OpenPaths(initialFiles);
                }
                canvas.Focus();
            };
            Closed += delegate
            {
                macTrackpadScroll?.Dispose();
                macTrackpadScroll = null;
                closed = true;
                requestId++;
                CancelLoad(); ReleaseImageLease(); imageCache.Dispose(); loaded = null;
                clipboardImage?.Dispose();
                canvas.ClearImage();
            };
            ApplyThemeSurfaces();
            UpdateNavigation();
            UpdateViewStatus();
        }

        public void QueueFileActivation(string[] paths)
        {
            if (closed) return;
            string[] current = activation.QueueFileActivation(paths);
            if (current == null) return;
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (!IsVisible) Show();
            Activate();
            OpenPaths(current);
        }

        private Control BuildToolbar()
        {
            var bar = new Grid { Height = 40 };
            BindResource(bar, Panel.BackgroundProperty, "Chrome");
            if (OperatingSystem.IsMacOS())
                WindowDecorationProperties.SetElementRole(bar, WindowDecorationsElementRole.TitleBar);
            bar.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            bar.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
            bar.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            var left = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(OperatingSystem.IsMacOS() ? 94 : 6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            if (OperatingSystem.IsMacOS())
                WindowDecorationProperties.SetElementRole(left, WindowDecorationsElementRole.User);
            left.Children.Add(ToolButton("open", "打开图片  " + OpenShortcut, OpenFile));
            var fileOptions = ToolButton("down", "文件菜单", delegate { });
            fileOptions.Width = 20;
            var fileMenu = new ContextMenu();
            fileMenu.Classes.Add("viewerMenu");
            AddMenu(fileMenu, "打开图片…", OpenFile);
            AddMenu(fileMenu, "打开文件夹…", OpenFolder);
            fileOptions.Click += delegate { fileMenu.Open(fileOptions); };
            left.Children.Add(fileOptions);
            left.Children.Add(Divider());
            previous = ToolButton("left", "上一张  ← / Page Up", delegate { Navigate(-1); });
            next = ToolButton("right", "下一张  → / Space / Page Down", delegate { Navigate(1); });
            left.Children.Add(previous);
            left.Children.Add(next);
            left.Children.Add(Divider());
            fit = ToolButton("fit", "适应窗口  F", canvas.Fit);
            actual = TextButton("1:1", "实际像素  0", canvas.ActualSize, 38);
            left.Children.Add(fit);
            left.Children.Add(actual);
            left.Children.Add(Divider());
            left.Children.Add(ToolButton("minus", "缩小  −", delegate { canvas.Zoom(1 / 1.18); }));
            zoomInput.Width = 74;
            if (OperatingSystem.IsMacOS())
                WindowDecorationProperties.SetElementRole(zoomInput, WindowDecorationsElementRole.User);
            zoomInput.Height = 26;
            zoomInput.FontSize = 12;
            zoomInput.TextAlignment = TextAlignment.Center;
            zoomInput.VerticalContentAlignment = VerticalAlignment.Center;
            zoomInput.Margin = new Thickness(4, 0);
            zoomInput.Padding = new Thickness(2, 0);
            ToolTip.SetTip(zoomInput, "输入缩放百分比，按 Enter 应用");
            zoomInput.GotFocus += delegate { zoomInput.SelectAll(); };
            // TextChanged is posted after rendering, when the synchronization
            // guard has already been released. TextChanging is synchronous.
            zoomInput.TextChanging += delegate { if (!syncingZoomText) zoomTextDirty = true; };
            zoomInput.LostFocus += delegate { TryApplyZoom(); };
            left.Children.Add(zoomInput);
            left.Children.Add(ToolButton("plus", "放大  +", delegate { canvas.Zoom(1.18); }));
            left.Children.Add(Divider());
            left.Children.Add(ToolButton("rotate", "顺时针旋转  R；反向旋转  Shift+R", delegate { Rotate(1); }));
            bar.Children.Add(left);

            var dragRegion = new Border { Background = Brushes.Transparent };
            if (OperatingSystem.IsMacOS())
                WindowDecorationProperties.SetElementRole(dragRegion, WindowDecorationsElementRole.TitleBar);
            Grid.SetColumn(dragRegion, 1);
            bar.Children.Add(dragRegion);

            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            if (OperatingSystem.IsMacOS())
                WindowDecorationProperties.SetElementRole(right, WindowDecorationsElementRole.User);
            right.Children.Add(ToolButton("info", "图片信息  I", delegate { TogglePanel("info"); }));
            fullscreenButton = ToolButton("fullscreen", "进入全屏  F11", ToggleFullscreen);
            right.Children.Add(fullscreenButton);
            Button more = null;
            more = ToolButton("more", "更多操作", delegate { more.ContextMenu.Open(more); });
            // A ContextMenu can only open on its attached control; the canvas has its own.
            more.ContextMenu = BuildCommandMenu();
            right.Children.Add(more);
            Grid.SetColumn(right, 2);
            bar.Children.Add(right);
            return bar;
        }

        private Control BuildStatus()
        {
            var bottom = new Grid { Height = 40 };
            BindResource(bottom, Panel.BackgroundProperty, "Chrome");
            bottom.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
            bottom.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            bottom.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            bottom.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            filename.VerticalAlignment = VerticalAlignment.Center;
            filename.Margin = new Thickness(10, 0, 8, 0);
            filename.TextTrimming = TextTrimming.CharacterEllipsis;
            bottom.Children.Add(filename);
            metadata.VerticalAlignment = VerticalAlignment.Center;
            metadata.Margin = new Thickness(8, 0, 10, 0);
            metadata.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(metadata, 1);
            bottom.Children.Add(metadata);
            displayMode.Height = 32;
            displayMode.MinWidth = 74;
            displayMode.VerticalAlignment = VerticalAlignment.Center;
            displayMode.HorizontalContentAlignment = HorizontalAlignment.Center;
            displayMode.VerticalContentAlignment = VerticalAlignment.Center;
            displayMode.Margin = new Thickness(4, 0);
            displayMode.Classes.Add("tool");
            displayMode.Click += delegate { SetDisplayMode(!canvas.PixelMode); };
            Grid.SetColumn(displayMode, 2);
            bottom.Children.Add(displayMode);
            counter.VerticalAlignment = VerticalAlignment.Center;
            counter.Margin = new Thickness(10, 0, 10, 0);
            Grid.SetColumn(counter, 3);
            bottom.Children.Add(counter);
            return bottom;
        }

        private Border BuildWelcome()
        {
            var box = new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var body = new StackPanel();
            body.Children.Add(Text("拖入图片，或打开文件", 14, "#BBBBBB"));
            var open = new Button
            {
                Content = "打开图片…",
                Height = 30,
                MinWidth = 106,
                Margin = new Thickness(0, 16, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            BindResource(open, Button.BackgroundProperty, "Chrome");
            BindResource(open, Button.ForegroundProperty, "Text");
            ToolTip.SetTip(open, "打开图片  " + OpenShortcut);
            open.Click += delegate { OpenFile(); };
            body.Children.Add(open);
            box.Child = body;
            return box;
        }

        private ContextMenu BuildCommandMenu()
        {
            var menu = new ContextMenu();
            menu.Classes.Add("viewerMenu");
            AddMenu(menu, "打开图片", OpenFile);
            AddMenu(menu, "打开文件夹", OpenFolder);
            AddMenu(menu, "粘贴图片", delegate { _ = PasteImage(); }, PasteShortcut);
            var copyImage = MenuItem("复制图片", CopyShortcut, canvas.HasImage);
            copyImage.Click += delegate { _ = CopyImage(); };
            copyImageItems.Add(copyImage);
            menu.Items.Add(copyImage);
            var reveal = MenuItem(OperatingSystem.IsMacOS() ? "在访达中显示" : "在文件管理器中定位", "Ctrl+Enter", loaded != null);
            reveal.Click += delegate { RevealFile(); };
            revealItems.Add(reveal);
            menu.Items.Add(reveal);
            menu.Items.Add(new Separator());
            AddMenu(menu, "适应窗口", canvas.Fit, "F");
            AddMenu(menu, "实际像素", canvas.ActualSize, "0");
            var preserve = MenuItem("保持缩放与位置", "K");
            preserve.ToggleType = MenuItemToggleType.CheckBox;
            preserve.IsChecked = preserveZoom;
            preserve.Click += delegate { SetPreserveZoom(!preserveZoom); };
            preserveItems.Add(preserve);
            menu.Items.Add(preserve);
            AddMenu(menu, "顺时针旋转", delegate { Rotate(1); }, "R");
            var modes = MenuItem("显示模式", "P");
            var smooth = new MenuItem { Header = "平滑模式（适合照片）", ToggleType = MenuItemToggleType.CheckBox, IsChecked = !canvas.PixelMode };
            var pixel = new MenuItem { Header = "像素模式（保留像素边界）", ToggleType = MenuItemToggleType.CheckBox, IsChecked = canvas.PixelMode };
            smooth.Classes.Add("viewerMenuItem");
            pixel.Classes.Add("viewerMenuItem");
            smooth.Click += delegate { SetDisplayMode(false); };
            pixel.Click += delegate { SetDisplayMode(true); };
            smoothModeItems.Add(smooth);
            pixelModeItems.Add(pixel);
            modes.Items.Add(smooth);
            modes.Items.Add(pixel);
            menu.Items.Add(modes);
            AddMenu(menu, "透明背景棋盘", canvas.ToggleCheckerboard, "B");
            menu.Items.Add(new Separator());
            fullscreenItems.Add(AddMenu(menu, "进入全屏", ToggleFullscreen, "F11"));
            toolbarItems.Add(AddMenu(menu, "隐藏工具栏", ToggleChrome, "T"));
            var appearance = MenuItem("主题");
            foreach (DesktopThemeMode mode in new[] { DesktopThemeMode.System, DesktopThemeMode.Light, DesktopThemeMode.Dark })
            {
                var selectedMode = mode;
                var item = MenuItem(mode == DesktopThemeMode.System ? "跟随系统" : mode == DesktopThemeMode.Light ? "浅色" : "深色");
                item.ToggleType = MenuItemToggleType.Radio;
                item.IsChecked = mode == themeMode;
                item.Click += delegate { SetThemeMode(selectedMode, true); };
                if (!themeItems.ContainsKey(mode)) themeItems[mode] = new List<MenuItem>();
                themeItems[mode].Add(item);
                appearance.Items.Add(item);
            }
            menu.Items.Add(appearance);
            if (residentPreference != null)
            {
                var settings = MenuItem("设置");
                var keepRunning = MenuItem("关闭窗口后保持运行");
                keepRunning.ToggleType = MenuItemToggleType.CheckBox;
                keepRunning.IsChecked = residentEnabled;
                keepRunning.Click += delegate { SetKeepRunning(!residentEnabled); };
                residentItems.Add(keepRunning);
                settings.Items.Add(keepRunning);
                menu.Items.Add(settings);
                menu.Items.Add(new Separator());
                AddMenu(menu, "退出应用", QuitApplication, "⌘Q");
            }
            AddMenu(menu, "操作指南", delegate { TogglePanel("help"); }, "F1");
            return menu;
        }

        private void SetKeepRunning(bool enabled)
        {
            bool saved = residentPreference.Save(enabled);
            residentEnabled = enabled;
            foreach (var item in residentItems) item.IsChecked = enabled;
            ResidentPreferenceChanged?.Invoke(enabled);
            if (!saved) ShowMessage("本次会话已应用设置，但未能保存偏好。下次启动可能恢复原设置。");
        }

        private void QuitApplication()
        {
            if (QuitRequested != null) QuitRequested();
            else
            {
                var desktop = Application.Current == null ? null : Application.Current.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
                desktop?.Shutdown();
            }
        }

        private static MenuItem MenuItem(string label, string shortcut = null, bool enabled = true)
        {
            var item = new MenuItem { Header = label, IsEnabled = enabled };
            item.Classes.Add("viewerMenuItem");
            if (!string.IsNullOrEmpty(shortcut))
            {
                string keyName = shortcut.StartsWith("⌘", StringComparison.Ordinal) ? shortcut.Substring(1) :
                    shortcut.StartsWith("Ctrl+", StringComparison.Ordinal) ? shortcut.Substring(5) : shortcut;
                if (keyName == "0") keyName = "D0";
                Key key;
                if (Enum.TryParse(keyName, true, out key))
                    item.InputGesture = new KeyGesture(key,
                        shortcut.StartsWith("⌘", StringComparison.Ordinal) ? KeyModifiers.Meta :
                        shortcut.StartsWith("Ctrl+", StringComparison.Ordinal) ? KeyModifiers.Control : KeyModifiers.None);
            }
            return item;
        }

        private static MenuItem AddMenu(ContextMenu menu, string label, Action action, string shortcut = null)
        {
            var item = MenuItem(label, shortcut);
            item.Click += delegate { action(); };
            menu.Items.Add(item);
            return item;
        }

        private Button ToolButton(string icon, string tip, Action action)
        {
            var button = new Button
            {
                Content = new ToolIcon(icon),
                Width = 32,
                Height = 32,
                Padding = new Thickness(0),
                Margin = new Thickness(1, 0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            if (OperatingSystem.IsMacOS())
                WindowDecorationProperties.SetElementRole(button, WindowDecorationsElementRole.User);
            button.Classes.Add("tool");
            ToolTip.SetTip(button, tip);
            button.Click += delegate { action(); };
            return button;
        }

        private Button TextButton(string label, string tip, Action action, double width)
        {
            var button = new Button
            {
                Content = label,
                MinWidth = width,
                Height = 32,
                Margin = new Thickness(1, 0),
                Padding = new Thickness(6, 0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            if (OperatingSystem.IsMacOS())
                WindowDecorationProperties.SetElementRole(button, WindowDecorationsElementRole.User);
            button.Classes.Add("tool");
            ToolTip.SetTip(button, tip);
            button.Click += delegate { action(); };
            return button;
        }

        private static Border Divider()
        {
            var divider = new Border { Width = 1, Height = 18, Margin = new Thickness(6, 0), VerticalAlignment = VerticalAlignment.Center };
            BindResource(divider, Border.BackgroundProperty, "Border");
            return divider;
        }

        private static void BindResource(Control target, AvaloniaProperty property, string role)
        {
            target.Bind(property, target.GetResourceObservable("Viewer." + role));
        }

        private static TextBlock Text(string value, double size, string color)
        {
            var text = new TextBlock { Text = value, FontSize = size };
            string role = color == "#666666" ? "Muted" : color == "#BBBBBB" ? "Welcome" : "Text";
            BindResource(text, TextBlock.ForegroundProperty, role);
            return text;
        }

        private static ThemeVariant ThemeVariantFor(DesktopThemeMode mode)
        {
            return mode == DesktopThemeMode.Dark ? ThemeVariant.Dark : mode == DesktopThemeMode.Light ? ThemeVariant.Light : ThemeVariant.Default;
        }

        private void SetThemeMode(DesktopThemeMode mode, bool save)
        {
            themeMode = mode;
            RequestedThemeVariant = ThemeVariantFor(mode);
            ApplyNativeTheme();
            UpdateThemeMenu();
            if (save && !themePreference.Save(mode))
                ShowMessage("主题已切换，但未能保存偏好。下次启动可能恢复原来的主题。");
        }

        private void ApplyNativeTheme()
        {
            MacNativeAppearance.SetAppearance(this, ActualThemeVariant == ThemeVariant.Dark);
        }

        private void UpdateThemeMenu()
        {
            foreach (var pair in themeItems)
                foreach (var item in pair.Value) item.IsChecked = pair.Key == themeMode;
        }

        private void ApplyThemeSurfaces()
        {
            // Only update brushes. The decoded image, cache lease and viewport stay intact.
            BindResource(this, BackgroundProperty, nativeGlass ? "Transparent" : "Canvas");
            if (toolbar != null) BindResource(toolbar, Panel.BackgroundProperty, nativeGlass && OperatingSystem.IsMacOS() ? "Transparent" : "Chrome");
            if (toolbarBackdrop != null) toolbarBackdrop.IsVisible = nativeGlass && OperatingSystem.IsMacOS();
            if (toolbarTint != null) toolbarTint.IsVisible = nativeGlass && OperatingSystem.IsMacOS();
            if (statusBar != null) BindResource(statusBar, Panel.BackgroundProperty, nativeGlass && OperatingSystem.IsMacOS() ? "Transparent" : "Chrome");
            if (statusBackdrop != null) statusBackdrop.IsVisible = nativeGlass && OperatingSystem.IsMacOS();
            if (statusTint != null) statusTint.IsVisible = nativeGlass && OperatingSystem.IsMacOS();
            if (panel != null) BindResource(panel, Border.BackgroundProperty, nativeGlass ? "GlassChrome" : "Chrome");
            // The canvas paints its own opaque backdrop, which would cover the
            // native glass surface; let the glass show through when it is active.
            BindResource(canvas, ImageCanvas.CanvasBrushProperty, nativeGlass ? "Transparent" : "Canvas");
        }

        private async void OpenFile()
        {
            try
            {
                if (StorageProvider == null) return;
                var options = new FilePickerOpenOptions
                {
                    Title = "选择图片",
                    AllowMultiple = true,
                    FileTypeFilter = new List<FilePickerFileType>
                    {
                        new FilePickerFileType("图片文件")
                        {
                            Patterns = new[] { "*.jpg", "*.jpeg", "*.png", "*.bmp", "*.gif", "*.tif", "*.tiff", "*.ico", "*.wdp", "*.jxr", "*.webp" }
                        },
                        new FilePickerFileType("所有文件") { Patterns = new[] { "*.*" } }
                    }
                };
                if (loaded != null)
                    options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(Path.GetDirectoryName(loaded.Path));
                var picked = await StorageProvider.OpenFilePickerAsync(options);
                var paths = LocalPaths(picked);
                if (paths.Count > 0) OpenPaths(paths.ToArray());
            }
            catch (Exception ex) { ShowMessage("无法打开：" + ex.Message + "\n可以重新选择图片或文件夹。"); }
        }

        private async void OpenFolder()
        {
            try
            {
                if (StorageProvider == null) return;
                var options = new FolderPickerOpenOptions { Title = "选择图片所在的文件夹", AllowMultiple = false };
                if (loaded != null)
                    options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(Path.GetDirectoryName(loaded.Path));
                var picked = await StorageProvider.OpenFolderPickerAsync(options);
                var paths = LocalPaths(picked);
                if (paths.Count > 0) OpenPaths(paths.ToArray());
            }
            catch (Exception ex) { ShowMessage("无法打开：" + ex.Message + "\n可以重新选择图片或文件夹。"); }
        }

        private static List<string> LocalPaths(IEnumerable<IStorageItem> items)
        {
            var paths = new List<string>();
            if (items == null) return paths;
            foreach (var item in items)
            {
                string path = item.TryGetLocalPath();
                if (!String.IsNullOrWhiteSpace(path)) paths.Add(path);
            }
            return paths;
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            e.DragEffects = e.DataTransfer != null && e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            var paths = LocalPaths(e.DataTransfer == null ? null : e.DataTransfer.TryGetFiles());
            if (paths.Count > 0) OpenPaths(paths.ToArray());
            e.Handled = true;
        }

        public async void OpenPaths(string[] paths)
        {
            int version = BeginLoad();
            var cancellation = loadCancellation.Token;
            var previousList = directorySnapshot;
            var opening = Task.Run(() => ImageFileList.Open(paths, cancellation, previousList), cancellation);
            fitOnNextImage = true;
            files = new List<string>();
            index = -1;
            pendingMoves = new List<int>();
            // Keep the last frame until the selected file is ready. Clearing the
            // viewport and rebuilding the toolbar here costs an extra UI frame.
            if (clipboardImage != null) ResetDisplay();
            else
            {
                loaded = null;
                canvas.CancelWheelZoom();
                UpdateViewStatus();
                if (panelKind == "info") BuildPanel();
            }
            welcome.IsVisible = false;
            message.IsVisible = false;
            ShowLoadingDelayed(version);
            try
            {
                var initial = await opening;
                if (closed || version != requestId) return;
                directorySnapshot = initial;
                files = initial.Files;
                if (files.Count == 0)
                {
                    pendingMoves = null;
                    ResetDisplay();
                    UpdateNavigation();
                    ShowMessage("没有找到可查看的图片。\n请打开 JPG、PNG、WebP、BMP、GIF、TIFF 或 ICO 文件。");
                    return;
                }
                if (!initial.NeedsSiblings)
                {
                    ShowIndex(ResolvePendingMoves(initial.Index), version, true);
                    return;
                }

                // Decode the selected file and discover its neighbours independently.
                ShowIndex(0, version, true);
                var folder = await Task.Run(() => initial.WithSiblings(cancellation), cancellation);
                if (closed || version != requestId) return;
                directorySnapshot = folder;
                files = folder.Files;
                index = folder.Index;
                int target = ResolvePendingMoves(index);
                if (target != index) ShowIndex(target, BeginLoad());
                else
                {
                    UpdateNavigation();
                    if (loaded != null) imageLease.PreloadNeighbours(files, index, navigationDirection);
                }
            }
            catch (Exception ex)
            {
                if (closed || version != requestId) return;
                // Losing directory access must not discard a readable file.
                pendingMoves = null;
                UpdateNavigation();
                if (index >= 0)
                {
                    ToolTip.SetTip(counter, "无法读取同目录图片：" + ex.Message);
                    return;
                }
                ResetDisplay();
                ShowMessage("无法打开：" + ex.Message + "\n可以重新选择图片或文件夹。");
            }
        }

        private int ResolvePendingMoves(int target)
        {
            foreach (int move in pendingMoves) target = ImageFileList.Move(target, move, files.Count);
            pendingMoves = null;
            return target;
        }

        public void Navigate(int direction)
        {
            if (pendingMoves != null) { pendingMoves.Add(direction); return; }
            if (files.Count == 0) return;
            int target = ImageFileList.Move(index, direction, files.Count);
            if (target != index) ShowIndex(target, BeginLoad());
        }

        private int BeginLoad()
        {
            CancelLoad();
            loadCancellation = new CancellationTokenSource();
            imageCache.Preload(null);
            return ++requestId;
        }

        private async void ShowIndex(int target, int version, bool opening = false)
        {
            // Early navigation can replace the first decode while the previous
            // folder is still on screen. Never inherit that folder's zoom.
            bool keepView = !fitOnNextImage && preserveZoom && canvas.HasImage;
            navigationDirection = target < index ? -1 : 1;
            index = target;
            if (clipboardImage != null) { clipboardImage.Dispose(); clipboardImage = null; }
            string path = files[index];
            CancellationToken cancellation = loadCancellation.Token;
            canvas.CancelWheelZoom();
            ImageLoadCache<Picture>.Lease nextLease = null;
            try
            {
                var loading = imageCache.LoadAsync(path, cancellation);
                userTurns = 0;
                if (!loading.IsCompleted && !opening)
                {
                    loaded = null;
                    UpdateViewStatus();
                    if (panelKind == "info") BuildPanel();
                    message.IsVisible = false;
                    ShowLoadingDelayed(version);
                }
                nextLease = await loading;
                if (closed || version != requestId) return;
                loaded = nextLease.Value;
                ApplyOrientation(keepView);
                fitOnNextImage = false;
                ReleaseImageLease(); imageLease = nextLease; nextLease = null;
                ShowFileName(path);
                metadata.Text = loaded.PixelWidth + " × " + loaded.PixelHeight + "   " + FormatSize(loaded.FileSize) + (loaded.IsPreview ? "   已缩小预览" : "");
                if (Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(".webp", StringComparison.OrdinalIgnoreCase)) metadata.Text += "   首帧";
                if (panelKind == "info") BuildPanel();
                if (pendingMoves == null) imageLease.PreloadNeighbours(files, index, navigationDirection);
            }
            catch (Exception ex)
            {
                if (!closed && version == requestId)
                {
                    loaded = null;
                    canvas.ClearImage();
                    ReleaseImageLease(); UpdateViewStatus();
                    if (panelKind == "info") BuildPanel();
                    ShowFileName(path);
                    metadata.Text = "打开失败";
                    ShowMessage("无法显示「" + Path.GetFileName(path) + "」\n" + ex.Message + "\n可用方向键继续浏览，或重新打开图片。");
                }
            }
            finally { if (nextLease != null) nextLease.Dispose(); }
        }

        // Publish the filename with the corresponding pixels. Rapid navigation
        // then avoids a separate layout pass for each intermediate loading state.
        private void ShowFileName(string path)
        {
            filename.Text = Path.GetFileName(path);
            ToolTip.SetTip(filename, path);
            Title = filename.Text + " - Fast Image Viewer";
            UpdateNavigation();
            message.IsVisible = false;
        }

        private void ApplyOrientation(bool preserveView = false)
        {
            if (loaded == null && clipboardImage == null) return;
            var pixels = loaded == null ? clipboardImage : loaded.Pixels;
            int turns = loaded == null ? 0 : loaded.ExifQuarterTurns;
            int width = loaded == null ? clipboardWidth : loaded.PixelWidth;
            int height = loaded == null ? clipboardHeight : loaded.PixelHeight;
            canvas.SetPixels(pixels, width, height, turns, loaded != null && loaded.ExifFlipHorizontal, userTurns, preserveView);
        }

        private void Rotate(int turns)
        {
            if (loaded == null && clipboardImage == null) return;
            userTurns = (userTurns + turns + 4) % 4;
            ApplyOrientation();
        }

        private void UpdateNavigation()
        {
            previous.IsEnabled = index > 0;
            next.IsEnabled = index >= 0 && index < files.Count - 1;
            counter.Text = pendingMoves != null ? "…" : files.Count == 0 ? "" : (index + 1) + " / " + files.Count;
        }

        private void ResetDisplay()
        {
            if (clipboardImage != null) { clipboardImage.Dispose(); clipboardImage = null; }
            clipboardWidth = clipboardHeight = 0; clipboardIsPreview = false;
            loaded = null;
            canvas.ClearImage();
            ReleaseImageLease();
            filename.Text = "";
            ToolTip.SetTip(filename, null);
            metadata.Text = "";
            Title = "Fast Image Viewer";
            if (panelKind == "info") BuildPanel();
        }

        private void UpdateViewStatus()
        {
            UpdateDisplayModeStatus(false);
            UpdateZoomText(false);
            bool hasImage = canvas.HasImage;
            foreach (var item in copyImageItems) item.IsEnabled = loaded != null || clipboardImage != null;
            foreach (var item in revealItems) item.IsEnabled = loaded != null && !String.IsNullOrEmpty(loaded.Path);
            zoomInput.IsEnabled = fit.IsEnabled = actual.IsEnabled = hasImage;
            fit.Classes.Set("active", hasImage && canvas.View.IsFit);
            actual.Classes.Set("active", hasImage && !canvas.View.IsFit && Math.Abs(canvas.View.Scale * canvas.DpiScale - 1) < 0.001);
        }

        private void SetDisplayMode(bool pixel)
        {
            canvas.PixelMode = pixel;
            UpdateDisplayModeStatus(true);
        }

        private void UpdateDisplayModeStatus(bool force)
        {
            if (!force && displayedPixelMode == canvas.PixelMode) return;
            displayedPixelMode = canvas.PixelMode;
            displayMode.Content = canvas.PixelMode ? "像素模式" : "平滑模式";
            ToolTip.SetTip(displayMode, canvas.PixelMode
                ? "当前：像素模式。放大时保留像素边界。单击或按 P 切换为平滑模式。"
                : "当前：平滑模式。缩放时平滑图像边缘，适合照片。单击或按 P 切换为像素模式。");
            foreach (var item in smoothModeItems) item.IsChecked = !canvas.PixelMode;
            foreach (var item in pixelModeItems) item.IsChecked = canvas.PixelMode;
        }

        private void UpdateZoomText(bool force)
        {
            if (!force && zoomInput.IsKeyboardFocusWithin && zoomTextDirty) return;
            syncingZoomText = true;
            zoomInput.Text = canvas.HasImage
                ? (canvas.View.Scale * canvas.DpiScale * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%"
                : "";
            zoomTextDirty = false;
            syncingZoomText = false;
        }

        private bool TryApplyZoom()
        {
            if (!canvas.HasImage) { UpdateZoomText(true); return false; }
            if (!zoomTextDirty) { UpdateZoomText(true); return true; }
            double percent;
            string value = zoomInput.Text.Trim().TrimEnd('%').Trim();
            if (!Double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out percent) || Double.IsNaN(percent) || Double.IsInfinity(percent) || percent <= 0 || percent > 3200)
            {
                UpdateZoomText(true);
                return false;
            }
            canvas.Zoom(percent / (canvas.View.Scale * canvas.DpiScale * 100));
            UpdateZoomText(true);
            return true;
        }

        private async void ShowLoadingDelayed(int version)
        {
            await Task.Delay(150);
            if (closed || requestId != version || loaded != null || message.IsVisible) return;
            if (index < 0) ShowMessage("正在读取图片列表…");
            else
            {
                ShowFileName(files[index]);
                metadata.Text = "正在打开…";
                ShowMessage("正在打开图片…");
            }
        }

        private void ShowMessage(string text)
        {
            messageText.Text = text;
            message.IsVisible = true;
        }

        private static string FormatSize(long size)
        {
            return size < 1048576 ? (size / 1024.0).ToString("0.#") + " KB" : (size / 1048576.0).ToString("0.#") + " MB";
        }

        private void TogglePanel(string kind)
        {
            if (panel.IsVisible && panelKind == kind) { panel.IsVisible = false; panelKind = null; return; }
            panelKind = kind;
            BuildPanel();
            panel.IsVisible = true;
        }

        private void BuildPanel()
        {
            panelBody.Children.Clear();
            var heading = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            heading.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
            heading.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            var title = Text(panelKind == "help" ? "快捷键" : "图片信息", 14, "#262626");
            title.VerticalAlignment = VerticalAlignment.Center;
            heading.Children.Add(title);
            var close = ToolButton("close", "关闭面板  Esc", delegate { panel.IsVisible = false; panelKind = null; });
            Grid.SetColumn(close, 1);
            heading.Children.Add(close);
            panelBody.Children.Add(heading);
            if (panelKind == "help")
            {
                HelpRow("滚轮", "围绕鼠标连续缩放");
                if (OperatingSystem.IsMacOS()) HelpRow("触控板双指滑动 / 捏合", "移动图片 / 围绕指针位置缩放");
                HelpRow("左键拖动", "自由平移图片");
                HelpRow("双击", "适应窗口 / 实际像素");
                HelpRow("← → / PgUp PgDn", "上一张 / 下一张");
                HelpRow("Space / Shift+Space", "下一张 / 上一张");
                HelpRow("Shift+滚轮", "上一张 / 下一张");
                HelpRow("缩放输入框", "Enter 应用，Esc 取消");
                HelpRow("+ / −", "以窗口中心缩放");
                HelpRow("F / 0", "适应窗口 / 实际像素");
                HelpRow("Ctrl+方向键", "平移图片");
                HelpRow("Home / End", "第一张 / 最后一张");
                HelpRow("R / Shift+R", "顺时针 / 逆时针旋转");
                HelpRow(OperatingSystem.IsMacOS() ? "F11 / ⌃⌘F" : "F11", "切换全屏");
                HelpRow("Esc", "取消缩放输入、关闭侧栏或退出全屏");
                HelpRow("T", "隐藏 / 显示工具栏");
                HelpRow("P", "平滑 / 像素模式，底栏显示当前模式");
                HelpRow("B", "透明棋盘");
                HelpRow("D", "切换浅色 / 深色主题；更多菜单可选择跟随系统");
                HelpRow(OpenShortcut, "打开图片");
                HelpRow(CopyShortcut + " / " + PasteShortcut, "复制图片 / 粘贴图片或文件");
                HelpRow("Ctrl+Enter", OperatingSystem.IsMacOS() ? "在访达中显示" : "打开图片所在的文件夹");
                HelpRow("K", "保持缩放与位置切图");
                HelpRow(RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "⌘⇧O" : "Ctrl+Shift+O", "打开文件夹");
                HelpRow("I / F1", "图片信息 / 操作指南");
                if (OperatingSystem.IsMacOS())
                    HelpRow("⌘Q", "退出应用。开启「设置 → 关闭窗口后保持运行」后，红色关闭按钮和 ⌘W 只隐藏窗口");
            }
            else if (clipboardImage != null)
            {
                InfoRow("来源", "剪贴板");
                InfoRow("尺寸", clipboardWidth + " × " + clipboardHeight + " 像素");
                if (clipboardIsPreview) InfoRow("大图预览", "放大后细节以预览图为准。");
                var copyPath = TextButton("复制文件路径", "剪贴板图片没有文件路径", delegate { }, 130);
                copyPath.IsEnabled = false;
                panelBody.Children.Add(copyPath);
            }
            else if (loaded == null) panelBody.Children.Add(Text("请先打开图片。", 12, "#666666"));
            else
            {
                InfoRow("文件名", Path.GetFileName(loaded.Path));
                InfoRow("尺寸", loaded.PixelWidth + " × " + loaded.PixelHeight + " 像素");
                InfoRow("大小", FormatSize(loaded.FileSize));
                InfoRow("路径", loaded.Path);
                if (loaded.IsPreview) InfoRow("大图预览", "解码尺寸限制为 3200 万像素；放大后细节以预览图为准。");
                string extension = Path.GetExtension(loaded.Path).ToLowerInvariant();
                if (extension == ".gif" || extension == ".tif" || extension == ".tiff" || extension == ".ico")
                    InfoRow("显示帧", "当前版本显示第一帧。");
                string copyPath = loaded.Path;
                var copy = TextButton("复制文件路径", "复制文件路径", delegate { CopyPath(copyPath); }, 130);
                copy.HorizontalAlignment = HorizontalAlignment.Left;
                panelBody.Children.Add(copy);
            }
        }

        private void SetPreserveZoom(bool enabled)
        {
            preserveZoom = enabled;
            foreach (var item in preserveItems) item.IsChecked = enabled;
            ToolTip.SetTip(counter, enabled ? "切图保持缩放与位置；适应窗口模式仍自动适应。" : "切图自动适应窗口。");
        }

        public async Task CopyImage()
        {
            if (loaded == null && clipboardImage == null) return;
            int operation = ++clipboardOperationId;
            try
            {
                var pixels = loaded == null ? clipboardImage : loaded.Pixels;
                bool preview = loaded == null ? clipboardIsPreview : loaded.IsPreview;
                int exifTurns = loaded == null ? 0 : loaded.ExifQuarterTurns;
                bool flip = loaded != null && loaded.ExifFlipHorizontal;
                int rotation = userTurns;
                // SetPixels makes the source immutable. A full subset holds a
                // native reference through a navigation or close without a UI copy.
                byte[] png;
                using (var snapshot = new SKBitmap())
                {
                    if (!pixels.ExtractSubset(snapshot, pixels.Info.Rect))
                        throw new InvalidDataException("无法读取图片像素。");
                    png = await Task.Run(() => DesktopWorkflow.EncodeDisplayed(snapshot, exifTurns, flip, rotation));
                }
                await clipboardWriteGate.WaitAsync();
                try
                {
                    if (closed || operation != clipboardOperationId) return;
                    await clipboard.WriteImageAsync(png);
                    if (!closed && operation == clipboardOperationId)
                        ToolTip.SetTip(counter, preview ? "已复制当前预览图。" : "已复制图片。");
                }
                finally { clipboardWriteGate.Release(); }
            }
            catch (Exception ex) { if (!closed && operation == clipboardOperationId) ShowMessage("无法复制图片：" + ex.Message); }
        }

        public async Task PasteImage()
        {
            int version = requestId;
            int operation = ++clipboardOperationId;
            try
            {
                ClipboardPicture data = await clipboard.ReadAsync();
                if (closed || requestId != version || operation != clipboardOperationId) return;
                if (data.Paths != null && data.Paths.Length > 0) { OpenPaths(data.Paths); return; }
                if (data.Png == null) { ShowMessage("剪贴板中没有图片或图片文件。"); return; }
                var decoded = await Task.Run(() => DesktopWorkflow.DecodeClipboardPicture(data.Png, data.Width, data.Height));
                if (closed || requestId != version || operation != clipboardOperationId)
                {
                    decoded.Pixels.Dispose();
                    return;
                }
                SetClipboardPicture(decoded);
            }
            catch (Exception ex) { if (!closed && requestId == version && operation == clipboardOperationId) ShowMessage("无法粘贴图片：" + ex.Message); }
        }

        private void SetClipboardImage(SKBitmap pixels)
        {
            SetClipboardPicture(new DecodedClipboardPicture { Pixels = pixels, Width = pixels.Width, Height = pixels.Height });
        }

        private void SetClipboardPicture(DecodedClipboardPicture picture)
        {
            requestId++;
            CancelLoad(); imageCache.Preload(null);
            ResetDisplay();
            clipboardImage = picture.Pixels;
            clipboardWidth = picture.Width; clipboardHeight = picture.Height; clipboardIsPreview = picture.IsPreview;
            userTurns = 0;
            directorySnapshot = null;
            files = new List<string>();
            index = -1;
            UpdateNavigation();
            filename.Text = "剪贴板图片";
            metadata.Text = clipboardWidth + " × " + clipboardHeight + "   剪贴板" + (clipboardIsPreview ? "   已缩小预览" : "");
            Title = "剪贴板图片 - Fast Image Viewer";
            welcome.IsVisible = message.IsVisible = false;
            try { ApplyOrientation(); }
            catch { ResetDisplay(); throw; }
            if (panelKind == "info") BuildPanel();
        }

        private void RevealFile()
        {
            if (loaded == null || String.IsNullOrEmpty(loaded.Path)) return;
            try
            {
                string platform = RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "macos" :
                    RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "windows" : "linux";
                Process.Start(DesktopWorkflow.Reveal(loaded.Path, platform));
            }
            catch (Exception ex) { ShowMessage("无法定位文件：" + ex.Message); }
        }

        private void CancelLoad()
        {
            pendingMoves = null;
            if (loadCancellation == null) return;
            loadCancellation.Cancel(); loadCancellation.Dispose(); loadCancellation = null;
        }

        private void ReleaseImageLease()
        {
            if (imageLease == null) return;
            imageLease.Dispose(); imageLease = null;
        }

        private async void CopyPath(string path)
        {
            try
            {
                var top = TopLevel.GetTopLevel(this);
                if (top == null || top.Clipboard == null) return;
                await top.Clipboard.SetTextAsync(path);
            }
            catch (Exception) { ShowMessage("剪贴板正被其他程序使用，请稍后重试。"); }
        }

        private void HelpRow(string key, string description)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            row.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(113)));
            row.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
            var keyText = Text(key, 12, "#262626");
            keyText.TextWrapping = TextWrapping.Wrap;
            keyText.Margin = new Thickness(0, 0, 8, 0);
            var descriptionText = Text(description, 12, "#666666");
            descriptionText.TextWrapping = TextWrapping.Wrap;
            row.Children.Add(keyText);
            Grid.SetColumn(descriptionText, 1);
            row.Children.Add(descriptionText);
            panelBody.Children.Add(row);
        }

        private void InfoRow(string key, string value)
        {
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
            row.Children.Add(Text(key, 11, "#666666"));
            var text = Text(value, 12, "#262626");
            text.TextWrapping = TextWrapping.Wrap;
            text.Margin = new Thickness(0, 4, 0, 0);
            row.Children.Add(text);
            panelBody.Children.Add(row);
        }

        private void ToggleFullscreen()
        {
            canvas.Focus();
            if (MacNativeAppearance.DeferFullscreenCommand(this, FullscreenCommand.Toggle)) return;
            WindowState = WindowState == WindowState.FullScreen
                ? fullscreenReturnState
                : WindowState.FullScreen;
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property != WindowStateProperty || toolbar == null) return;
            var previous = change.GetOldValue<WindowState>();
            bool fullscreen = change.GetNewValue<WindowState>() == WindowState.FullScreen;
            if (fullscreen == (previous == WindowState.FullScreen)) return;

            // WindowState also reports transitions initiated by the native
            // green button. The setting used in a presentation is temporary.
            if (fullscreen)
            {
                fullscreenReturnState = previous == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
                normalChromeHidden = chromeHidden;
                chromeHidden = false;
            }
            else chromeHidden = normalChromeHidden;

            fullscreenButton.Content = new ToolIcon(fullscreen ? "exitFullscreen" : "fullscreen");
            string action = fullscreen ? "退出全屏" : "进入全屏";
            ToolTip.SetTip(fullscreenButton, action + "  F11");
            foreach (var item in fullscreenItems) item.Header = action;
            ApplyChrome();
        }

        private void ToggleChrome()
        {
            chromeHidden = !chromeHidden;
            ApplyChrome();
        }

        private void ApplyChrome()
        {
            bool hide = chromeHidden;
            if (hide && (toolbar.IsKeyboardFocusWithin || statusBar.IsKeyboardFocusWithin)) canvas.Focus();
            toolbar.IsVisible = !hide;
            toolbarHost.IsVisible = !hide;
            statusBar.IsVisible = !hide;
            statusHost.IsVisible = !hide;
            foreach (var item in toolbarItems) item.Header = hide ? "显示工具栏" : "隐藏工具栏";
            if (nativeTitleStrip != null)
            {
                nativeTitleStrip.IsVisible = hide && WindowState != WindowState.FullScreen;
                MacNativeAppearance.SetToolbarVisible(this, !hide);
            }
        }

        private void OnPreviewKey(object sender, KeyEventArgs e)
        {
            if (e.Handled) return;
            bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            bool command = e.KeyModifiers.HasFlag(KeyModifiers.Meta);
            bool commandOrCtrl = ctrl || (RuntimeInformation.IsOSPlatform(OSPlatform.OSX) && command);
            bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            if (e.KeyModifiers.HasFlag(KeyModifiers.Alt)) return;
            var top = TopLevel.GetTopLevel(this);
            var focused = top == null || top.FocusManager == null ? null : top.FocusManager.GetFocusedElement();
            Key key = e.Key;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX) && command && key == Key.W)
            { Close(); e.Handled = true; return; }
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX) && command && key == Key.Q)
            { QuitApplication(); e.Handled = true; return; }
            if (focused is MenuItem) return;
            if (key == Key.F11 || (OperatingSystem.IsMacOS() && ctrl && command && key == Key.F))
            { ToggleFullscreen(); e.Handled = true; return; }
            if (focused is TextBox)
            {
                if (key == Key.Enter) { TryApplyZoom(); canvas.Focus(); e.Handled = true; }
                else if (key == Key.Escape) { UpdateZoomText(true); canvas.Focus(); e.Handled = true; }
                return;
            }
            if (commandOrCtrl && key == Key.C) { _ = CopyImage(); }
            else if (commandOrCtrl && key == Key.V) { _ = PasteImage(); }
            else if (commandOrCtrl && key == Key.O) { if (shift) OpenFolder(); else OpenFile(); }
            else if (ctrl && key == Key.Enter) RevealFile();
            else if (key == Key.Escape)
            {
                if (panel.IsVisible) { panel.IsVisible = false; panelKind = null; canvas.Focus(); }
                else if (MacNativeAppearance.DeferFullscreenCommand(this, FullscreenCommand.Exit))
                { e.Handled = true; return; }
                else if (WindowState == WindowState.FullScreen) ToggleFullscreen();
                else if (chromeHidden) { chromeHidden = false; ApplyChrome(); }
                else return;
            }
            else if (key == Key.F1) TogglePanel("help");
            else if (ctrl && (key == Key.Left || key == Key.Right || key == Key.Up || key == Key.Down))
                canvas.Pan(key == Key.Left ? 60 : key == Key.Right ? -60 : 0, key == Key.Up ? 60 : key == Key.Down ? -60 : 0);
            else if (ctrl || command) return;
            else if (key == Key.Left || key == Key.PageUp) Navigate(-1);
            else if (key == Key.Right || key == Key.PageDown || (key == Key.Space && canvas.IsFocused)) Navigate(shift ? -1 : 1);
            else if (key == Key.Home) Navigate(Int32.MinValue);
            else if (key == Key.End) Navigate(Int32.MaxValue);
            else if (key == Key.Add || key == Key.OemPlus) canvas.Zoom(1.18);
            else if (key == Key.Subtract || key == Key.OemMinus) canvas.Zoom(1 / 1.18);
            else if (key == Key.F) canvas.Fit();
            else if (key == Key.D0 || key == Key.NumPad0) canvas.ActualSize();
            else if (key == Key.R) Rotate(shift ? -1 : 1);
            else if (key == Key.I) TogglePanel("info");
            else if (key == Key.D) SetThemeMode(ActualThemeVariant == ThemeVariant.Dark ? DesktopThemeMode.Light : DesktopThemeMode.Dark, true);
            else if (key == Key.P) SetDisplayMode(!canvas.PixelMode);
            else if (key == Key.K) SetPreserveZoom(!preserveZoom);
            else if (key == Key.B) canvas.ToggleCheckerboard();
            else if (key == Key.T) ToggleChrome();
            else return;
            e.Handled = true;
        }
    }
}
