// The keys held to ask, to dictate and to clear the marks. Called from main.swift.

import AppKit

func checkHeldKeys() {
    typealias Keys = BuddyPushToTalkShortcut
    func flags(_ keys: NSEvent.ModifierFlags...) -> UInt64 { UInt64(NSEvent.ModifierFlags(keys).rawValue) }

    // macOS switched the listener off for a moment. What the keyboard says then decides whether a
    // recording goes on.
    check(Keys.isShortcutHeld(modifierFlagsRawValue: flags(.control, .option), isSpaceDown: false, option: .controlOption), "both keys still down: go on")
    check(!Keys.isShortcutHeld(modifierFlagsRawValue: flags(.control), isSpaceDown: false, option: .controlOption), "one key up: let go")
    check(!Keys.isShortcutHeld(modifierFlagsRawValue: 0, isSpaceDown: true, option: .shiftFunction), "Space means nothing to keys without it")
    check(Keys.isShortcutHeld(modifierFlagsRawValue: 0, isSpaceDown: true, option: .controlOptionSpace), "with Space in it, Space decides")
    check(!Keys.isShortcutHeld(modifierFlagsRawValue: flags(.control, .option), isSpaceDown: false, option: .controlOptionSpace), "Space up: let go")

    // Asked that way or told by an event, the answer is the same.
    let combinations: [NSEvent.ModifierFlags] = [[], [.control], [.option], [.shift], [.function], [.control, .option], [.shift, .control], [.shift, .function], [.control, .option, .shift], [.control, .option, .command]]
    for combination in combinations {
        let raw = UInt64(combination.rawValue)
        let isReleased = Keys.shortcutTransition(for: CGEventType.flagsChanged, keyCode: 0, modifierFlagsRawValue: raw, wasShortcutPreviouslyPressed: true) == .released
        check(isReleased != Keys.isShortcutHeld(modifierFlagsRawValue: raw, isSpaceDown: false), "the ask keys with \(raw)")
    }
    check(Keys.isDictationShortcutHeld(modifierFlagsRawValue: flags(.option, .command), option: .optionCommand)
        && !Keys.isDictationShortcutHeld(modifierFlagsRawValue: flags(.command), option: .optionCommand), "dictation keys")
}
