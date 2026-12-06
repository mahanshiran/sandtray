#import <AppKit/AppKit.h>
#import <UserNotifications/UserNotifications.h>

static NSString *const ChatNotification = @"sandtray.chat";
static NSUInteger chatRevision = 0;

void SandtrayDesktopChatShow(const char *title, const char *body) {
    NSString *notificationTitle = [NSString stringWithUTF8String:title];
    NSString *notificationBody = [NSString stringWithUTF8String:body];
    dispatch_async(dispatch_get_main_queue(), ^{
        NSUInteger revision = ++chatRevision;
        UNUserNotificationCenter *center = [UNUserNotificationCenter currentNotificationCenter];
        [center requestAuthorizationWithOptions:UNAuthorizationOptionAlert | UNAuthorizationOptionSound
                              completionHandler:^(BOOL granted, NSError *error) {
            if (!granted || error) return;
            dispatch_async(dispatch_get_main_queue(), ^{
                if (revision != chatRevision) return;
                UNMutableNotificationContent *content = [UNMutableNotificationContent new];
                content.title = notificationTitle;
                content.body = notificationBody;
                content.sound = [UNNotificationSound defaultSound];
                [center removeDeliveredNotificationsWithIdentifiers:@[ChatNotification]];
                [center addNotificationRequest:[UNNotificationRequest requestWithIdentifier:ChatNotification
                                                                                    content:content trigger:nil]
                         withCompletionHandler:nil];
            });
        }];
    });
}

void SandtrayDesktopChatBadge(int count) {
    dispatch_async(dispatch_get_main_queue(), ^{
        NSApp.dockTile.badgeLabel = count > 0 ? [NSString stringWithFormat:@"%d", count] : nil;
    });
}

void SandtrayDesktopChatClear(void) {
    dispatch_async(dispatch_get_main_queue(), ^{
        ++chatRevision;
        UNUserNotificationCenter *center = [UNUserNotificationCenter currentNotificationCenter];
        [center removePendingNotificationRequestsWithIdentifiers:@[ChatNotification]];
        [center removeDeliveredNotificationsWithIdentifiers:@[ChatNotification]];
        NSApp.dockTile.badgeLabel = nil;
    });
}
