import AppKit
import Foundation

let args = CommandLine.arguments
guard args.count == 3, let pid = Int32(args[1]),
      let app = NSRunningApplication(processIdentifier: pid),
      app.bundleIdentifier == "com.mahanshiran.sandtray.physicaltest" else {
    fputs("Expected the running Sandtray QA process\n", stderr)
    exit(2)
}
func waitFor(_ predicate: () -> Bool) -> Bool {
    let end = Date().addingTimeInterval(8)
    repeat {
        if predicate() { return true }
        RunLoop.current.run(until: Date().addingTimeInterval(0.1))
    } while Date() < end
    return predicate()
}
func active() -> Bool { NSWorkspace.shared.frontmostApplication?.processIdentifier == pid }
func activate() -> Bool {
    if app.isHidden { _ = app.unhide() }
    if !active() { _ = app.activate(options: [.activateAllWindows]) }
    return waitFor { active() && !app.isHidden }
}
let success: Bool
switch args[2] {
case "hide":
    // Switch to a known foreground application, as a user would with Command-Tab.
    // Another process may be unable to hide a Unity window on current macOS.
    let finder = NSRunningApplication.runningApplications(withBundleIdentifier: "com.apple.finder").first
    _ = finder?.activate(options: [.activateAllWindows])
    success = waitFor { finder?.processIdentifier == NSWorkspace.shared.frontmostApplication?.processIdentifier && !active() }
case "activate":
    success = activate()
case "quit":
    success = app.terminate() && waitFor { app.isTerminated }
default:
    success = false
}
if !success { fputs("The requested Mac window transition did not complete\n", stderr) }
exit(success ? 0 : 1)
