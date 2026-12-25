//
//  MouseFollower.swift
//  leanring-buddy
//
//  Tells the overlay where the pointer is, sixty times a second while it moves and not at all while
//  it is still. macOS tells Thambi about every move over other apps; that wakes it. Moves inside
//  Thambi's own windows are not told reliably, and those over one of its open menus not at all, so
//  while the pointer is there it looks ten times a second instead of sleeping.
//

import AppKit

@MainActor
final class MouseFollower {
    static let shared = MouseFollower()

    private enum Pace: Double {
        case following = 0.016
        case looking = 0.1
    }

    /// Still for this long, and it goes to sleep.
    private static let stillFor = 0.3

    private var followers: [UUID: (CGPoint) -> Void] = [:]
    private var timer: Timer?
    private var pace: Pace?
    private var place = CGPoint.zero
    private var movedAt = 0.0
    private var isMenuOpen = false
    private var monitors: [Any] = []
    private var observers: [NSObjectProtocol] = []

    /// `onMove` is called with the pointer's place on the screens (AppKit, from the bottom left),
    /// now and whenever it has moved.
    func follow(_ onMove: @escaping (CGPoint) -> Void) -> UUID {
        let id = UUID()
        followers[id] = onMove
        onMove(NSEvent.mouseLocation)
        if monitors.isEmpty { listen() }
        wake()
        return id
    }

    func stopFollowing(_ id: UUID) {
        followers[id] = nil
        guard followers.isEmpty else { return }
        sleep()
        monitors.forEach(NSEvent.removeMonitor)
        monitors = []
        observers.forEach(NotificationCenter.default.removeObserver)
        observers = []
        isMenuOpen = false
    }

    private func listen() {
        let moves: NSEvent.EventTypeMask = [.mouseMoved, .leftMouseDragged, .rightMouseDragged, .otherMouseDragged]
        if let elsewhere = NSEvent.addGlobalMonitorForEvents(matching: moves, handler: { [weak self] _ in self?.wake() }) { monitors.append(elsewhere) }
        if let inside = NSEvent.addLocalMonitorForEvents(matching: moves, handler: { [weak self] event in self?.wake(); return event }) { monitors.append(inside) }
        // One of Thambi's windows may have come up under the pointer, or gone.
        for name in [NSApplication.didBecomeActiveNotification, NSApplication.didResignActiveNotification, NSWindow.didChangeOcclusionStateNotification] {
            observers.append(NotificationCenter.default.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.wake() }
            })
        }
        // An open menu takes every event for itself, and can be up while another app is in front.
        for (name, isOpen) in [(NSMenu.didBeginTrackingNotification, true), (NSMenu.didEndTrackingNotification, false)] {
            observers.append(NotificationCenter.default.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated {
                    self?.isMenuOpen = isOpen
                    self?.wake()
                }
            })
        }
    }

    private func wake() {
        movedAt = MarkClock.now
        run(at: .following)
    }

    private func sleep() {
        timer?.invalidate()
        timer = nil
        pace = nil
    }

    private func run(at newPace: Pace) {
        guard pace != newPace else { return }
        timer?.invalidate()
        pace = newPace
        let timer = Timer(timeInterval: newPace.rawValue, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.look() }
        }
        // Let macOS batch the wake-ups a little; it can't be seen, and is kinder to the battery.
        timer.tolerance = newPace.rawValue / 4
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
    }

    private func look() {
        let now = NSEvent.mouseLocation
        if now != place {
            place = now
            movedAt = MarkClock.now
            run(at: .following)
            followers.values.forEach { $0(now) }
        } else if MarkClock.now - movedAt > Self.stillFor {
            if isInsideThambi { run(at: .looking) } else { sleep() }
        }
    }

    private var isInsideThambi: Bool {
        NSApp.isActive || isMenuOpen || NSApp.window(withWindowNumber: NSWindow.windowNumber(at: place, belowWindowWithWindowNumber: 0)) != nil
    }
}
