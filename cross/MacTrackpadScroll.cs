using System;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Platform;

namespace FastImageViewer.Desktop;

/// <summary>Routes native precise scroll deltas to the image canvas only.</summary>
internal sealed class MacTrackpadScroll : IDisposable
{
    private const string LibraryName = "libFastImageViewerNative.dylib";
    private static readonly object LoadLock = new();
    private static IntPtr _library;
    private static InstallDelegate _install;
    private static RemoveDelegate _remove;

    private readonly Window _window;
    private readonly ImageCanvas _canvas;
    private readonly ScrollCallback _callback;
    private readonly IntPtr _token;
    private bool _disposed;

    private MacTrackpadScroll(Window window, ImageCanvas canvas, IntPtr handle)
    {
        _window = window;
        _canvas = canvas;
        _callback = HandleScroll;
        _token = _install(handle, _callback);
    }

    public static MacTrackpadScroll Attach(Window window, ImageCanvas canvas)
    {
        if (!OperatingSystem.IsMacOS() || window is null || canvas is null || !Dispatcher.UIThread.CheckAccess())
            return null;
        try
        {
            IPlatformHandle platformHandle = window.TryGetPlatformHandle();
            if (platformHandle is null || platformHandle.Handle == IntPtr.Zero ||
                !string.Equals(platformHandle.HandleDescriptor, "NSWindow", StringComparison.Ordinal) || !TryLoad())
                return null;
            var result = new MacTrackpadScroll(window, canvas, platformHandle.Handle);
            return result._token == IntPtr.Zero ? null : result;
        }
        catch { return null; }
    }

    private int HandleScroll(double x, double y, double deltaX, double deltaY)
    {
        if (_disposed || !Dispatcher.UIThread.CheckAccess()) return 0;
        try { return TrackpadScrollRouter.TryPan(_window, _canvas, x, y, deltaX, deltaY) ? 1 : 0; }
        catch { return 0; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { if (_token != IntPtr.Zero) _remove(_token); }
        catch { }
        GC.KeepAlive(_callback);
    }

    private static bool TryLoad()
    {
        if (_library != IntPtr.Zero) return _install != null && _remove != null;
        lock (LoadLock)
        {
            if (_library != IntPtr.Zero) return _install != null && _remove != null;
            try
            {
                string runtime = Path.Combine(AppContext.BaseDirectory, LibraryName);
                string resources = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", LibraryName));
                if (!NativeLibrary.TryLoad(runtime, out _library) && !NativeLibrary.TryLoad(resources, out _library)) return false;
                if (!NativeLibrary.TryGetExport(_library, "FIVInstallTrackpadScroll", out var install) ||
                    !NativeLibrary.TryGetExport(_library, "FIVRemoveTrackpadScroll", out var remove))
                {
                    NativeLibrary.Free(_library);
                    _library = IntPtr.Zero;
                    return false;
                }
                _install = Marshal.GetDelegateForFunctionPointer<InstallDelegate>(install);
                _remove = Marshal.GetDelegateForFunctionPointer<RemoveDelegate>(remove);
                return true;
            }
            catch { return false; }
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ScrollCallback(double x, double y, double deltaX, double deltaY);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr InstallDelegate(IntPtr window, ScrollCallback callback);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RemoveDelegate(IntPtr token);
}

internal static class TrackpadScrollRouter
{
    internal static bool TryPan(Window window, ImageCanvas canvas, double x, double y, double deltaX, double deltaY)
    {
        if (window is null || canvas is null || !canvas.HasImage ||
            !IsFinite(x) || !IsFinite(y) || !IsFinite(deltaX) || !IsFinite(deltaY) ||
            (deltaX == 0 && deltaY == 0) || canvas.ContextMenu?.IsOpen == true)
            return false;

        Control hit = window.InputHitTest(new Point(x, y)) as Control;
        if (!ReferenceEquals(hit, canvas)) return false;
        canvas.ProcessTrackpadPan(deltaX, deltaY);
        return true;
    }

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
