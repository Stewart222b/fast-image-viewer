// Run on a Mac with a desktop session, against a locally built release ZIP.
import AppKit

struct TestFailure: Error, CustomStringConvertible {
    let description: String
    init(_ message: String) { description = message }
}

func run(_ command: String, _ arguments: [String]) throws {
    let process = Process()
    process.executableURL = URL(fileURLWithPath: command)
    process.arguments = arguments
    try process.run()
    process.waitUntilExit()
    guard process.terminationStatus == 0 else { throw TestFailure("\(command) failed") }
}

func waitFor(_ condition: () -> Bool) -> Bool {
    let deadline = Date().addingTimeInterval(12)
    while !condition() {
        if Date() >= deadline { return false }
        RunLoop.current.run(until: Date().addingTimeInterval(0.1))
    }
    return true
}

func sameBundle(_ first: URL, _ second: URL) throws -> Bool {
    let keys: Set<URLResourceKey> = [.fileResourceIdentifierKey]
    guard let a = try first.resourceValues(forKeys: keys).fileResourceIdentifier,
          let b = try second.resourceValues(forKeys: keys).fileResourceIdentifier else { return false }
    return a.isEqual(b)
}

func hasViewerWindow(_ pid: pid_t, _ filename: String) -> Bool {
    let windows = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements],
                                              kCGNullWindowID) as? [[String: Any]] ?? []
    return windows.contains { window in
        guard window[kCGWindowOwnerPID as String] as? pid_t == pid,
              window[kCGWindowLayer as String] as? Int == 0,
              let bounds = window[kCGWindowBounds as String] as? [String: CGFloat],
              (bounds["Width"] ?? 0) > 300, (bounds["Height"] ?? 0) > 200 else { return false }
        // macOS can withhold other applications' window titles.
        guard let title = window[kCGWindowName as String] as? String else { return true }
        return title.contains(filename)
    }
}

func checkRelease(_ archive: String) throws {
    let files = FileManager.default
    let root = files.temporaryDirectory.appendingPathComponent("fiv-test-\(UUID().uuidString)")
    try files.createDirectory(at: root, withIntermediateDirectories: false)
    var safeToRemove = true
    defer {
        // Never remove runtime files while the launched app might still need them.
        if safeToRemove { try? files.removeItem(at: root) }
        else { print("Retaining possible live bundle at \(root.path)") }
    }
    let unpacked = root.appendingPathComponent("unpacked")
    try run("/usr/bin/ditto", ["-x", "-k", archive, unpacked.path])
    let bundle = unpacked.appendingPathComponent("Fast Image Viewer.app")
    try run("/usr/bin/codesign", ["--verify", "--deep", "--strict", bundle.path])
    guard Bundle(url: bundle)?.object(forInfoDictionaryKey: "CFBundleIconFile") as? String == "AppIcon",
          NSImage(contentsOf: bundle.appendingPathComponent("Contents/Resources/AppIcon.icns")) != nil
    else { throw TestFailure("Missing or unreadable bundle icon") }

    // Exercise the same aliasing as /var and /private/var on every Mac.
    let alias = root.appendingPathComponent("alternate path")
    try files.createSymbolicLink(at: alias, withDestinationURL: unpacked)
    let requested = alias.appendingPathComponent(bundle.lastPathComponent)
    guard try sameBundle(requested, bundle), try !sameBundle(requested, root) else {
        throw TestFailure("Bundle identity check failed")
    }

    let photo = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
        .deletingLastPathComponent().appendingPathComponent("cross/WindowIcon.png")
    let workspace = NSWorkspace.shared
    let existing = Set(workspace.runningApplications.map(\.processIdentifier))
    let options = NSWorkspace.OpenConfiguration()
    options.createsNewApplicationInstance = true
    options.activates = false
    options.addsToRecentItems = false
    options.arguments = [photo.path]
    var launched: NSRunningApplication?
    var problem: Error?
    safeToRemove = false
    workspace.openApplication(at: requested, configuration: options) { launched = $0; problem = $1 }
    guard waitFor({ launched != nil || problem != nil }), let app = launched else {
        throw TestFailure(problem?.localizedDescription ?? "Launch timed out")
    }
    guard !existing.contains(app.processIdentifier), let actual = app.bundleURL,
          try sameBundle(actual, bundle) else { throw TestFailure("Unexpected process, leaving it alone") }

    let opened = waitFor { app.isTerminated || (app.isFinishedLaunching &&
        hasViewerWindow(app.processIdentifier, photo.lastPathComponent)) } && !app.isTerminated
    let quitRequested = !app.isTerminated && app.terminate()
    safeToRemove = waitFor { app.isTerminated }
    guard opened && quitRequested && safeToRemove else { throw TestFailure("Viewer launch or exit failed") }
    print("PASS signed archive, app icon, aliased bundle path, viewer window and clean exit")
}

do {
    guard CommandLine.arguments.count == 2 else {
        throw TestFailure("Usage: swift tests/macos-launch-test.swift <local release.zip>")
    }
    try checkRelease(CommandLine.arguments[1])
} catch {
    fputs("FAIL \(error)\n", stderr)
    exit(1)
}
