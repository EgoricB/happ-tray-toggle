#import "TrayIcon.h"
#import <dispatch/dispatch.h>
#import <math.h>

static void HTDrawRing(NSRect rect, CGFloat inner, CGFloat outer, CGFloat alpha) {
    if (inner >= outer) return;
    [[NSColor colorWithSRGBRed:30 / 255.0 green:213 / 255.0 blue:91 / 255.0 alpha:alpha] set];
    CGFloat radius = inner > 0 ? (inner + outer) / 2 : outer;
    NSRect oval = NSMakeRect(NSMidX(rect) - radius, NSMidY(rect) - radius, 2 * radius, 2 * radius);
    NSBezierPath *path = [NSBezierPath bezierPathWithOvalInRect:oval];
    if (inner > 0) {
        path.lineWidth = outer - inner;
        [path stroke];
    } else {
        [path fill];
    }
}

static NSImage *HTMakeIcon(BOOL connected, NSInteger frame) {
    // AppKit runs the vector drawing handler at each display's backing scale.
    NSImage *image = [NSImage imageWithSize:NSMakeSize(20, 20) flipped:NO
                             drawingHandler:^BOOL(NSRect rect) {
        CGFloat size = MIN(NSWidth(rect), NSHeight(rect));
        CGFloat radius = size * .413;
        if (frame > 0) {
            CGFloat t = (frame - 1) / 12.0;
            CGFloat release = MAX(0.0, (frame - 3) / 10.0);
            radius *= frame == 1 ? .82 : .69 + .31 * release * release * (3 - 2 * release);
            CGFloat outer = size * (.33 + .17 * (1 - pow(1 - t, 3)));
            CGFloat inner = MAX(radius, outer - size * .052);
            HTDrawRing(rect, inner, outer, nearbyint(220 * (1 - t)) / 255.0);
        }
        HTDrawRing(rect, connected ? 0 : radius * (.272 / .413), radius, 1);
        return YES;
    }];
    image.template = NO;
    return image;
}

NSImage *HTTrayIcon(BOOL connected, NSInteger frame) {
    static NSImage *icons[2][13];
    static dispatch_once_t once;
    dispatch_once(&once, ^{
        for (NSInteger i = 0; i <= 12; ++i) {
            icons[0][i] = HTMakeIcon(NO, i);
            icons[1][i] = HTMakeIcon(YES, i);
        }
    });
    return icons[connected ? 1 : 0][frame >= 0 && frame <= 12 ? frame : 0];
}
