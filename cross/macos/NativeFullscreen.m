#import <AppKit/AppKit.h>
#import <objc/runtime.h>

// In fullscreen AppKit moves the system buttons into a separate, auto-hiding
// window. Keep a second set of standard AppKit buttons on our own toolbar.
// Leave the window's delegate and its normal title bar under Avalonia's control.
static char FIVFullscreenKey;
typedef NS_ENUM(NSInteger, FIVAction) {
    FIVNone, FIVReverse, FIVMinimize, FIVClose
};
enum { FIVCommandToggle = 0, FIVCommandExit = 1, FIVCommandClose = 2 };

@interface FIVFullscreen : NSObject
@property (weak) NSWindow *window;
@property (strong) NSView *controls;
@property (weak) NSToolbar *hiddenSpacer;
@property BOOL visible;
@property BOOL fullscreen;
@property BOOL transitioning;
@property FIVAction pending;
@end

@implementation FIVFullscreen
- (instancetype)initWithWindow:(NSWindow *)window
{
    self = [super init];
    if (!self) return nil;
    _window = window;
    _fullscreen = (window.styleMask & NSWindowStyleMaskFullScreen) != 0;
    NSNotificationCenter *center = NSNotificationCenter.defaultCenter;
    [center addObserver:self selector:@selector(begin:) name:NSWindowWillEnterFullScreenNotification object:window];
    [center addObserver:self selector:@selector(begin:) name:NSWindowWillExitFullScreenNotification object:window];
    [center addObserver:self selector:@selector(finish:) name:NSWindowDidEnterFullScreenNotification object:window];
    [center addObserver:self selector:@selector(finish:) name:NSWindowDidExitFullScreenNotification object:window];
    return self;
}

- (void)updateControls
{
    if (!_fullscreen || _transitioning || !_visible) {
        [_controls removeFromSuperview];
        _controls = nil;
        return;
    }
    NSView *content = self.window.contentView;
    if (_controls || !content) return;
    CGFloat y = content.isFlipped ? 0 : NSHeight(content.bounds) - 40;
    _controls = [[NSView alloc] initWithFrame:NSMakeRect(0, y, 88, 40)];
    _controls.identifier = @"FastImageViewer.FullscreenControls";
    _controls.autoresizingMask = NSViewMaxXMargin | (content.isFlipped ? NSViewMaxYMargin : NSViewMinYMargin);
    _controls.wantsLayer = YES;
    NSWindowStyleMask style = NSWindowStyleMaskTitled | NSWindowStyleMaskClosable |
        NSWindowStyleMaskMiniaturizable | NSWindowStyleMaskResizable;
    NSWindowButton kinds[] = { NSWindowCloseButton, NSWindowMiniaturizeButton, NSWindowZoomButton };
    NSArray *titles = @[@"关闭窗口", @"最小化窗口", @"退出全屏"];
    for (NSInteger i = 0; i < 3; i++) {
        NSButton *button = [NSWindow standardWindowButton:kinds[i] forStyleMask:style];
        NSSize size = button.frame.size;
        // Use the spacing of this SDK's actual window widgets.
        CGFloat center = 19 + i * (size.width >= 14 ? 23 : 20);
        [button setFrameOrigin:NSMakePoint(center - size.width / 2, 20 - size.height / 2)];
        [_controls addSubview:button];
        button.tag = kinds[i];
        button.target = self;
        button.action = @selector(pressed:);
        button.toolTip = titles[i];
        [button setAccessibilityLabel:titles[i]];
    }
    [content addSubview:_controls positioned:NSWindowAbove relativeTo:nil];
}

- (BOOL)deferClose
{
    if (!_transitioning && !_fullscreen) return NO;
    if (_pending != FIVClose) {
        _pending = FIVClose;
        if (!_transitioning) [self.window toggleFullScreen:nil];
    }
    return YES;
}

- (void)pressed:(NSButton *)sender
{
    if (_transitioning || !_fullscreen) return;
    if (sender.tag == NSWindowCloseButton) {
        [self deferClose];
        return;
    }
    // Miniaturizing a fullscreen Space has no effect. Exit first.
    if (sender.tag == NSWindowMiniaturizeButton) _pending = FIVMinimize;
    [self.window toggleFullScreen:nil];
}

- (void)begin:(NSNotification *)note
{
    _transitioning = YES;
    _fullscreen = [note.name isEqualToString:NSWindowWillEnterFullScreenNotification];
    // AppKit floats the otherwise empty unified toolbar over our first 40 pt.
    // Hide only our normal-window spacer before AppKit builds that overlay.
    NSToolbar *toolbar = self.window.toolbar;
    if (_fullscreen && toolbar.visible &&
        [toolbar.identifier isEqualToString:@"FastImageViewer.NativeChrome"]) {
        _hiddenSpacer = toolbar;
        toolbar.visible = NO;
    }
    [self updateControls];
}

- (void)finish:(NSNotification *)note
{
    _fullscreen = [note.name isEqualToString:NSWindowDidEnterFullScreenNotification];
    if (!_fullscreen && _hiddenSpacer) {
        if (self.window.toolbar == _hiddenSpacer) _hiddenSpacer.visible = YES;
        _hiddenSpacer = nil;
    }
    _transitioning = NO;
    [self updateControls];
    FIVAction action = _pending;
    _pending = FIVNone;
    if (action == FIVNone) return;

    // Wait until AppKit and Avalonia have both processed the notification.
    dispatch_async(dispatch_get_main_queue(), ^{
        NSWindow *window = self.window;
        // A close requested during entry needs one more transition. Resume it
        // through the normal window delegate only after the exit completes.
        if (action == FIVClose) {
            if (![self deferClose]) [window performClose:nil];
            return;
        }
        if (!window || self.transitioning) return;
        if (action == FIVReverse) [window toggleFullScreen:nil];
        else if (action == FIVMinimize) [window performMiniaturize:nil];
    });
}
@end

__attribute__((visibility("default"))) int FIVSetToolbarVisible(void *handle, int visible)
{
    NSWindow *window = (__bridge NSWindow *)handle;
    if (![window isKindOfClass:NSWindow.class]) return 0;
    FIVFullscreen *state = objc_getAssociatedObject(window, &FIVFullscreenKey);
    if (!state) {
        state = [[FIVFullscreen alloc] initWithWindow:window];
        objc_setAssociatedObject(window, &FIVFullscreenKey, state, OBJC_ASSOCIATION_RETAIN_NONATOMIC);
    }
    state.visible = visible != 0;
    [state updateControls];
    return 1;
}

__attribute__((visibility("default"))) int FIVDeferFullscreenCommand(void *handle, int command)
{
    if (!handle) return 0;
    FIVFullscreen *state = objc_getAssociatedObject((__bridge id)handle, &FIVFullscreenKey);
    if (command == FIVCommandClose) return [state deferClose];
    if (!state.transitioning) return 0;
    // F11 toggles the requested state. Escape always means exit, even when
    // held down or pressed before the native green-button animation completes.
    if (state.pending == FIVNone || state.pending == FIVReverse) {
        BOOL reverse = command == FIVCommandExit ? state.fullscreen : state.pending == FIVNone;
        state.pending = reverse ? FIVReverse : FIVNone;
    }
    return 1;
}
