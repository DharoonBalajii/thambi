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

struct CompanionScreenCapture {
    let imageData: Data
    let label: String
    let isCursorScreen: Bool
    let displayWidthInPoints: Int
    let displayHeightInPoints: Int
    let displayFrame: CGRect
    let screenshotWidthInPixels: Int
    let screenshotHeightInPixels: Int
}

@MainActor
enum CompanionScreenCaptureUtility {

    /// Captures all connected displays as JPEG data, labeling each with
    /// whether the user's cursor is on that screen. This gives the AI
    /// full context across multiple monitors.
    /// `maxDimension` is the longer side in pixels. The AI bills an image by its area, so a
    /// smaller picture is cheaper; see ThambiSettings for the sizes used and why.
    /// Throws `ScreenEye.Closed` while the student has switched the screen off, also when they do so
    /// halfway: a picture taken a moment earlier is dropped, not returned.
    static func captureAllScreensAsJPEG(maxDimension: Int = ThambiSettings.questionScreenshotMaxDimension) async throws -> [CompanionScreenCapture] {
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
        let privateWindows = content.windows.filter { window in
            let bundleID = window.owningApplication?.bundleIdentifier
            guard bundleID != ownBundleIdentifier else { return false }
            if ScreenPrivacy.isLeftOut(bundleID: bundleID, userList: userList) { return true }
            if leaveOutPrivate && ScreenPrivacy.isPrivateBrowserWindow(bundleID: bundleID, title: window.title) { return true }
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

        // Sort displays so the cursor screen is always first
        let sortedDisplays = content.displays.sorted { displayA, displayB in
            let frameA = nsScreenByDisplayID[displayA.displayID]?.frame ?? displayA.frame
            let frameB = nsScreenByDisplayID[displayB.displayID]?.frame ?? displayB.frame
            let aContainsCursor = frameA.contains(mouseLocation)
            let bContainsCursor = frameB.contains(mouseLocation)
            if aContainsCursor != bContainsCursor { return aContainsCursor }
            return false
        }

        var capturedScreens: [CompanionScreenCapture] = []

        for (displayIndex, display) in sortedDisplays.enumerated() {
            // Use NSScreen.frame (AppKit coordinates, bottom-left origin) so
            // displayFrame is in the same coordinate system as NSEvent.mouseLocation
            // and the overlay window's screenFrame in BlueCursorView.
            let displayFrame = nsScreenByDisplayID[display.displayID]?.frame
                ?? CGRect(x: display.frame.origin.x, y: display.frame.origin.y,
                          width: CGFloat(display.width), height: CGFloat(display.height))
            let isCursorScreen = displayFrame.contains(mouseLocation)

            let filter = SCContentFilter(display: display, excludingWindows: hiddenWindows)
            let privateOnThisDisplay = privateWindows.filter { $0.isOnScreen && display.frame.intersects($0.frame) }.count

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
            let cgImage = try await SCScreenshotManager.captureImage(
                contentFilter: filter,
                configuration: configuration
            )

            guard let jpegData = NSBitmapImageRep(cgImage: cgImage)
                    .representation(using: .jpeg, properties: [.compressionFactor: 0.8]) else {
                continue
            }

            let screenLabel: String
            if sortedDisplays.count == 1 {
                screenLabel = "user's screen (cursor is here)"
            } else if isCursorScreen {
                screenLabel = "screen \(displayIndex + 1) of \(sortedDisplays.count) — cursor is on this screen (primary focus)"
            } else {
                screenLabel = "screen \(displayIndex + 1) of \(sortedDisplays.count) — secondary screen"
            }

            capturedScreens.append(CompanionScreenCapture(
                imageData: jpegData,
                label: screenLabel + ScreenPrivacy.leftOutNote(count: privateOnThisDisplay),
                isCursorScreen: isCursorScreen,
                displayWidthInPoints: Int(displayFrame.width),
                displayHeightInPoints: Int(displayFrame.height),
                displayFrame: displayFrame,
                screenshotWidthInPixels: configuration.width,
                screenshotHeightInPixels: configuration.height
            ))
        }

        guard !capturedScreens.isEmpty else {
            throw NSError(domain: "CompanionScreenCapture", code: -2,
                          userInfo: [NSLocalizedDescriptionKey: "Failed to capture any screen"])
        }

        try ScreenEyeControl.shared.requireOpen()
        return capturedScreens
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
