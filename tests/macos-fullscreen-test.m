#import <AppKit/AppKit.h>

extern int FIVSetToolbarVisible(void *window, int visible);
extern int FIVDeferFullscreenCommand(void *window, int command);

// Exercise real AppKit controls without switching Spaces on the test runner.
@interface FIVTestWindow : NSWindow
@property NSUInteger toggles, closes, minimizes;
@end

@implementation FIVTestWindow
- (void)toggleFullScreen:(id)sender { self.toggles++; }
- (void)performClose:(id)sender { self.closes++; }
- (void)performMiniaturize:(id)sender { self.minimizes++; }
@end

static void Check(BOOL success, NSString *message)
{
    if (success) return;
    fprintf(stderr, "FAIL: %s\n", message.UTF8String);
    exit(1);
}

static void Notify(NSWindow *window, NSNotificationName name)
{
    [NSNotificationCenter.defaultCenter postNotificationName:name object:window];
    [NSRunLoop.mainRunLoop runUntilDate:[NSDate dateWithTimeIntervalSinceNow:0.02]];
}

static NSView *Controls(NSWindow *window)
{
    for (NSView *subview in window.contentView.subviews)
        if ([subview.identifier isEqualToString:@"FastImageViewer.FullscreenControls"]) return subview;
    return nil;
}

static void Enter(NSWindow *window)
{
    Notify(window, NSWindowWillEnterFullScreenNotification);
    Notify(window, NSWindowDidEnterFullScreenNotification);
}

static void Leave(NSWindow *window)
{
    Notify(window, NSWindowWillExitFullScreenNotification);
    Check(Controls(window) == nil, @"fullscreen controls survived into the normal title bar");
    Notify(window, NSWindowDidExitFullScreenNotification);
}

static void Click(NSWindow *window, NSUInteger index)
{
    NSView *controls = Controls(window);
    Check(controls.subviews.count == 3, @"expected all three traffic lights");
    NSButton *button = (NSButton *)controls.subviews[index];
    Check(button.enabled && [button sendAction:button.action to:button.target], @"inactive fullscreen button");
}

void FIVTestFullscreen(void)
{
    FIVTestWindow *window = [[FIVTestWindow alloc] initWithContentRect:NSMakeRect(0, 0, 700, 440)
        styleMask:NSWindowStyleMaskTitled | NSWindowStyleMaskClosable | NSWindowStyleMaskMiniaturizable | NSWindowStyleMaskResizable
        backing:NSBackingStoreBuffered defer:NO];
    window.releasedWhenClosed = NO;
    NSToolbar *spacer = [[NSToolbar alloc] initWithIdentifier:@"FastImageViewer.NativeChrome"];
    window.toolbar = spacer;
    spacer.visible = YES;
    void *handle = (__bridge void *)window;
    Check(!FIVSetToolbarVisible(NULL, 1) && !FIVDeferFullscreenCommand(NULL, 0), @"null handles");
    Check(FIVSetToolbarVisible(handle, 1) && !Controls(window), @"normal mode must have just the system buttons");
    Check(!FIVDeferFullscreenCommand(handle, 0), @"stable window should handle F11 directly");
    Enter(window);
    Check(!spacer.visible, @"normal toolbar covers the fullscreen buttons");
    Check(Controls(window).subviews.count == 3, @"no traffic lights in fullscreen");
    [window setContentSize:NSMakeSize(1100, 760)];
    for (NSButton *button in Controls(window).subviews) {
        NSRect rect = [button convertRect:button.bounds toView:window.contentView];
        Check(NSMinX(rect) > 0 && NSMaxX(rect) < 94, @"buttons overlap the open button");
        Check(fabs(NSMidY(rect) - (NSHeight(window.contentView.bounds) - 20)) < 0.5, @"lost the top inset on resize");
    }
    FIVSetToolbarVisible(handle, 0);
    Check(Controls(window) == nil, @"T left interactive buttons over the image");
    FIVSetToolbarVisible(handle, 1);
    Click(window, 2);
    Check(window.toggles == 1, @"green button failed to exit");
    Leave(window);
    Check(window.toolbar == spacer && spacer.visible, @"normal titlebar spacer was not restored");
    Enter(window);
    Click(window, 1);
    Check(window.toggles == 2 && !window.minimizes, @"yellow must leave fullscreen first");
    Leave(window);
    Check(window.minimizes == 1, @"yellow did not minimize");
    Enter(window);
    Click(window, 0);
    Leave(window);
    Check(window.closes == 1, @"red did not use the window close action");
    NSUInteger toggles = window.toggles;
    Notify(window, NSWindowWillEnterFullScreenNotification);
    Check(FIVDeferFullscreenCommand(handle, 1) && FIVDeferFullscreenCommand(handle, 1), @"lost early Escape");
    Notify(window, NSWindowDidEnterFullScreenNotification);
    Check(window.toggles == toggles + 1, @"repeated Escape should only exit once");
    Notify(window, NSWindowWillExitFullScreenNotification);
    Check(FIVDeferFullscreenCommand(handle, 0) && FIVDeferFullscreenCommand(handle, 0), @"lost F11 during exit");
    Notify(window, NSWindowDidExitFullScreenNotification);
    Check(window.toggles == toggles + 1, @"two toggles should cancel");
    // Command 2 is the resident controller's close request (including Cmd+W).
    Check(!FIVDeferFullscreenCommand(handle, 2), @"normal close must hide immediately");
    Enter(window);
    Check(FIVDeferFullscreenCommand(handle, 2), @"fullscreen close did not start an exit");
    Check(window.toggles == toggles + 2 && window.closes == 1, @"closed while still fullscreen");
    Leave(window);
    Check(window.closes == 2, @"did not resume close after leaving fullscreen");
    Notify(window, NSWindowWillEnterFullScreenNotification);
    Check(FIVDeferFullscreenCommand(handle, 2), @"Cmd+W was lost during entry");
    Notify(window, NSWindowDidEnterFullScreenNotification);
    Check(window.toggles == toggles + 3 && window.closes == 2, @"entry must finish before exiting");
    Notify(window, NSWindowWillExitFullScreenNotification);
    Check(FIVDeferFullscreenCommand(handle, 2), @"repeated close bypassed the pending exit");
    Notify(window, NSWindowDidExitFullScreenNotification);
    Check(window.closes == 3, @"expected a single close after exit");
    spacer.visible = NO;
    Enter(window);
    Leave(window);
    Check(!spacer.visible, @"a previously hidden toolbar was made visible");
    spacer.visible = YES;
    NSToolbar *custom = [[NSToolbar alloc] initWithIdentifier:@"custom"];
    window.toolbar = custom;
    custom.visible = YES;
    Enter(window);
    Check(custom.visible, @"changed a host-provided toolbar");
    Leave(window);
    [window close];
    puts("PASS: fullscreen traffic lights, toolbar visibility, resize and rapid transitions.");
}
