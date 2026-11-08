#import <AppKit/AppKit.h>
#import <objc/runtime.h>
#import <QuartzCore/QuartzCore.h>

// Liquid Glass needs the macOS 26 SDK headers. Compiling against an older SDK
// must still produce a usable bridge, so the feature degrades to a no-op there
// instead of failing the whole bundle build.
#if __has_include(<AppKit/NSGlassEffectView.h>)
#define FIV_HAS_LIQUID_GLASS 1
#endif

// Kept as a C ABI so the managed side can load this library without a binding
// generator. The window retains its content view, and the glass view retains
// Avalonia's complete native view hierarchy.
static char FIVGlassHostKey;

// An empty unified compact toolbar lets AppKit provide a taller titlebar and
// naturally insets its standard traffic lights without moving or redrawing them.
static void FIVApplyNativeChrome(NSWindow *window)
{
    if (@available(macOS 11.0, *)) {
        // Keep any toolbar supplied by the host application intact.
        if (window.toolbar != nil)
            return;

        window.toolbarStyle = NSWindowToolbarStyleUnifiedCompact;
        NSToolbar *toolbar = [[NSToolbar alloc] initWithIdentifier:@"FastImageViewer.NativeChrome"];
        toolbar.allowsUserCustomization = NO;
        toolbar.autosavesConfiguration = NO;
        window.toolbar = toolbar;
    }
}

// Avalonia renders through a CAMetalLayer. The layer is opaque by default even
// when the window is not, so the glass surface underneath never gets sampled.
static void FIVMakeLayersTransparent(CALayer *layer, int depth)
{
    if (layer == nil || depth > 12)
        return;
    if ([layer isKindOfClass:[CAMetalLayer class]] || !layer.opaque) {
        layer.opaque = NO;
        layer.backgroundColor = NULL;
    }
    for (CALayer *sub in layer.sublayers)
        FIVMakeLayersTransparent(sub, depth + 1);
}

__attribute__((visibility("default"))) int FIVApplyLiquidGlass(void *windowHandle)
{
    @autoreleasepool {
        if (windowHandle == NULL)
            return 0;
        NSWindow *window = (__bridge NSWindow *)windowHandle;
        if (![window isKindOfClass:NSWindow.class])
            return 0;

        FIVApplyNativeChrome(window);

#ifdef FIV_HAS_LIQUID_GLASS
        if (@available(macOS 26.0, *)) {
            if (NSWorkspace.sharedWorkspace.accessibilityDisplayShouldReduceTransparency)
                return 0;

            if (objc_getAssociatedObject(window, &FIVGlassHostKey) != nil)
                return 1;

            NSView *content = window.contentView;
            if (content == nil)
                return 0;

            // Re-parenting the content view resets the window's first responder,
            // which would send keyboard input nowhere until the next click. Keep
            // the current responder and restore it after the hierarchy moves.
            NSResponder *responder = window.firstResponder;

            // A glass surface only samples what is behind the window when the
            // window itself is not opaque. Avalonia keeps the NSWindow opaque on
            // macOS even after TransparencyLevelHint is set, so clear it here.
            window.opaque = NO;
            window.backgroundColor = NSColor.clearColor;

            NSGlassEffectView *glass = [[NSGlassEffectView alloc] initWithFrame:content.frame];
            glass.style = NSGlassEffectViewStyleRegular;
            // AppKit defaults this inner surface to an 8pt corner; keep the
            // toolbar edge square so it aligns with the bottom edge treatment.
            glass.cornerRadius = 0;
            // A glass view only composites (and samples the window backdrop) once
            // it is layer backed; without this AppKit keeps it as a plain
            // drawRect view that never produces the blur.
            glass.wantsLayer = YES;
            glass.contentView = content;
            glass.autoresizingMask = NSViewWidthSizable | NSViewHeightSizable;
            content.autoresizingMask |= NSViewWidthSizable | NSViewHeightSizable;

            // NSWindow owns the wrapper; its contentView strongly retains the
            // existing Avalonia StandardContainer and its child view.
            objc_setAssociatedObject(window, &FIVGlassHostKey, glass, OBJC_ASSOCIATION_RETAIN_NONATOMIC);
            window.contentView = glass;
            // Avalonia builds its Metal layer lazily on the first frame, so the
            // layer pass has to run again once the surface exists.
            FIVMakeLayersTransparent(window.contentView.layer, 0);
            dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(1 * NSEC_PER_SEC)), dispatch_get_main_queue(), ^{
                FIVMakeLayersTransparent(window.contentView.layer, 0);
            });

            if (responder != nil && responder != window.firstResponder)
                [window makeFirstResponder:responder];
            return 1;
        }
#else
        (void)windowHandle;
#endif
        return 0;
    }
}

// appearance: 0 follows system, 1 light, 2 dark.
__attribute__((visibility("default"))) int FIVSetWindowAppearance(void *windowHandle, int appearance)
{
    @autoreleasepool {
        if (windowHandle == NULL)
            return 0;
        NSWindow *window = (__bridge NSWindow *)windowHandle;
        if (![window isKindOfClass:NSWindow.class])
            return 0;

        switch (appearance) {
            case 0: window.appearance = nil; break;
            case 1: window.appearance = [NSAppearance appearanceNamed:NSAppearanceNameAqua]; break;
            case 2: window.appearance = [NSAppearance appearanceNamed:NSAppearanceNameDarkAqua]; break;
            default: return 0;
        }
        return 1;
    }
}
