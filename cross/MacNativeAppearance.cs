using System;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;

namespace FastImageViewer.Desktop;

// Must match the AppKit bridge's FIVDeferFullscreenCommand values.
internal enum FullscreenCommand { Toggle = 0, Exit = 1, Close = 2 }

/// <summary>Optional macOS AppKit appearance features. All entry points safely
/// become no-ops when the native bridge is unavailable.</summary>
public static class MacNativeAppearance
{
    private const string LibraryName = "libFastImageViewerNative.dylib";
    private static readonly object LoadLock = new();
    private static IntPtr _library;
    private static ApplyGlassDelegate _applyGlass;
    private static SetAppearanceDelegate _setAppearance;
    private static WindowCommandDelegate _setToolbarVisible;
    private static WindowCommandDelegate _deferFullscreen;

    /// <summary>Wraps Avalonia's native content hierarchy in NSGlassEffectView
    /// when supported and when macOS transparency reduction is disabled.</summary>
    public static bool TryApply(Window window)
    {
        if (!TryGetWindow(window, out var handle) || !TryLoad())
            return false;
        try { return _applyGlass(handle) != 0; }
        catch { return false; }
    }

    /// <summary>Sets the native window appearance; null follows the system.</summary>
    public static void SetAppearance(Window window, bool? dark)
    {
        if (!TryGetWindow(window, out var handle) || !TryLoad())
            return;
        try { _setAppearance(handle, dark.HasValue ? (dark.Value ? 2 : 1) : 0); }
        catch { }
    }

    internal static bool SetToolbarVisible(Window window, bool visible)
    {
        if (!TryGetWindow(window, out var handle) || !TryLoad() || _setToolbarVisible == null) return false;
        try { return _setToolbarVisible(handle, visible ? 1 : 0) != 0; }
        catch { return false; }
    }

    // AppKit cannot reverse the animation mid-flight. Its completion
    // notification will perform the final requested action instead.
    internal static bool DeferFullscreenCommand(Window window, FullscreenCommand command)
    {
        if (!TryGetWindow(window, out var handle) || !TryLoad() || _deferFullscreen == null) return false;
        try { return _deferFullscreen(handle, (int)command) != 0; }
        catch { return false; }
    }

    private static bool TryGetWindow(Window window, out IntPtr handle)
    {
        handle = IntPtr.Zero;
        if (window is null || !OperatingSystem.IsMacOS())
            return false;
        try
        {
            IPlatformHandle platformHandle = window.TryGetPlatformHandle();
            if (platformHandle is null || !string.Equals(platformHandle.HandleDescriptor, "NSWindow", StringComparison.Ordinal))
                return false;
            handle = platformHandle.Handle;
            return handle != IntPtr.Zero;
        }
        catch { return false; }
    }

    private static bool TryLoad()
    {
        if (_library != IntPtr.Zero)
            return true;
        lock (LoadLock)
        {
            if (_library != IntPtr.Zero)
                return true;
            foreach (string candidate in GetLibraryCandidates())
            {
                if (!NativeLibrary.TryLoad(candidate, out _library))
                    continue;
                if (NativeLibrary.TryGetExport(_library, "FIVApplyLiquidGlass", out var apply) &&
                    NativeLibrary.TryGetExport(_library, "FIVSetWindowAppearance", out var appearance))
                {
                    _applyGlass = Marshal.GetDelegateForFunctionPointer<ApplyGlassDelegate>(apply);
                    _setAppearance = Marshal.GetDelegateForFunctionPointer<SetAppearanceDelegate>(appearance);
                    if (NativeLibrary.TryGetExport(_library, "FIVSetToolbarVisible", out var visible) &&
                        NativeLibrary.TryGetExport(_library, "FIVDeferFullscreenCommand", out var defer))
                    {
                        _setToolbarVisible = Marshal.GetDelegateForFunctionPointer<WindowCommandDelegate>(visible);
                        _deferFullscreen = Marshal.GetDelegateForFunctionPointer<WindowCommandDelegate>(defer);
                    }
                    return true;
                }
                NativeLibrary.Free(_library);
                _library = IntPtr.Zero;
            }
            return false;
        }
    }

    private static string[] GetLibraryCandidates()
    {
        string baseDirectory = AppContext.BaseDirectory;
        string packagedLibrary = Path.GetFullPath(Path.Combine(baseDirectory, "..", LibraryName));
        return new[] { Path.Combine(baseDirectory, LibraryName), packagedLibrary };
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ApplyGlassDelegate(IntPtr window);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SetAppearanceDelegate(IntPtr window, int appearance);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int WindowCommandDelegate(IntPtr window, int value);
}
