#import <AppKit/AppKit.h>
#import <CoreFoundation/CoreFoundation.h>

typedef int (*FIVTrackpadScrollCallback)(double x, double y, double dx, double dy);

@interface FIVTrackpadMonitor : NSObject
@property(nonatomic, strong) id eventMonitor;
@end

@implementation FIVTrackpadMonitor
@end

__attribute__((visibility("default"))) int FIVHandleTrackpadScrollEvent(
    void *windowHandle, NSEvent *event, FIVTrackpadScrollCallback callback);

static int FIVRouteTrackpadScroll(void *windowHandle, NSEvent *event,
    FIVTrackpadScrollCallback callback)
{
    if (windowHandle == NULL || event == nil || callback == NULL || event.type != NSEventTypeScrollWheel)
        return 0;

    NSWindow *window = (__bridge NSWindow *)windowHandle;
    if (![window isKindOfClass:NSWindow.class] || event.window != window ||
        !event.hasPreciseScrollingDeltas)
        return 0;

    NSView *content = window.contentView;
    if (content == nil)
        return 0;

    // NSEvent coordinates are in the window's bottom-left coordinate space.
    // Convert through the current content view (which may be the glass wrapper),
    // then normalize to Avalonia's top-left logical coordinate space.
    NSPoint point = [content convertPoint:event.locationInWindow fromView:nil];
    NSRect bounds = content.bounds;
    double x = point.x - NSMinX(bounds);
    double y = content.isFlipped ? point.y - NSMinY(bounds) : NSMaxY(bounds) - point.y;

    // Keep AppKit's fractional, natural-direction scrolling deltas intact.
    // Momentum events flow through the same path for native inertial movement.
    return callback(x, y, event.scrollingDeltaX, event.scrollingDeltaY) != 0 ? 1 : 0;
}

__attribute__((visibility("default"))) void *FIVInstallTrackpadScroll(
    void *windowHandle, FIVTrackpadScrollCallback callback)
{
    @autoreleasepool {
        if (![NSThread isMainThread] || windowHandle == NULL || callback == NULL)
            return NULL;

        NSWindow *window = (__bridge NSWindow *)windowHandle;
        if (![window isKindOfClass:NSWindow.class])
            return NULL;

        __weak NSWindow *weakWindow = window;
        FIVTrackpadMonitor *monitor = [[FIVTrackpadMonitor alloc] init];
        monitor.eventMonitor = [NSEvent addLocalMonitorForEventsMatchingMask:NSEventMaskScrollWheel
            handler:^NSEvent *(NSEvent *event) {
                NSWindow *target = weakWindow;
                if (target == nil || event.window != target)
                    return event;
                return FIVHandleTrackpadScrollEvent((__bridge void *)target, event, callback)
                    ? nil : event;
            }];
        if (monitor.eventMonitor == nil)
            return NULL;
        return (void *)CFBridgingRetain(monitor);
    }
}

__attribute__((visibility("default"))) void FIVRemoveTrackpadScroll(void *token)
{
    @autoreleasepool {
        if (![NSThread isMainThread] || token == NULL)
            return;
        FIVTrackpadMonitor *monitor = (__bridge_transfer FIVTrackpadMonitor *)token;
        if (monitor.eventMonitor != nil) {
            [NSEvent removeMonitor:monitor.eventMonitor];
            monitor.eventMonitor = nil;
        }
    }
}

// Keep a direct production-routing seam for the AppKit harness so the input
// classification and coordinate conversion remain testable without hardware.
__attribute__((visibility("default"))) int FIVHandleTrackpadScrollEvent(
    void *windowHandle, NSEvent *event, FIVTrackpadScrollCallback callback)
{
    return FIVRouteTrackpadScroll(windowHandle, event, callback);
}
