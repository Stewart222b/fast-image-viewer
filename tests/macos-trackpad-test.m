#import <AppKit/AppKit.h>
#import <math.h>
#import <stdlib.h>

extern int FIVHandleTrackpadScrollEvent(void *windowHandle, NSEvent *event,
    int (*callback)(double, double, double, double));
extern void *FIVInstallTrackpadScroll(void *windowHandle,
    int (*callback)(double, double, double, double));
extern void FIVRemoveTrackpadScroll(void *token);

@interface FIVScrollTestEvent : NSEvent
@property(nonatomic) NSPoint testLocation;
@property(nonatomic) CGFloat testDeltaX;
@property(nonatomic) CGFloat testDeltaY;
@property(nonatomic) BOOL testPrecise;
@property(nonatomic) NSEventPhase testMomentumPhase;
@property(nonatomic, weak) NSWindow *testWindow;
@end

@interface FIVFlippedTestView : NSView
@end

@implementation FIVFlippedTestView
- (BOOL)isFlipped { return YES; }
@end

@implementation FIVScrollTestEvent
- (NSPoint)locationInWindow { return _testLocation; }
- (CGFloat)scrollingDeltaX { return _testDeltaX; }
- (CGFloat)scrollingDeltaY { return _testDeltaY; }
- (BOOL)hasPreciseScrollingDeltas { return _testPrecise; }
- (NSEventPhase)momentumPhase { return _testMomentumPhase; }
- (NSInteger)windowNumber { return _testWindow.windowNumber; }
- (NSWindow *)window { return _testWindow; }
- (NSEventType)type { return NSEventTypeScrollWheel; }
@end

static int callbacks;
static int consumeEvent = 1;
static double receivedX, receivedY, receivedDeltaX, receivedDeltaY;

static int Capture(double x, double y, double dx, double dy)
{
    callbacks++;
    receivedX = x;
    receivedY = y;
    receivedDeltaX = dx;
    receivedDeltaY = dy;
    return consumeEvent;
}

static void Require(BOOL condition, NSString *message)
{
    if (!condition) {
        fprintf(stderr, "FAIL: %s\n", message.UTF8String);
        exit(1);
    }
}

static FIVScrollTestEvent *Event(NSWindow *window, NSPoint point, CGFloat dx, CGFloat dy, BOOL precise)
{
    FIVScrollTestEvent *event = [[FIVScrollTestEvent alloc] init];
    event.testWindow = window;
    event.testLocation = point;
    event.testDeltaX = dx;
    event.testDeltaY = dy;
    event.testPrecise = precise;
    return event;
}

int main(void)
{
    setbuf(stdout, NULL);
    @autoreleasepool {
        [NSApplication sharedApplication];
        NSWindow *window = [[NSWindow alloc] initWithContentRect:NSMakeRect(100, 120, 500, 400)
            styleMask:NSWindowStyleMaskTitled backing:NSBackingStoreBuffered defer:NO];
        window.releasedWhenClosed = NO;
        [window makeKeyAndOrderFront:nil];
        NSView *content = [[NSView alloc] initWithFrame:NSMakeRect(0, 0, 500, 400)];
        content.wantsLayer = YES;
        window.contentView = content;

        FIVScrollTestEvent *precise = Event(window, NSMakePoint(35, 60), 0.375, -1.625, YES);
        callbacks = 0;
        Require(FIVHandleTrackpadScrollEvent((__bridge void *)window, precise, Capture) == 1,
            @"precise scroll must be consumed when callback accepts it");
        Require(callbacks == 1, @"precise scroll callback count");
        Require(fabs(receivedX - 35) < .001 && fabs(receivedY - 340) < .001,
            @"unflipped content coordinates must be converted to top-left origin");
        Require(fabs(receivedDeltaX - .375) < .001 && fabs(receivedDeltaY + 1.625) < .001,
            @"fractional scroll deltas and natural direction must be preserved");
        puts("PASS: precise fractional pan and top-left coordinates");

        precise.testMomentumPhase = NSEventPhaseChanged;
        precise.testDeltaX = .0625;
        precise.testDeltaY = -.125;
        Require(FIVHandleTrackpadScrollEvent((__bridge void *)window, precise, Capture) == 1 &&
            fabs(receivedDeltaX - .0625) < .0001 && fabs(receivedDeltaY + .125) < .0001,
            @"small inertial deltas must continue panning without rounding or wheel conversion");
        puts("PASS: fractional momentum scrolling");

        content = [[FIVFlippedTestView alloc] initWithFrame:NSMakeRect(0, 0, 500, 400)];
        content.wantsLayer = YES;
        window.contentView = content;
        FIVScrollTestEvent *flipped = Event(window, NSMakePoint(35, 60), -0.25, 2.5, YES);
        Require(FIVHandleTrackpadScrollEvent((__bridge void *)window, flipped, Capture) == 1,
            @"flipped content precise scroll consumption");
        Require(fabs(receivedX - 35) < .001 && fabs(receivedY - 340) < .001,
            @"flipped view coordinates must resolve to the same top-left physical point");
        puts("PASS: flipped content coordinates");

        int before = callbacks;
        FIVScrollTestEvent *ordinary = Event(window, NSZeroPoint, 1, -1, NO);
        Require(FIVHandleTrackpadScrollEvent((__bridge void *)window, ordinary, Capture) == 0 && callbacks == before,
            @"ordinary mouse wheel must pass through untouched");
        NSWindow *otherWindow = [[NSWindow alloc] initWithContentRect:NSMakeRect(0, 0, 100, 100)
            styleMask:NSWindowStyleMaskTitled backing:NSBackingStoreBuffered defer:NO];
        otherWindow.releasedWhenClosed = NO;
        [otherWindow orderFront:nil];
        FIVScrollTestEvent *other = Event(otherWindow, NSZeroPoint, 1, -1, YES);
        Require(FIVHandleTrackpadScrollEvent((__bridge void *)window, other, Capture) == 0 && callbacks == before,
            @"events from another window must pass through untouched");
        consumeEvent = 0;
        Require(FIVHandleTrackpadScrollEvent((__bridge void *)window, precise, Capture) == 0,
            @"callback rejection must leave the event unhandled");
        consumeEvent = 1;
        puts("PASS: mouse wheel, foreign window, and rejected events pass through");

        callbacks = 0;
        void *token = FIVInstallTrackpadScroll((__bridge void *)window, Capture);
        Require(token != NULL, @"could not install local trackpad monitor");
        [window makeKeyAndOrderFront:nil];
        [NSApp sendEvent:precise];
        Require(callbacks == 1, @"installed local monitor must receive and consume precise scroll");
        FIVRemoveTrackpadScroll(token);
        [NSApp sendEvent:precise];
        Require(callbacks == 1, @"removed monitor must not call managed callback");
        Require(FIVInstallTrackpadScroll(NULL, Capture) == NULL, @"null NSWindow must be rejected");
        FIVRemoveTrackpadScroll(NULL);
        puts("PASS: monitor removal and null handles");

        [window close];
        [otherWindow close];
    }
    return 0;
}
