// Native iOS QR scanner using AVFoundation (same engine as the iOS Camera app).
// Presents a full-screen UIViewController over the Unity view, scans for QR
// codes, and posts the decoded string back to Unity via UnitySendMessage.

#import <AVFoundation/AVFoundation.h>
#import <UIKit/UIKit.h>

extern "C" {
    void UnitySendMessage(const char* obj, const char* method, const char* msg);
}

@interface SandplayQRScannerVC : UIViewController <AVCaptureMetadataOutputObjectsDelegate>
@property (nonatomic, strong) AVCaptureSession* session;
@property (nonatomic, strong) AVCaptureVideoPreviewLayer* previewLayer;
@property (nonatomic, strong) CAShapeLayer* dimLayer;
@property (nonatomic, strong) CAShapeLayer* corners;
@property (nonatomic, strong) UILabel* titleLabel;
@property (nonatomic, strong) UILabel* cameraUnavailable;
@property (nonatomic, copy) NSString* scannerTitle;
@property (nonatomic, copy) NSString* scannerInstruction;
@property (nonatomic, copy) NSString* manualTitle;
@property (nonatomic, copy) NSString* closeTitle;
@property (nonatomic, copy) NSString* permissionMessage;
@property (nonatomic, copy) NSString* unavailableMessage;
@property (nonatomic, strong) UILabel* statusLabel;
@property (nonatomic, copy)   NSString* callbackObject;
@property (nonatomic, copy)   NSString* callbackMethod;
@property (nonatomic, assign) BOOL finished;
@end

@implementation SandplayQRScannerVC

- (UIStatusBarStyle)preferredStatusBarStyle { return UIStatusBarStyleLightContent; }
- (UIInterfaceOrientationMask)supportedInterfaceOrientations { return UIInterfaceOrientationMaskAll; }

- (void)viewDidLoad {
    [super viewDidLoad];
    self.view.backgroundColor = [UIColor colorWithRed:0.063 green:0.098 blue:0.110 alpha:1.0];
    [self buildOverlay];

    AVAuthorizationStatus permission = [AVCaptureDevice authorizationStatusForMediaType:AVMediaTypeVideo];
    if (permission == AVAuthorizationStatusAuthorized) {
        [self startCamera];
    } else if (permission == AVAuthorizationStatusNotDetermined) {
        __weak SandplayQRScannerVC* weakSelf = self;
        [AVCaptureDevice requestAccessForMediaType:AVMediaTypeVideo completionHandler:^(BOOL allowed) {
            dispatch_async(dispatch_get_main_queue(), ^{
                SandplayQRScannerVC* scanner = weakSelf;
                if (!scanner || scanner.finished) return;
                if (allowed) [scanner startCamera]; else [scanner showUnavailable];
            });
        }];
    } else {
        [self showUnavailable];
    }
}

- (void)startCamera {
    AVCaptureDevice* device = nil;
    if (@available(iOS 10.0, *)) {
        device = [AVCaptureDevice defaultDeviceWithDeviceType:AVCaptureDeviceTypeBuiltInWideAngleCamera
                                                    mediaType:AVMediaTypeVideo
                                                     position:AVCaptureDevicePositionBack];
    }
    if (!device) device = [AVCaptureDevice defaultDeviceWithMediaType:AVMediaTypeVideo];
    if (!device) { [self showUnavailable]; return; }

    NSError* err = nil;
    AVCaptureDeviceInput* input = [AVCaptureDeviceInput deviceInputWithDevice:device error:&err];
    if (!input || err) { [self showUnavailable]; return; }

    self.session = [[AVCaptureSession alloc] init];
    if ([self.session canSetSessionPreset:AVCaptureSessionPresetHigh]) {
        self.session.sessionPreset = AVCaptureSessionPresetHigh;
    }
    if ([self.session canAddInput:input]) [self.session addInput:input];

    AVCaptureMetadataOutput* output = [[AVCaptureMetadataOutput alloc] init];
    if ([self.session canAddOutput:output]) [self.session addOutput:output];
    [output setMetadataObjectsDelegate:self queue:dispatch_get_main_queue()];
    if ([output.availableMetadataObjectTypes containsObject:AVMetadataObjectTypeQRCode]) {
        output.metadataObjectTypes = @[AVMetadataObjectTypeQRCode];
    }

    // Continuous autofocus / exposure helps a lot for small codes.
    if ([device lockForConfiguration:nil]) {
        if ([device isFocusModeSupported:AVCaptureFocusModeContinuousAutoFocus])
            device.focusMode = AVCaptureFocusModeContinuousAutoFocus;
        if ([device isExposureModeSupported:AVCaptureExposureModeContinuousAutoExposure])
            device.exposureMode = AVCaptureExposureModeContinuousAutoExposure;
        if ([device respondsToSelector:@selector(isAutoFocusRangeRestrictionSupported)] &&
            device.isAutoFocusRangeRestrictionSupported) {
            device.autoFocusRangeRestriction = AVCaptureAutoFocusRangeRestrictionNear;
        }
        [device unlockForConfiguration];
    }

    self.previewLayer = [[AVCaptureVideoPreviewLayer alloc] initWithSession:self.session];
    self.previewLayer.frame = self.view.bounds;
    self.previewLayer.videoGravity = AVLayerVideoGravityResizeAspectFill;
    [self.view.layer insertSublayer:self.previewLayer atIndex:0];
    self.dimLayer.hidden = NO;
    self.corners.hidden = NO;
    [self.view setNeedsLayout];

    dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
        [self.session startRunning];
    });
}

- (void)buildOverlay {
    self.dimLayer = [CAShapeLayer layer];
    self.dimLayer.fillRule = kCAFillRuleEvenOdd;
    self.dimLayer.fillColor = [UIColor colorWithWhite:0 alpha:0.46].CGColor;
    self.dimLayer.hidden = YES;
    [self.view.layer addSublayer:self.dimLayer];

    self.corners = [CAShapeLayer layer];
    self.corners.strokeColor = UIColor.whiteColor.CGColor;
    self.corners.fillColor = UIColor.clearColor.CGColor;
    self.corners.lineWidth = 3;
    self.corners.lineCap = kCALineCapRound;
    self.corners.lineJoin = kCALineJoinRound;
    self.corners.hidden = YES;
    [self.view.layer addSublayer:self.corners];

    UILayoutGuide* safe = self.view.safeAreaLayoutGuide;
    UIView* top = [UIView new];
    top.backgroundColor = self.view.backgroundColor;
    top.translatesAutoresizingMaskIntoConstraints = NO;
    [self.view addSubview:top];

    UIButton* close = [UIButton buttonWithType:UIButtonTypeSystem];
    close.translatesAutoresizingMaskIntoConstraints = NO;
    [close setTitle:@"×" forState:UIControlStateNormal];
    [close setTitleColor:UIColor.whiteColor forState:UIControlStateNormal];
    close.titleLabel.font = [UIFont systemFontOfSize:29 weight:UIFontWeightRegular];
    close.accessibilityLabel = self.closeTitle;
    [close addTarget:self action:@selector(onCancel) forControlEvents:UIControlEventTouchUpInside];
    [top addSubview:close];

    self.titleLabel = [UILabel new];
    self.titleLabel.translatesAutoresizingMaskIntoConstraints = NO;
    self.titleLabel.text = self.scannerTitle;
    self.titleLabel.font = [UIFont systemFontOfSize:19 weight:UIFontWeightSemibold];
    self.titleLabel.adjustsFontSizeToFitWidth = YES;
    self.titleLabel.minimumScaleFactor = 0.75;
    self.titleLabel.textColor = UIColor.whiteColor;
    [top addSubview:self.titleLabel];

    UIButton* manual = [UIButton buttonWithType:UIButtonTypeSystem];
    manual.translatesAutoresizingMaskIntoConstraints = NO;
    [manual setTitle:self.manualTitle forState:UIControlStateNormal];
    [manual setTitleColor:UIColor.whiteColor forState:UIControlStateNormal];
    manual.titleLabel.font = [UIFont systemFontOfSize:17 weight:UIFontWeightSemibold];
    manual.titleLabel.adjustsFontSizeToFitWidth = YES;
    manual.titleLabel.minimumScaleFactor = 0.7;
    manual.backgroundColor = [UIColor colorWithRed:0.09 green:0.16 blue:0.18 alpha:0.97];
    manual.layer.borderWidth = 1.0;
    manual.layer.borderColor = [UIColor colorWithRed:0.31 green:0.45 blue:0.46 alpha:1.0].CGColor;
    manual.layer.cornerRadius = 12.0;
    [manual addTarget:self action:@selector(onCancel) forControlEvents:UIControlEventTouchUpInside];
    [self.view addSubview:manual];

    self.statusLabel = [UILabel new];
    self.statusLabel.textColor = UIColor.whiteColor;
    self.statusLabel.textAlignment = NSTextAlignmentCenter;
    self.statusLabel.numberOfLines = 2;
    self.statusLabel.font = [UIFont systemFontOfSize:15];
    self.statusLabel.text = self.scannerInstruction;
    [self.view addSubview:self.statusLabel];
    [NSLayoutConstraint activateConstraints:@[
        [top.topAnchor constraintEqualToAnchor:self.view.topAnchor],
        [top.leftAnchor constraintEqualToAnchor:self.view.leftAnchor],
        [top.rightAnchor constraintEqualToAnchor:self.view.rightAnchor],
        [top.bottomAnchor constraintEqualToAnchor:safe.topAnchor constant:54],
        [close.leftAnchor constraintEqualToAnchor:safe.leftAnchor constant:5],
        [close.topAnchor constraintEqualToAnchor:safe.topAnchor constant:3],
        [close.widthAnchor constraintEqualToConstant:48],
        [close.heightAnchor constraintEqualToConstant:48],
        [self.titleLabel.leftAnchor constraintEqualToAnchor:close.rightAnchor constant:2],
        [self.titleLabel.rightAnchor constraintLessThanOrEqualToAnchor:safe.rightAnchor constant:-12],
        [self.titleLabel.centerYAnchor constraintEqualToAnchor:close.centerYAnchor],
        [manual.leftAnchor constraintEqualToAnchor:safe.leftAnchor constant:24],
        [manual.rightAnchor constraintEqualToAnchor:safe.rightAnchor constant:-24],
        [manual.bottomAnchor constraintEqualToAnchor:safe.bottomAnchor constant:-16],
        [manual.heightAnchor constraintEqualToConstant:48],
    ]];
}

- (void)showUnavailable {
    self.dimLayer.hidden = YES;
    self.corners.hidden = YES;
    self.statusLabel.text = self.permissionMessage;
    self.cameraUnavailable = [UILabel new];
    self.cameraUnavailable.text = self.unavailableMessage;
    self.cameraUnavailable.textColor = UIColor.whiteColor;
    self.cameraUnavailable.textAlignment = NSTextAlignmentCenter;
    self.cameraUnavailable.font = [UIFont systemFontOfSize:24 weight:UIFontWeightSemibold];
    [self.view addSubview:self.cameraUnavailable];
    [self.view setNeedsLayout];
}

- (void)viewDidLayoutSubviews {
    [super viewDidLayoutSubviews];
    CGRect bounds = self.view.bounds;
    self.previewLayer.frame = bounds;
    CGFloat width = CGRectGetWidth(bounds), height = CGRectGetHeight(bounds);
    CGFloat side = MIN(width * .66, MAX(76, height - self.view.safeAreaInsets.top - self.view.safeAreaInsets.bottom - 205));
    CGRect hole = CGRectMake((width - side) / 2, (height - side) / 2 - 10, side, side);
    UIBezierPath* mask = [UIBezierPath bezierPathWithRect:bounds];
    [mask appendPath:[UIBezierPath bezierPathWithRect:hole]];
    self.dimLayer.frame = bounds;
    self.dimLayer.path = mask.CGPath;
    UIBezierPath* brackets = [UIBezierPath bezierPath];
    CGFloat length = side * .14;
    for (int horizontal = 0; horizontal < 2; horizontal++) {
        CGFloat x = horizontal ? CGRectGetMaxX(hole) : CGRectGetMinX(hole);
        for (int vertical = 0; vertical < 2; vertical++) {
            CGFloat y = vertical ? CGRectGetMaxY(hole) : CGRectGetMinY(hole);
            [brackets moveToPoint:CGPointMake(x + (horizontal ? -length : length), y)];
            [brackets addLineToPoint:CGPointMake(x, y)];
            [brackets addLineToPoint:CGPointMake(x, y + (vertical ? -length : length))];
        }
    }
    self.corners.frame = bounds;
    self.corners.path = brackets.CGPath;
    self.statusLabel.frame = CGRectMake(18, self.cameraUnavailable ? height * .50 : CGRectGetMaxY(hole) + 12, width - 36, 42);
    self.cameraUnavailable.frame = CGRectMake(18, height * .50 - 37, width - 36, 36);

    AVCaptureConnection* conn = self.previewLayer.connection;
    if (conn.isVideoOrientationSupported) {
        UIInterfaceOrientation o;
        if (@available(iOS 13.0, *)) {
            o = self.view.window.windowScene.interfaceOrientation;
        } else {
            o = [UIApplication sharedApplication].statusBarOrientation;
        }
        AVCaptureVideoOrientation vo = AVCaptureVideoOrientationPortrait;
        switch (o) {
            case UIInterfaceOrientationLandscapeLeft:       vo = AVCaptureVideoOrientationLandscapeLeft; break;
            case UIInterfaceOrientationLandscapeRight:      vo = AVCaptureVideoOrientationLandscapeRight; break;
            case UIInterfaceOrientationPortraitUpsideDown:  vo = AVCaptureVideoOrientationPortraitUpsideDown; break;
            case UIInterfaceOrientationPortrait:            vo = AVCaptureVideoOrientationPortrait; break;
            default: break;
        }
        conn.videoOrientation = vo;
    }
}

- (void)captureOutput:(AVCaptureOutput*)output
didOutputMetadataObjects:(NSArray<__kindof AVMetadataObject*>*)metadataObjects
       fromConnection:(AVCaptureConnection*)connection {
    if (self.finished) return;
    for (AVMetadataObject* obj in metadataObjects) {
        if ([obj isKindOfClass:[AVMetadataMachineReadableCodeObject class]]) {
            AVMetadataMachineReadableCodeObject* code = (AVMetadataMachineReadableCodeObject*)obj;
            NSString* s = code.stringValue;
            if (s.length > 0) {
                [self finishWithCode:s];
                return;
            }
        }
    }
}

- (void)onCancel { [self finishWithCode:@""]; }

- (void)finishWithCode:(NSString*)code {
    if (self.finished) return;
    self.finished = YES;

    if (self.session.isRunning) [self.session stopRunning];

    NSString* obj = self.callbackObject ?: @"";
    NSString* mtd = self.callbackMethod ?: @"";
    NSString* payload = code ?: @"";

    [self dismissViewControllerAnimated:YES completion:^{
        if (obj.length > 0 && mtd.length > 0) {
            UnitySendMessage([obj UTF8String], [mtd UTF8String], [payload UTF8String]);
        }
    }];
}

@end

static SandplayQRScannerVC* g_currentVC = nil;

static UIViewController* _SandplayQR_TopVC() {
    UIWindow* window = nil;
    if (@available(iOS 13.0, *)) {
        for (UIScene* scene in [UIApplication sharedApplication].connectedScenes) {
            if ([scene isKindOfClass:[UIWindowScene class]] &&
                scene.activationState == UISceneActivationStateForegroundActive) {
                for (UIWindow* w in ((UIWindowScene*)scene).windows) {
                    if (w.isKeyWindow) { window = w; break; }
                }
                if (window) break;
            }
        }
    }
    if (!window) window = [UIApplication sharedApplication].keyWindow;
    UIViewController* root = window.rootViewController;
    while (root.presentedViewController) root = root.presentedViewController;
    return root;
}

extern "C" {

void _SandplayQR_Start(const char* callbackObject, const char* callbackMethod,
    const char* title, const char* instruction, const char* manual, const char* close,
    const char* permission, const char* unavailable) {
    NSString* obj = callbackObject ? [NSString stringWithUTF8String:callbackObject] : @"";
    NSString* mtd = callbackMethod ? [NSString stringWithUTF8String:callbackMethod] : @"";
    // Copy managed UTF-8 strings before returning to Unity.
    NSString* titleText = title ? [NSString stringWithUTF8String:title] : @"Scan QR code";
    NSString* instructionText = instruction ? [NSString stringWithUTF8String:instruction] : @"Point camera at a room QR code";
    NSString* manualText = manual ? [NSString stringWithUTF8String:manual] : @"Enter room code manually";
    NSString* closeText = close ? [NSString stringWithUTF8String:close] : @"Cancel";
    NSString* permissionText = permission ? [NSString stringWithUTF8String:permission] : @"Allow camera access in system Settings.";
    NSString* unavailableText = unavailable ? [NSString stringWithUTF8String:unavailable] : @"Camera unavailable";
    dispatch_async(dispatch_get_main_queue(), ^{
        UIViewController* top = _SandplayQR_TopVC();
        if (!top || g_currentVC) return;
        SandplayQRScannerVC* vc = [[SandplayQRScannerVC alloc] init];
        vc.callbackObject = obj;
        vc.callbackMethod = mtd;
        vc.scannerTitle = titleText;
        vc.scannerInstruction = instructionText;
        vc.manualTitle = manualText;
        vc.closeTitle = closeText;
        vc.permissionMessage = permissionText;
        vc.unavailableMessage = unavailableText;
        vc.modalPresentationStyle = UIModalPresentationFullScreen;
        g_currentVC = vc;
        [top presentViewController:vc animated:YES completion:nil];
    });
}

void _SandplayQR_Stop() {
    dispatch_async(dispatch_get_main_queue(), ^{
        if (g_currentVC) {
            [g_currentVC onCancel];
            g_currentVC = nil;
        }
    });
}

}
