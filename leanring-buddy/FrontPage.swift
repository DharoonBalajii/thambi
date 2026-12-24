//
//  FrontPage.swift
//  leanring-buddy
//
//  Which window is in front and where it is, without looking at the screen: marks belong to the
//  page they were drawn on, and go when it goes (`MarkPersistence`). Accessibility answers both, and
//  tells when either changes, so nothing here asks over and over. Titles and contents are not read.
//

import AppKit
import ApplicationServices
import Combine

@MainActor
enum FrontPage {
    /// What is in front now. Nil when it is Thambi himself, or when the app in front does not answer:
    /// then nothing is claimed about the page.
    static func now() -> MarkPage? {
        guard let app = NSWorkspace.shared.frontmostApplication, app.processIdentifier != ProcessInfo.processInfo.processIdentifier else { return nil }
        let element = AXUIElementCreateApplication(app.processIdentifier)
        AXUIElementSetMessagingTimeout(element, 0.25)
        let displays = screens()
        var found: CFTypeRef?
        switch AXUIElementCopyAttributeValue(element, kAXFocusedWindowAttribute as CFString, &found) {
        case .success:
            break
        case .noValue, .attributeUnsupported:
            // An app without a window, the desktop for example: the app itself is the page.
            return MarkPage(windowNumber: Int(app.processIdentifier), windowFrame: .zero, displays: displays)
        default:
            return nil
        }
        guard let found, CFGetTypeID(found) == AXUIElementGetTypeID() else { return nil }
        let window = found as! AXUIElement
        AXUIElementSetMessagingTimeout(window, 0.25)
        guard let place = value(kAXPositionAttribute, of: window), let size = value(kAXSizeAttribute, of: window) else { return nil }
        var origin = CGPoint.zero, extent = CGSize.zero
        guard AXValueGetValue(place, .cgPoint, &origin), AXValueGetValue(size, .cgSize, &extent) else { return nil }
        // Accessibility has no public window number. Two answers about one window are equal and have
        // the same hash, and that is all that is asked of it here.
        return MarkPage(windowNumber: Int(bitPattern: CFHash(window)), windowFrame: CGRect(origin: origin, size: extent), displays: displays)
    }

    /// The keyboard is in a text field or a document: an arrow or a space is typing there, also when
    /// the window fills the screen. Only the kind of the field is read, never what is in it.
    static var isTakingText: Bool {
        guard let app = NSWorkspace.shared.frontmostApplication else { return false }
        let element = AXUIElementCreateApplication(app.processIdentifier)
        AXUIElementSetMessagingTimeout(element, 0.25)
        var field: CFTypeRef?, role: CFTypeRef?
        guard AXUIElementCopyAttributeValue(element, kAXFocusedUIElementAttribute as CFString, &field) == .success,
              let field, CFGetTypeID(field) == AXUIElementGetTypeID(),
              AXUIElementCopyAttributeValue(field as! AXUIElement, kAXRoleAttribute as CFString, &role) == .success else { return false }
        return [kAXTextFieldRole, kAXTextAreaRole, kAXComboBoxRole].contains(role as? String)
    }

    private static func value(_ attribute: String, of element: AXUIElement) -> AXValue? {
        var found: CFTypeRef?
        guard AXUIElementCopyAttributeValue(element, attribute as CFString, &found) == .success, let found, CFGetTypeID(found) == AXValueGetTypeID() else { return nil }
        return (found as! AXValue)
    }

    /// The screens as accessibility counts: from the top left of the main one.
    private static func screens() -> [CGRect] {
        let top = NSScreen.screens.first?.frame.maxY ?? 0
        return NSScreen.screens.map { CGRect(x: $0.frame.minX, y: top - $0.frame.maxY, width: $0.frame.width, height: $0.frame.height) }
    }
}

/// Tells when another window comes to the front, or the one in front is moved or resized, or the
/// screens change. Only listens between `start` and `stop`. Kept for as long as the app runs.
@MainActor
final class FrontPageWatch {
    var onChange: ((MarkPage) -> Void)?

    private var isRunning = false
    private var notices: Set<AnyCancellable> = []
    private var observer: AXObserver?
    private var observedApp: pid_t = 0
    private var lookTask: Task<Void, Never>?
    private var triesLeft = 2

    func start() {
        guard !isRunning else { return }
        isRunning = true
        let workspace = NSWorkspace.shared.notificationCenter
        for notice in [workspace.publisher(for: NSWorkspace.didActivateApplicationNotification),
                       workspace.publisher(for: NSWorkspace.activeSpaceDidChangeNotification),
                       NotificationCenter.default.publisher(for: NSApplication.didChangeScreenParametersNotification)] {
            notice.receive(on: DispatchQueue.main).sink { [weak self] _ in self?.somethingChanged() }.store(in: &notices)
        }
        somethingChanged()
    }

    func stop() {
        guard isRunning else { return }
        isRunning = false
        notices = []
        lookTask?.cancel()
        lookTask = nil
        letGoOfApp()
    }

    /// A window that is dragged tells of every step. One look a moment later is enough for all of them.
    fileprivate func somethingChanged(after wait: Double = 0.1) {
        guard isRunning, lookTask == nil else { return }
        lookTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(wait * 1_000_000_000))
            guard !Task.isCancelled, let self else { return }
            lookTask = nil
            followFrontApp()
            if let page = FrontPage.now() {
                triesLeft = 2
                onChange?(page)
            } else if triesLeft > 0 {
                // An app that has only just come to the front may not answer yet.
                triesLeft -= 1
                somethingChanged(after: 0.4)
            } else {
                triesLeft = 2
            }
        }
    }

    private func followFrontApp() {
        guard let app = NSWorkspace.shared.frontmostApplication, app.processIdentifier != observedApp,
              app.processIdentifier != ProcessInfo.processInfo.processIdentifier else { return }
        letGoOfApp()
        var made: AXObserver?
        let told: AXObserverCallback = { _, _, _, watch in
            guard let watch else { return }
            // The observer's run loop source is on the main run loop, so this is the main thread.
            let watchAddress = UInt(bitPattern: watch)
            MainActor.assumeIsolated {
                guard let pointer = UnsafeRawPointer(bitPattern: watchAddress) else { return }
                Unmanaged<FrontPageWatch>.fromOpaque(pointer).takeUnretainedValue().somethingChanged()
            }
        }
        guard AXObserverCreate(app.processIdentifier, told, &made) == .success, let made else { return }
        let element = AXUIElementCreateApplication(app.processIdentifier)
        AXUIElementSetMessagingTimeout(element, 0.25)
        for name in [kAXFocusedWindowChangedNotification, kAXWindowMovedNotification, kAXWindowResizedNotification] {
            // An app that does not offer one of these still tells the others.
            _ = AXObserverAddNotification(made, element, name as CFString, Unmanaged.passUnretained(self).toOpaque())
        }
        CFRunLoopAddSource(CFRunLoopGetMain(), AXObserverGetRunLoopSource(made), .defaultMode)
        observer = made
        observedApp = app.processIdentifier
    }

    private func letGoOfApp() {
        if let observer { CFRunLoopRemoveSource(CFRunLoopGetMain(), AXObserverGetRunLoopSource(observer), .defaultMode) }
        observer = nil
        observedApp = 0
    }
}
