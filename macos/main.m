#import <Cocoa/Cocoa.h>
#import <ServiceManagement/ServiceManagement.h>
#include <string.h>
#import "Profiles.h"
#import "TrayIcon.h"

static NSString *const HTSelection = @"SelectedVPNService";
static BOOL russian;

static NSString *L(NSString *english, NSString *ru) {
    return russian ? ru : english;
}

static double now(void) {
    return NSProcessInfo.processInfo.systemUptime;
}

// Called only on the serial worker. Use a fixed executable and UUID arguments.
// No shell, URI handler, subscriptions, extended status or Apple Events.
static NSData *scutil(NSArray<NSString *> *arguments) {
    NSTask *task = [[NSTask alloc] init];
    task.executableURL = [NSURL fileURLWithPath:@"/usr/sbin/scutil"];
    task.arguments = [@[@"--nc"] arrayByAddingObjectsFromArray:arguments];
    task.standardInput = NSFileHandle.fileHandleWithNullDevice;
    task.standardError = NSFileHandle.fileHandleWithNullDevice;
    NSPipe *output = [NSPipe pipe];
    task.standardOutput = output;
    if (![task launchAndReturnError:NULL]) return nil;
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 5 * NSEC_PER_SEC),
                   dispatch_get_global_queue(QOS_CLASS_UTILITY, 0), ^{
        if (task.running) [task terminate];
    });
    NSError *readError = nil;
    NSData *data = [output.fileHandleForReading readDataToEndOfFileAndReturnError:&readError];
    [task waitUntilExit];
    if (task.terminationStatus != 0 || readError) return nil;
    return data ?: [NSData data];
}

@interface Snapshot : NSObject {
    @public HTList list;
}
@end
@implementation Snapshot
@end

static Snapshot *readServices(void) {
    NSMutableData *text = [scutil(@[@"list"]) mutableCopy];
    if (!text.length || memchr(text.bytes, 0, text.length)) return nil;
    [text appendBytes:"" length:1];
    Snapshot *result = [Snapshot new];
    return HTScan(text.mutableBytes, &result->list) ? result : nil;
}

static const HTProfile *choice(Snapshot *snapshot, NSString *saved) {
    return snapshot ? HTSelect(&snapshot->list, saved.UTF8String) : NULL;
}

static NSString *titleFor(const HTProfile *p) {
    return [NSString stringWithUTF8String:p->name] ?: @"VPN";
}

@interface Switch : NSObject <NSApplicationDelegate> {
    NSStatusItem *_item;
    dispatch_queue_t _worker;
    Snapshot *_snapshot;
    NSString *_selection;
    HTGate _gate;
    BOOL _loaded, _scanning, _command;
    double _nextScan, _pressed, _noticeUntil;
    NSString *_notice;
    int _frame;
}
@end

@implementation Switch
- (void)applicationDidFinishLaunching:(NSNotification *)notification {
    NSString *bundle = NSBundle.mainBundle.bundleIdentifier;
    if ([NSRunningApplication runningApplicationsWithBundleIdentifier:bundle].count > 1) {
        [NSApp terminate:nil];
        return;
    }
    _worker = dispatch_queue_create("io.github.EgoricB.HappTray.scutil", DISPATCH_QUEUE_SERIAL);
    _selection = [NSUserDefaults.standardUserDefaults stringForKey:HTSelection];
    _item = [NSStatusBar.systemStatusBar statusItemWithLength:NSSquareStatusItemLength];
    _item.button.target = self;
    _item.button.action = @selector(pressed:);
    [_item.button sendActionOn:NSEventMaskLeftMouseUp | NSEventMaskRightMouseUp];
    [self draw];
    [self poll];
    NSTimer *timer = [NSTimer timerWithTimeInterval:0.25 repeats:YES block:^(NSTimer *t) {
        if (self->_notice && now() >= self->_noticeUntil) {
            self->_notice = nil;
            [self draw];
        }
        if (now() >= self->_nextScan) [self poll];
    }];
    timer.tolerance = 0.05;
    [NSRunLoop.mainRunLoop addTimer:timer forMode:NSRunLoopCommonModes];
}

- (NSString *)hint {
    if (_notice) return _notice;
    if (!_loaded) return L(@"Checking VPN…", @"Проверяю VPN…");
    if (!_snapshot) return L(@"Cannot read VPN status", @"Не удалось проверить VPN");
    if (_gate.pending) return L(@"Waiting for macOS…", @"Жду подтверждения от macOS…");
    const HTProfile *p = choice(_snapshot, _selection);
    if (!p) {
        if (!_snapshot->list.count)
            return L(@"Connect in Happ once to create a VPN profile",
                     @"Один раз подключитесь в Happ, чтобы создать профиль VPN");
        return L(@"Choose the Happ VPN profile with right click",
                 @"Нажмите правой кнопкой и выберите профиль Happ");
    }
    NSString *state = nil;
    switch (p->state) {
        case HTOn: state = L(@"Connected", @"Подключено"); break;
        case HTOff: state = L(@"Disconnected", @"Отключено"); break;
        case HTStarting: state = L(@"Connecting…", @"Подключение…"); break;
        case HTStopping: state = L(@"Disconnecting…", @"Отключение…"); break;
        default: state = L(@"Status unavailable", @"Статус недоступен"); break;
    }
    return [NSString stringWithFormat:@"%@ · %@", titleFor(p), state];
}

- (void)draw {
    const HTProfile *p = choice(_snapshot, _selection);
    _item.button.image = HTTrayIcon(p && p->state == HTOn, _frame);
    NSString *hint = [self hint];
    _item.button.toolTip = hint;
    [_item.button setAccessibilityLabel:[@"Happ Tray Toggle · " stringByAppendingString:hint]];
}

- (void)notice:(NSString *)message {
    _notice = message;
    _noticeUntil = now() + 6;
    [self draw];
}

- (void)animate {
    if (NSWorkspace.sharedWorkspace.accessibilityDisplayShouldReduceMotion) return;
    _pressed = now();
    _frame = 1;
    [self draw];
    NSTimer *timer = [NSTimer timerWithTimeInterval:0.04 repeats:YES block:^(NSTimer *t) {
        self->_frame = HTFrame(now() - self->_pressed);
        [self draw];
        if (!self->_frame) [t invalidate];
    }];
    [NSRunLoop.mainRunLoop addTimer:timer forMode:NSRunLoopCommonModes];
}

- (void)poll {
    if (_scanning || _command) return;
    _scanning = YES;
    dispatch_async(_worker, ^{
        @autoreleasepool {
            Snapshot *result = readServices();
            dispatch_async(dispatch_get_main_queue(), ^{
                self->_scanning = NO;
                if (self->_command) return;
                self->_loaded = YES;
                self->_snapshot = result;
                const HTProfile *p = choice(result, self->_selection);
                if (!HTObserve(&self->_gate, p ? p->state : HTUnknown, now())) {
                    [self notice:L(@"VPN did not confirm the change", @"VPN не подтвердил переключение")];
                }
                self->_nextScan = now() + (self->_gate.pending ? 0.25 : 2);
                [self draw];
            });
        }
    });
}

- (void)pressed:(id)sender {
    NSEvent *event = NSApp.currentEvent;
    if (event.type == NSEventTypeRightMouseUp || (event.modifierFlags & NSEventModifierFlagControl)) {
        [self showMenu];
        return;
    }
    if (_command || _gate.pending) return;
    const HTProfile *p = choice(_snapshot, _selection);
    if (!p) {
        [self poll];
        [self showMenu];
        return;
    }
    if (!HTCanClick(&_gate, p, now())) return;
    HTProfile shown = *p;
    NSString *saved = _selection;
    _command = YES;
    _notice = nil;
    HTBegin(&_gate, shown.state, now());
    [self animate];
    [self draw];
    dispatch_async(_worker, ^{
        @autoreleasepool {
            // Resolve again immediately before dispatch. Never invert an external
            // change or replay a request whose completion is uncertain.
            Snapshot *latest = readServices();
            const HTProfile *fresh = choice(latest, saved);
            HTCommand command = HTDecide(&shown, fresh);
            BOOL sent = NO;
            if (command != HTNoAction) {
                NSString *verb = command == HTStart ? @"start" : @"stop";
                NSString *uuid = [NSString stringWithUTF8String:shown.uuid];
                sent = scutil(@[verb, uuid]) != nil;
            }
            dispatch_async(dispatch_get_main_queue(), ^{
                self->_command = NO;
                self->_snapshot = latest;
                if (!sent) {
                    self->_gate.pending = false;
                    if (command != HTNoAction)
                        [self notice:L(@"macOS could not switch this VPN",
                                       @"macOS не удалось переключить этот VPN")];
                }
                [self draw];
                [self poll];
            });
        }
    });
}

- (void)selectProfile:(NSMenuItem *)sender {
    if (_command || _gate.pending) return;
    _selection = sender.representedObject;
    if (_selection)
        [NSUserDefaults.standardUserDefaults setObject:_selection forKey:HTSelection];
    else
        [NSUserDefaults.standardUserDefaults removeObjectForKey:HTSelection];
    _notice = nil;
    [self draw];
    [self poll];
}

- (void)login:(id)sender {
    SMAppService *service = SMAppService.mainAppService;
    if (service.status == SMAppServiceStatusRequiresApproval) {
        [SMAppService openSystemSettingsLoginItems];
        return;
    }
    BOOL ok = service.status == SMAppServiceStatusEnabled
        ? [service unregisterAndReturnError:NULL] : [service registerAndReturnError:NULL];
    if (!ok) [self notice:L(@"Could not change login settings", @"Не удалось изменить автозапуск")];
    else if (service.status == SMAppServiceStatusRequiresApproval)
        [SMAppService openSystemSettingsLoginItems];
}

- (void)showMenu {
    NSMenu *menu = [[NSMenu alloc] initWithTitle:@"Happ Tray Toggle"];
    menu.autoenablesItems = NO;
    [menu addItemWithTitle:[self hint] action:NULL keyEquivalent:@""].enabled = NO;
    [menu addItem:NSMenuItem.separatorItem];
    NSMenu *profiles = [[NSMenu alloc] initWithTitle:@"VPN"];
    profiles.autoenablesItems = NO;
    NSMenuItem *automatic = [profiles addItemWithTitle:L(@"Detect Happ automatically", @"Определять Happ автоматически")
                                              action:@selector(selectProfile:) keyEquivalent:@""];
    automatic.target = self;
    automatic.state = _selection ? NSControlStateValueOff : NSControlStateValueOn;
    if (_snapshot && _snapshot->list.count) {
        [profiles addItem:NSMenuItem.separatorItem];
        for (size_t i = 0; i < _snapshot->list.count; ++i) {
            const HTProfile *p = &_snapshot->list.profiles[i];
            NSString *uuid = [NSString stringWithUTF8String:p->uuid];
            NSString *title = [NSString stringWithFormat:@"%@  ·  %@", titleFor(p), [uuid substringToIndex:6]];
            NSMenuItem *option = [profiles addItemWithTitle:title action:@selector(selectProfile:) keyEquivalent:@""];
            option.representedObject = uuid;
            option.target = self;
            option.state = [_selection isEqualToString:uuid] ? NSControlStateValueOn : NSControlStateValueOff;
        }
    }
    NSMenuItem *profile = [menu addItemWithTitle:L(@"VPN profile", @"Профиль VPN") action:NULL keyEquivalent:@""];
    profile.submenu = profiles;
    profile.enabled = !_command && !_gate.pending;
    SMAppServiceStatus login = SMAppService.mainAppService.status;
    NSString *loginTitle = login == SMAppServiceStatusRequiresApproval
        ? L(@"Approve in Login Items…", @"Разрешить в настройках входа…")
        : L(@"Launch at login", @"Запускать при входе");
    NSMenuItem *startup = [menu addItemWithTitle:loginTitle action:@selector(login:) keyEquivalent:@""];
    startup.target = self;
    startup.state = login == SMAppServiceStatusEnabled ? NSControlStateValueOn : NSControlStateValueOff;
    [menu addItem:NSMenuItem.separatorItem];
    [menu addItemWithTitle:L(@"Quit Happ Tray Toggle", @"Закрыть переключатель")
                    action:@selector(terminate:) keyEquivalent:@"q"].target = NSApp;
    [menu popUpMenuPositioningItem:nil atLocation:NSMakePoint(0, NSMaxY(_item.button.bounds))
                            inView:_item.button];
}
@end

int main(void) {
    @autoreleasepool {
        russian = [NSLocale.preferredLanguages.firstObject.lowercaseString hasPrefix:@"ru"];
        NSApplication *app = NSApplication.sharedApplication;
        [app setActivationPolicy:NSApplicationActivationPolicyAccessory];
        Switch *delegate __attribute__((objc_precise_lifetime)) = [Switch new];
        app.delegate = delegate;
        [app run];
    }
    return 0;
}
