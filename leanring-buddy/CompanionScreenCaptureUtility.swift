//
//  CompanionScreenCaptureUtility.swift
//  leanring-buddy
//
//  Standalone screenshot capture for the companion voice flow.
//  Decoupled from the legacy ScreenshotManager so the companion mode
//  can capture screenshots independently without session state.
//
//  This is the only file that asks macOS for a picture of the screen, or for the list of its
//  windows. While the student has switched off "Thambi can see my screen" it refuses here, before
//  anything is asked, so no caller can get round the switch. The rule tests fail if another file
//  uses the screen capture APIs.
//

import AppKit
import ScreenCaptureKit

struct CompanionScreenCapture: Sendable {
    let imageData: Data
    let displayID: CGDirectDisplayID
    /// Windows left out for privacy. The AI is told how many, never which.
    let privateWindowsLeftOut: Int
    let isCursorScreen: Bool
    let displayWidthInPoints: Int
    let displayHeightInPoints: Int
    let displayFrame: CGRect
    let screenshotWidthInPixels: Int
    let screenshotHeightInPixels: Int

    /// What the AI is told about this picture, at its place in the list that is sent.
    func label(at position: Int, of count: Int) -> String {
        ScreenChoice.label(position: position, of: count, hasPointer: isCursorScreen) + ScreenPrivacy.leftOutNote(count: privateWindowsLeftOut)
    }
}

@MainActor
enum CompanionScreenCaptureUtility {

    /// The displays to take, in the order wanted, and the one the pointer was on when they were
    /// chosen. The others are not looked at.
    struct Chosen {
        var displays: [CGDirectDisplayID]
        var pointer: CGDirectDisplayID?
    }

    /// Takes the chosen displays, or all connected ones with the pointer's first, side by side.
    /// `maxDimension` is the longer side in pixels. The AI bills an image by its area, so a
    /// smaller picture is cheaper; see ThambiSettings for the sizes used and why.
    /// Throws `ScreenEye.Closed` while the student has switched the screen off, also when they do so
    /// halfway: a picture taken a moment earlier is dropped, not returned.
    static func captureScreensAsJPEG(_ chosen: Chosen? = nil, maxDimension: Int = ThambiSettings.questionScreenshotMaxDimension) async throws -> [CompanionScreenCapture] {
        try ScreenEyeControl.shared.requireOpen()
        let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)

        guard !content.displays.isEmpty else {
            throw NSError(domain: "CompanionScreenCapture", code: -1,
                          userInfo: [NSLocalizedDescriptionKey: "No display available for capture"])
        }

        let mouseLocation = NSEvent.mouseLocation

        // Exclude all windows belonging to this app so the AI sees
        // only the user's content, not our overlays or panels.
        let ownBundleIdentifier = Bundle.main.bundleIdentifier
        let ownAppWindows = content.windows.filter { window in
            window.owningApplication?.bundleIdentifier == ownBundleIdentifier
        }
        // Privacy: password managers, apps on the never-capture list, private browser windows,
        // and the app in front while a password is being typed. See ScreenPrivacy.
        let userList = ScreenPrivacy.neverCapture
        let leaveOutPrivate = ScreenPrivacy.leaveOutPrivateWindows
        let frontAppPID = ScreenPrivacy.isTypingPassword() ? NSWorkspace.shared.frontmostApplication?.processIdentifier : nil
        let safariWindows = leaveOutPrivate ? content.windows.filter { ScreenPrivacy.safariApps.contains($0.owningApplication?.bundleIdentifier ?? "") } : []
        let privateInSafari = ScreenPrivacy.privateSafariWindows(
            safariWindows.map { .init(id: $0.windowID, title: $0.title, frame: $0.frame) },
            named: Set(safariWindows.compactMap { $0.owningApplication?.processID }).flatMap { ScreenPrivacy.framesNamedPrivate(inSafari: $0) }
        )
        let privateWindows = content.windows.filter { window in
            let bundleID = window.owningApplication?.bundleIdentifier
            guard bundleID != ownBundleIdentifier else { return false }
            if ScreenPrivacy.isLeftOut(bundleID: bundleID, userList: userList) { return true }
            if leaveOutPrivate && ScreenPrivacy.isPrivateBrowserWindow(bundleID: bundleID, title: window.title) { return true }
            if privateInSafari.contains(window.windowID) { return true }
            if let frontAppPID, window.owningApplication?.processID == frontAppPID { return true }
            return false
        }
        let hiddenWindows = ownAppWindows + privateWindows

        // Build a lookup from display ID to NSScreen so we can use AppKit-coordinate
        // frames instead of CG-coordinate frames. NSEvent.mouseLocation and NSScreen.frame
        // both use AppKit coordinates (bottom-left origin), while SCDisplay.frame uses
        // Core Graphics coordinates (top-left origin). On multi-display setups, the Y
        // origins differ for secondary displays, which breaks cursor-contains checks
        // and downstream coordinate conversions.
        var nsScreenByDisplayID: [CGDirectDisplayID: NSScreen] = [:]
        for screen in NSScreen.screens {
            if let screenNumber = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? CGDirectDisplayID {
                nsScreenByDisplayID[screenNumber] = screen
            }
        }

        /// Use NSScreen.frame (AppKit coordinates, bottom-left origin) so it is in the same
        /// coordinate system as NSEvent.mouseLocation and the overlay window's screenFrame.
        func frame(of display: SCDisplay) -> CGRect {
            nsScreenByDisplayID[display.displayID]?.frame
                ?? CGRect(x: display.frame.origin.x, y: display.frame.origin.y, width: CGFloat(display.width), height: CGFloat(display.height))
        }
        func hasPointer(_ display: SCDisplay) -> Bool {
            chosen.map { $0.pointer == display.displayID } ?? frame(of: display).contains(mouseLocation)
        }
        // The one with the pointer first, unless an order was chosen.
        let displays = chosen.map { chosen in chosen.displays.compactMap { id in content.displays.first { $0.displayID == id } } }
            ?? content.displays.filter(hasPointer) + content.displays.filter { !hasPointer($0) }

        // Side by side: with two screens the second one costs no extra time.
        let pictures = try await withThrowingTaskGroup(of: (Int, CompanionScreenCapture?).self) { group in
            for (index, display) in displays.enumerated() {
                let displayFrame = frame(of: display), isCursorScreen = hasPointer(display)
                let privateOnThisDisplay = privateWindows.filter { $0.isOnScreen && display.frame.intersects($0.frame) }.count
                group.addTask { @MainActor in
                    let filter = SCContentFilter(display: display, excludingWindows: hiddenWindows)
                    let configuration = SCStreamConfiguration()
                    let aspectRatio = CGFloat(display.width) / CGFloat(display.height)
                    if display.width >= display.height {
                        configuration.width = maxDimension
                        configuration.height = Int(CGFloat(maxDimension) / aspectRatio)
                    } else {
                        configuration.height = maxDimension
                        configuration.width = Int(CGFloat(maxDimension) * aspectRatio)
                    }

                    try ScreenEyeControl.shared.requireOpen()
                    let picture = try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: configuration)
                    guard let jpeg = await jpegData(of: picture) else { return (index, nil) }
                    return (index, CompanionScreenCapture(
                        imageData: jpeg,
                        displayID: display.displayID,
                        privateWindowsLeftOut: privateOnThisDisplay,
                        isCursorScreen: isCursorScreen,
                        displayWidthInPoints: Int(displayFrame.width),
                        displayHeightInPoints: Int(displayFrame.height),
                        displayFrame: displayFrame,
                        screenshotWidthInPixels: configuration.width,
                        screenshotHeightInPixels: configuration.height
                    ))
                }
            }
            var pictures = [CompanionScreenCapture?](repeating: nil, count: displays.count)
            for try await (index, picture) in group { pictures[index] = picture }
            return pictures.compactMap { $0 }
        }

        guard !pictures.isEmpty else {
            throw NSError(domain: "CompanionScreenCapture", code: -2,
                          userInfo: [NSLocalizedDescriptionKey: "Failed to capture any screen"])
        }

        try ScreenEyeControl.shared.requireOpen()
        return pictures
    }

    /// Turning a picture into JPEG takes a few hundredths of a second, away from the main thread.
    private static func jpegData(of picture: CGImage) async -> Data? {
        await Task.detached(priority: .userInitiated) {
            NSBitmapImageRep(cgImage: picture).representation(using: .jpeg, properties: [.compressionFactor: 0.8])
        }.value
    }

    /// Takes one tiny picture to bring up the macOS question about screen content, and says whether
    /// a real picture came back (an empty one means the student said no). Nothing is kept.
    static func checkScreenContentPermission() async throws -> Bool {
        try ScreenEyeControl.shared.requireOpen()
        let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
        guard let display = content.displays.first else { return false }
        let filter = SCContentFilter(display: display, excludingWindows: [])
        let config = SCStreamConfiguration()
        config.width = 320
        config.height = 240
        try ScreenEyeControl.shared.requireOpen()
        let image = try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
        let didCapture = image.width > 0 && image.height > 0
        print("🔑 Screen content capture result — width: \(image.width), height: \(image.height), didCapture: \(didCapture)")
        return didCapture
    }
}
