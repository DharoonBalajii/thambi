//
//  PrivateModeControl.swift
//  leanring-buddy
//
//  Holds private mode: the one switch, what was open before, and the words for the student. The
//  decisions are in PrivateMode.swift; what each part really does is handed in as a `Part`
//  (PrivateModeParts.swift), so the tests can use parts of their own.
//
//  Private mode changes the settings themselves and keeps no second copy, so every single switch
//  shows as closed while it is on. The door (NetworkGate.swift) reads the same saved text and
//  refuses on its own, in case a setting was changed behind Thambi's back.
//

import Combine
import Foundation

@MainActor
final class PrivateModeControl: ObservableObject {

    static let shared = PrivateModeControl(
        load: { NetworkSettings.privateModeText },
        save: { UserDefaults.standard.set($0, forKey: NetworkSettings.privateModeKey) }
    )

    /// One thing private mode closes. Both closures must be safe to call again and again.
    struct Part {
        /// Whether it may send, or see, right now.
        let isOpen: () -> Bool
        let setOpen: (Bool) -> Void
    }

    @Published private(set) var isOn: Bool
    /// What just happened, when the student did not press this switch: "Private mode is now off
    /// because you turned on online friends."
    @Published var notice: String?

    private var parts: [PrivateMode.Item: Part] = [:]
    private let load: () -> String?
    private let save: (String) -> Void
    /// True while private mode itself opens and closes things, so its own changes are never taken
    /// for the student's.
    private var isApplying = false

    init(load: @escaping () -> String?, save: @escaping (String) -> Void) {
        self.load = load
        self.save = save
        isOn = PrivateMode.read(load()).state.isOn
    }

    func isOpen(_ item: PrivateMode.Item) -> Bool { parts[item]?.isOpen() ?? false }

    /// Connects the parts, and closes again whatever private mode should have closed: Thambi may
    /// have stopped halfway, or the saved text may be damaged. Called at launch, before anything
    /// that could send starts.
    func start(_ parts: [PrivateMode.Item: Part]) {
        self.parts = parts
        let (state, wasDamaged) = PrivateMode.read(load())
        isOn = state.isOn
        guard state.isOn else { return }
        if wasDamaged {
            save(PrivateMode.text(for: state))
            notice = PrivateMode.couldNotRead
        }
        apply(Set(PrivateMode.Item.allCases), open: false)
    }

    /// The private mode switch itself.
    func setOn(_ on: Bool) {
        let state = PrivateMode.read(load()).state
        notice = nil
        guard on != state.isOn else {
            isOn = state.isOn
            return
        }
        if on {
            // Saved first: if Thambi stops before everything is closed, the next launch closes the rest.
            save(PrivateMode.text(for: PrivateMode.switchedOn(state, openNow: Set(parts.filter { $0.value.isOpen() }.keys))))
            isOn = true
            apply(Set(PrivateMode.Item.allCases), open: false)
        } else {
            leave(reopening: PrivateMode.reopened(bySwitchingOff: state))
        }
    }

    /// One of the single switches on the page or in the panel.
    func set(_ item: PrivateMode.Item, open: Bool) {
        if open { opened(item) }
        parts[item]?.setOpen(open)
        // Not every part tells its own views, and both the page and the panel show it.
        objectWillChange.send()
    }

    /// The student opened one thing by hand, anywhere in Thambi: private mode ends. Call it before
    /// the thing starts, because the door is shut until then.
    func opened(_ item: PrivateMode.Item) {
        guard !isApplying else { return }
        let state = PrivateMode.read(load()).state
        guard state.isOn else { return }
        leave(reopening: PrivateMode.reopened(byOpening: item, in: state))
        notice = PrivateMode.endedNotice(byOpening: item, in: state)
    }

    /// Off is saved first, because the door refuses everything here until it is.
    private func leave(reopening items: Set<PrivateMode.Item>) {
        save(PrivateMode.text(for: .off))
        isOn = false
        apply(items, open: true)
    }

    private func apply(_ items: Set<PrivateMode.Item>, open: Bool) {
        isApplying = true
        defer { isApplying = false }
        for item in PrivateMode.Item.allCases where items.contains(item) { parts[item]?.setOpen(open) }
    }
}
