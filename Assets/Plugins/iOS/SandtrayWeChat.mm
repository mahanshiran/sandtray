#import <UIKit/UIKit.h>
#import <WechatOpenSDK/WXApi.h>

extern "C" void UnitySendMessage(const char *object, const char *method, const char *message);

@interface SandtrayWeChat : NSObject <WXApiDelegate>
@property(nonatomic, copy) NSString *receiver;
@property(nonatomic, copy) NSString *state;
+ (instancetype)shared;
- (void)finish:(NSInteger)error code:(NSString *)code;
@end

@implementation SandtrayWeChat
+ (instancetype)shared {
    static SandtrayWeChat *instance;
    static dispatch_once_t once;
    dispatch_once(&once, ^{ instance = [SandtrayWeChat new]; });
    return instance;
}

- (void)finish:(NSInteger)error code:(NSString *)code {
    if (!self.receiver || !self.state) return;
    NSDictionary *result = @{ @"error": @(error), @"state": self.state, @"code": code ?: @"" };
    NSData *data = [NSJSONSerialization dataWithJSONObject:result options:0 error:NULL];
    NSString *json = [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
    UnitySendMessage(self.receiver.UTF8String, "OnWeChatIOSResult", json.UTF8String);
    self.receiver = nil;
    self.state = nil;
}

- (void)onResp:(BaseResp *)response {
    if (![response isKindOfClass:[SendAuthResp class]]) return;
    SendAuthResp *auth = (SendAuthResp *)response;
    if (auth.errCode == 0 && ![auth.state isEqualToString:self.state]) return;
    if (auth.state.length && ![auth.state isEqualToString:self.state]) return;
    [self finish:auth.errCode code:auth.code];
}
@end

static NSString *Config(NSString *key) {
    return [[NSBundle mainBundle] objectForInfoDictionaryKey:key];
}

void SandtrayWeChatRegister(void) {
    NSString *appId = Config(@"SandtrayWeChatAppId");
    NSString *link = Config(@"SandtrayWeChatUniversalLink");
    if (appId.length && link.length) [WXApi registerApp:appId universalLink:link];
}

BOOL SandtrayWeChatHandleURL(NSURL *url) {
    if (![url.scheme isEqualToString:Config(@"SandtrayWeChatAppId")]) return NO;
    return [WXApi handleOpenURL:url delegate:[SandtrayWeChat shared]];
}

BOOL SandtrayWeChatHandleActivity(NSUserActivity *activity) {
    NSString *link = Config(@"SandtrayWeChatUniversalLink");
    if (!link.length || ![activity.webpageURL.absoluteString hasPrefix:link]) return NO;
    return [WXApi handleOpenUniversalLink:activity delegate:[SandtrayWeChat shared]];
}

extern "C" int SandtrayWeChatIOSAvailable(void) {
    return UIDevice.currentDevice.userInterfaceIdiom == UIUserInterfaceIdiomPhone && [WXApi isWXAppInstalled];
}

extern "C" void SandtrayWeChatIOSAuthorize(const char *receiver, const char *appId,
                                          const char *link, const char *state) {
    NSString *target = [NSString stringWithUTF8String:receiver];
    NSString *identifier = [NSString stringWithUTF8String:appId];
    NSString *universalLink = [NSString stringWithUTF8String:link];
    NSString *nonce = [NSString stringWithUTF8String:state];
    dispatch_async(dispatch_get_main_queue(), ^{
        SandtrayWeChat *bridge = [SandtrayWeChat shared];
        bridge.receiver = target;
        bridge.state = nonce;
        if (!SandtrayWeChatIOSAvailable() || ![identifier isEqualToString:Config(@"SandtrayWeChatAppId")]
                || ![universalLink isEqualToString:Config(@"SandtrayWeChatUniversalLink")]
                || ![WXApi registerApp:identifier universalLink:universalLink]) {
            [bridge finish:-1 code:nil];
            return;
        }
        SendAuthReq *request = [SendAuthReq new];
        request.scope = @"snsapi_userinfo";
        request.state = nonce;
        [WXApi sendReq:request completion:^(BOOL sent) {
            if (!sent && [bridge.state isEqualToString:nonce]) [bridge finish:-1 code:nil];
        }];
    });
}
