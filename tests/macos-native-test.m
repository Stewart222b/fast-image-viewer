#import <AppKit/AppKit.h>
#import <math.h>

extern int FIVApplyLiquidGlass(void *windowHandle);
extern int FIVSetWindowAppearance(void *windowHandle, int appearance);
extern void FIVTestFullscreen(void);

@interface FIVKeyView : NSView
@property(nonatomic) NSUInteger keyDownCount;
@end

@implementation FIVKeyView
- (BOOL)acceptsFirstResponder { return YES; }
- (void)keyDown:(NSEvent *)event
{
    self.keyDownCount++;
}
@end

static void Require(BOOL condition, NSString *message)
{
    if (!condition) {
        fprintf(stderr, "FAIL: %s\n", message.UTF8String);
        exit(1);
    }
}

static void SendKey(NSWindow *window)
{
    NSEvent *event = [NSEvent keyEventWithType:NSEventTypeKeyDown
                                     location:NSZeroPoint
                                modifierFlags:0
                                    timestamp:0
                                 windowNumber:window.windowNumber
                                      context:nil
                                   characters:@"d"
                  charactersIgnoringModifiers:@"d"
                                    isARepeat:NO
                                      keyCode:2];
    [window sendEvent:event];
}

static NSRect TrafficLightRect(NSWindow *window, NSWindowButton button)
{
    NSButton *view = [window standardWindowButton:button];
    return view.frame;
}

static CGFloat TitlebarHeight(NSWindow *window)
{
    return NSHeight(window.frame) - NSHeight([window contentRectForFrameRect:window.frame]);
}

static void RequireInsetGeometry(NSWindow *window, NSString *stage)
{
    NSRect close = TrafficLightRect(window, NSWindowCloseButton);
    NSRect minimize = TrafficLightRect(window, NSWindowMiniaturizeButton);
    NSRect zoom = TrafficLightRect(window, NSWindowZoomButton);
    CGFloat titlebarHeight = TitlebarHeight(window);
    CGFloat leftInset = NSMidX(close);
    NSView *buttonGroup = [window standardWindowButton:NSWindowCloseButton].superview;
    CGFloat topInset = buttonGroup.isFlipped
        ? NSMidY(close) - NSMinY(buttonGroup.bounds)
        : NSMaxY(buttonGroup.bounds) - NSMidY(close);
    Require(fabs(NSWidth(close) - 14.0) < 0.1 && fabs(NSHeight(close) - 14.0) < 0.1,
            [NSString stringWithFormat:@"%@ changed native traffic-light button size", stage]);
    Require(fabs(NSMidX(minimize) - (NSMidX(close) + 23.0)) < 0.1 && fabs(NSMidX(zoom) - (NSMidX(minimize) + 23.0)) < 0.1,
            [NSString stringWithFormat:@"%@ changed native traffic-light spacing", stage]);
    Require(fabs(leftInset - 19.0) < 0.6 && topInset >= 20.0 && topInset <= 24.0,
            [NSString stringWithFormat:@"%@ traffic-light inset is outside the expected 19pt left / 20-24pt top", stage]);
    Require(fabs(titlebarHeight - 40.0) < 0.6,
            [NSString stringWithFormat:@"%@ titlebar is not 40pt", stage]);
    printf("PASS: %s titlebar %.1fpt, traffic-light center inset %.1fpt left / %.1fpt top.\n",
           stage.UTF8String, titlebarHeight, leftInset, topInset);
}

int main(void)
{
    @autoreleasepool {
        [NSApplication sharedApplication];
        FIVTestFullscreen();
        NSWindow *window = [[NSWindow alloc] initWithContentRect:NSMakeRect(0, 0, 320, 200)
                                                       styleMask:NSWindowStyleMaskTitled | NSWindowStyleMaskClosable | NSWindowStyleMaskMiniaturizable | NSWindowStyleMaskResizable
                                                         backing:NSBackingStoreBuffered
                                                           defer:NO];
        // ARC owns the window; AppKit must not release it again on close.
        window.releasedWhenClosed = NO;
        FIVKeyView *source = [[FIVKeyView alloc] initWithFrame:NSMakeRect(0, 0, 320, 200)];
        source.autoresizingMask = NSViewWidthSizable | NSViewHeightSizable;
        window.contentView = source;
        [window makeKeyAndOrderFront:nil];
        NSRect baselineClose = TrafficLightRect(window, NSWindowCloseButton);
        NSView *baselineGroup = [window standardWindowButton:NSWindowCloseButton].superview;
        CGFloat baselineTopInset = baselineGroup.isFlipped
            ? NSMidY(baselineClose) - NSMinY(baselineGroup.bounds)
            : NSMaxY(baselineGroup.bounds) - NSMidY(baselineClose);
        Require(fabs(TitlebarHeight(window) - 32.0) < 0.6 && fabs(NSMidX(baselineClose) - 16.0) < 0.6,
                @"unexpected baseline titlebar or traffic-light inset");
        printf("Baseline: titlebar %.1fpt, traffic-light center inset %.1fpt left / %.1fpt top.\n",
               TitlebarHeight(window), NSMidX(baselineClose), baselineTopInset);
        Require([window makeFirstResponder:source], @"could not assign source NSView as first responder");
        Require(window.firstResponder == source, @"first responder was not the source NSView before wrapping");
        Require(source.window == window, @"source NSView was not attached to the test window before wrapping");
        int glassEnabled = FIVApplyLiquidGlass((__bridge void *)window);
        Require(window.toolbar != nil, @"native chrome did not install a toolbar");
        [window displayIfNeeded];
        RequireInsetGeometry(window, @"native chrome");
        NSRect originalFrame = window.frame;
        [window setFrame:NSMakeRect(originalFrame.origin.x, originalFrame.origin.y,
                                    NSWidth(originalFrame) + 120.0, NSHeight(originalFrame) + 80.0)
                 display:YES];
        [window displayIfNeeded];
        RequireInsetGeometry(window, @"after resize");

        BOOL reduceTransparency = NSWorkspace.sharedWorkspace.accessibilityDisplayShouldReduceTransparency;
        if (reduceTransparency) {
            Require(glassEnabled == 0, @"glass must respect Reduce Transparency");
        }
#if __has_include(<AppKit/NSGlassEffectView.h>)
        else if (@available(macOS 26.0, *)) {
            Require(glassEnabled == 1, @"FIVApplyLiquidGlass did not install NSGlassEffectView");
            Require([window.contentView isKindOfClass:NSGlassEffectView.class], @"window contentView is not NSGlassEffectView");
            NSGlassEffectView *glass = (NSGlassEffectView *)window.contentView;
            printf("NSGlassEffectView corner radius: %.1fpt.\n", glass.cornerRadius);
            Require(fabs(glass.cornerRadius) < 0.01, @"NSGlassEffectView corner radius was not square");
            Require(glass.contentView == source, @"NSGlassEffectView does not contain the original source NSView");
            Require(source.window == window, @"source NSView lost its NSWindow after wrapping");
            Require(window.firstResponder == source, @"first responder changed after wrapping");

            printf("PASS: Liquid Glass wrapper preserved first responder.\n");
        }
#endif
        else {
            Require(glassEnabled == 0, @"missing Liquid Glass support should use normal appearance");
        }
        SendKey(window);
        Require(source.keyDownCount == 1, @"NSWindow key event did not reach the original first-responder NSView");
        printf("PASS: NSWindow key event routing.\n");

        Require(FIVSetWindowAppearance((__bridge void *)window, 2) == 1, @"could not set Dark Aqua appearance");
        Require([window.effectiveAppearance.name isEqualToString:NSAppearanceNameDarkAqua], @"effective appearance did not switch to Dark Aqua");
        Require(FIVSetWindowAppearance((__bridge void *)window, 1) == 1, @"could not set Aqua appearance");
        Require([window.effectiveAppearance.name isEqualToString:NSAppearanceNameAqua], @"effective appearance did not switch to Aqua");
        printf("PASS: native window appearance switched to Dark Aqua and Aqua.\n");

        [window orderOut:nil];
        [window close];
    }
    return 0;
}
