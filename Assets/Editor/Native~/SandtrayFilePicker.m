#import <AppKit/AppKit.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>

typedef void (*SandtrayFilePanelCompletion)(const char *path);

void SandtrayShowFilePanel(const char *title, const char *extensions, const char *saveName,
                          SandtrayFilePanelCompletion completion) {
    NSString *message = [NSString stringWithUTF8String:title];
    NSString *suggestedName = saveName ? [NSString stringWithUTF8String:saveName] : nil;
    NSArray<NSString *> *fileExtensions = [[NSString stringWithUTF8String:extensions] componentsSeparatedByString:@","];
    dispatch_async(dispatch_get_main_queue(), ^{
        NSMutableArray<UTType *> *types = [NSMutableArray array];
        for (NSString *ext in fileExtensions) {
            UTType *type = [UTType typeWithFilenameExtension:ext];
            if (type) [types addObject:type];
        }

        NSSavePanel *panel;
        if (suggestedName) {
            panel = [NSSavePanel savePanel];
            panel.nameFieldStringValue = suggestedName;
            panel.canCreateDirectories = YES;
        } else {
            NSOpenPanel *open = [NSOpenPanel openPanel];
            open.canChooseFiles = YES;
            open.canChooseDirectories = NO;
            open.allowsMultipleSelection = NO;
            panel = open;
        }
        panel.message = message;
        panel.allowedContentTypes = types;
        panel.allowsOtherFileTypes = NO;

        void (^finished)(NSModalResponse) = ^(NSModalResponse response) {
            NSURL *url = response == NSModalResponseOK ? panel.URL : nil;
            completion(url.isFileURL ? url.path.UTF8String : NULL);
        };
        NSWindow *window = NSApp.keyWindow ?: NSApp.mainWindow;
        if (window && !window.attachedSheet) {
            [panel beginSheetModalForWindow:window completionHandler:finished];
        } else {
            [panel beginWithCompletionHandler:finished];
        }
    });
}
