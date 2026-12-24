//
//  ScreenEyeStorage.swift
//  leanring-buddy
//
//  Where "Thambi can see my screen" is saved on this Mac, and the one switch the app uses.
//
//  The switch is no secret. It is in the Keychain because an ordinary settings file, or a
//  `defaults write` from a script, is much easier for something else to change behind the student's
//  back. A key file (thambi-keys.env) can't bring it either: see ThambiKeychain.
//

import Foundation

@MainActor
final class KeychainScreenEyeStorage: ScreenEyeStorage {

    private enum SettingsKey {
        static let introduced = "screenEyeIntroduced"
        static let unsavedOff = "screenEyeUnsavedOff"
        static let closedLineSaid = "screenEyeClosedLineSaid"
    }

    private var settings: UserDefaults { .standard }

    func readText() -> ScreenEye.Stored {
        // Test runs of a Debug build leave the installed app's Keychain alone: closed for now.
        guard !ThambiKeychain.isOffLimits else { return .unavailable }
        switch ThambiKeychain.lookup(.savedScreenEye) {
        case .found(let text): return .text(text)
        case .missing: return .missing
        case .unavailable: return .unavailable
        }
    }

    func writeText(_ text: String) -> Bool { ThambiKeychain.save(text, for: .savedScreenEye) }

    var isIntroduced: Bool {
        get { settings.bool(forKey: SettingsKey.introduced) }
        set { set(newValue ? true : nil, for: SettingsKey.introduced) }
    }

    var unsavedOff: String? {
        get { settings.string(forKey: SettingsKey.unsavedOff) }
        set { set(newValue, for: SettingsKey.unsavedOff) }
    }

    var isClosedLineSaid: Bool {
        get { settings.bool(forKey: SettingsKey.closedLineSaid) }
        set { set(newValue ? true : nil, for: SettingsKey.closedLineSaid) }
    }

    private func set(_ value: Any?, for key: String) {
        // A test run's clicks must not follow the student into the real app.
        guard !ThambiKeychain.isOffLimits else { return }
        if let value { settings.set(value, forKey: key) } else { settings.removeObject(forKey: key) }
    }
}

extension ScreenEyeControl {
    static let shared = ScreenEyeControl(storage: KeychainScreenEyeStorage())
}
