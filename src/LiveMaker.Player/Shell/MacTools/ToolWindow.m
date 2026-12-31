#import <AppKit/AppKit.h>
#import <WebKit/WebKit.h>

// GLFW pumps AppKit's main run loop. The player drains tool messages between game frames.
@interface LMPanel : NSWindow
@property(copy) void (^toggleConsole)(void);
@end

@implementation LMPanel
- (void)sendEvent:(NSEvent *)event {
    if ((event.type == NSEventTypeKeyDown || event.type == NSEventTypeKeyUp) &&
        event.charactersIgnoringModifiers.length == 1 && [event.charactersIgnoringModifiers characterAtIndex:0] == NSF3FunctionKey) {
        if (event.type == NSEventTypeKeyDown && !event.isARepeat) self.toggleConsole();
        return;
    }
    [super sendEvent:event];
}
@end

@interface LMToolWindow : NSObject <WKScriptMessageHandler, NSWindowDelegate, WKNavigationDelegate>
@property(strong) NSWindow *window;
@property(weak) NSWindow *opener;
@property(strong) WKWebView *view;
@property(strong) NSMutableArray<NSString *> *messages;
@end

@implementation LMToolWindow
- (void)userContentController:(WKUserContentController *)controller didReceiveScriptMessage:(WKScriptMessage *)message {
    if (message.frameInfo.mainFrame && [message.body isKindOfClass:NSString.class])
        [self.messages addObject:message.body];
}
- (void)webView:(WKWebView *)view decidePolicyForNavigationAction:(WKNavigationAction *)action decisionHandler:(void (^)(WKNavigationActionPolicy))decide {
    decide([action.request.URL.absoluteString isEqualToString:@"about:blank"] ? WKNavigationActionPolicyAllow : WKNavigationActionPolicyCancel);
}
- (void)hide {
    BOOL restore = self.window.keyWindow;
    [self.window orderOut:nil];
    if (restore && self.opener.visible) [self.opener makeKeyAndOrderFront:nil];
}
- (BOOL)windowShouldClose:(NSWindow *)window {
    [self hide];
    [self.messages addObject:@"{\"action\":\"closed\",\"id\":0}"];
    return NO;
}
@end

void *lm_tool_create(const char *html, int width, int height, int minimumWidth, int minimumHeight) {
    LMToolWindow *tool = [LMToolWindow new];
    tool.messages = [NSMutableArray new];
    WKWebViewConfiguration *config = [WKWebViewConfiguration new];
    [config.userContentController addScriptMessageHandler:tool name:@"player"];
    NSRect frame = NSMakeRect(0, 0, width, height);
    tool.view = [[WKWebView alloc] initWithFrame:frame configuration:config];
    tool.view.navigationDelegate = tool;
    NSUInteger style = NSWindowStyleMaskTitled | NSWindowStyleMaskClosable | NSWindowStyleMaskResizable | NSWindowStyleMaskMiniaturizable;
    LMPanel *panel = [[LMPanel alloc] initWithContentRect:frame styleMask:style backing:NSBackingStoreBuffered defer:NO];
    __weak LMToolWindow *weakTool = tool;
    panel.toggleConsole = ^{ [weakTool.messages addObject:@"{\"action\":\"toggleConsole\",\"id\":0}"]; };
    tool.window = panel;
    tool.window.collectionBehavior |= NSWindowCollectionBehaviorFullScreenAuxiliary;
    tool.window.releasedWhenClosed = NO;
    tool.window.contentMinSize = NSMakeSize(MIN(width, minimumWidth), MIN(height, minimumHeight));
    tool.window.contentView = tool.view;
    tool.window.delegate = tool;
    [tool.window center];
    [tool.view loadHTMLString:@(html) baseURL:nil];
    return (__bridge_retained void *)tool;
}
void lm_tool_show(void *handle, const char *title) {
    LMToolWindow *tool = (__bridge LMToolWindow *)handle;
    if (!tool.window.visible) tool.opener = NSApp.keyWindow;
    tool.window.title = @(title);
    [tool.window makeKeyAndOrderFront:nil];
    [tool.window makeFirstResponder:tool.view];
}
void lm_tool_title(void *handle, const char *title) { ((__bridge LMToolWindow *)handle).window.title = @(title); }
void lm_tool_hide(void *handle) { [(__bridge LMToolWindow *)handle hide]; }
int lm_tool_visible(void *handle) { return ((__bridge LMToolWindow *)handle).window.visible; }
void lm_tool_send(void *handle, const char *script) {
    [((__bridge LMToolWindow *)handle).view evaluateJavaScript:@(script) completionHandler:nil];
}
char *lm_tool_take(void *handle) {
    NSMutableArray *messages = ((__bridge LMToolWindow *)handle).messages;
    if (!messages.count) return NULL;
    char *message = strdup(((NSString *)messages.firstObject).UTF8String);
    [messages removeObjectAtIndex:0];
    return message;
}
void lm_tool_free(char *message) { free(message); }
void lm_tool_copy(const char *value) {
    [NSPasteboard.generalPasteboard clearContents];
    [NSPasteboard.generalPasteboard setString:@(value) forType:NSPasteboardTypeString];
}
void lm_tool_destroy(void *handle) {
    LMToolWindow *tool = (__bridge_transfer LMToolWindow *)handle;
    [tool.view.configuration.userContentController removeScriptMessageHandlerForName:@"player"];
    tool.window.delegate = nil;
    [tool.window close];
}
