//
//  ScreenPrivacy.swift
//  leanring-buddy
//
//  What is left out of every screenshot Thambi takes:
//   - Thambi's own windows (as before);
//   - password managers, and any app the student adds to "Never capture";
//   - browser windows that say they are private (Firefox, Edge, Chrome and Brave mark the
//     window title; Safari does not, so Safari private windows can't be told apart);
//   - the whole app in front when a password field has the keyboard (macOS turns on secure
//     typing then, or the focused field says it is a password field).
//  Left-out windows are removed from the picture by the system before Thambi sees it.
//
//  Also here: "Erase everything", which removes all of Thambi's data from this Mac.
//

import AppKit
import ApplicationServices
import Carbon
import Foundation

nonisolated enum ScreenPrivacy {

    /// Password managers: never in a screenshot, whatever the list says.
    static let alwaysLeftOut: Set<String> = [
        "com.apple.Passwords", "com.apple.keychainaccess",
        "com.1password.1password", "com.agilebits.onepassword7", "com.agilebits.onepassword-osx",
        "com.bitwarden.desktop", "com.dashlane.dashlanephonefinal", "com.lastpass.LastPass",
        "org.keepassxc.keepassxc", "com.keepersecurity.passwordmanager", "me.proton.pass.electron",
    ]

    private static let listKey = "neverCaptureApps"
    private static let privateWindowsKey = "leaveOutPrivateWindows"

    /// Apps the student chose, as bundle identifiers.
    static var neverCapture: [String] {
        get { UserDefaults.standard.stringArray(forKey: listKey) ?? [] }
        set { UserDefaults.standard.set(Array(Set(newValue)).sorted(), forKey: listKey) }
    }

    static var leaveOutPrivateWindows: Bool {
        get { UserDefaults.standard.object(forKey: privateWindowsKey) as? Bool ?? true }
        set { UserDefaults.standard.set(newValue, forKey: privateWindowsKey) }
    }

    /// True for an app whose windows never go in a screenshot.
    static func isLeftOut(bundleID: String?, userList: [String]) -> Bool {
        guard let bundleID else { return false }
        return alwaysLeftOut.contains(bundleID) || userList.contains(bundleID)
    }

    /// Browsers that put "private" in the window title. Matched only for browser apps, so a
    /// document called "Private notes" in another app is not hidden by mistake.
    private static let browserMarkers: [String: [String]] = [
        "org.mozilla.firefox": ["Private Browsing"],
        "org.mozilla.firefoxdeveloperedition": ["Private Browsing"],
        "com.microsoft.edgemac": ["InPrivate"],
        "com.google.Chrome": ["Incognito"],
        "com.google.Chrome.canary": ["Incognito"],
        "com.brave.Browser": ["Private", "Tor"],
        "com.vivaldi.Vivaldi": ["Private"],
        "com.operasoftware.Opera": ["Private"],
    ]

    static func isPrivateBrowserWindow(bundleID: String?, title: String?) -> Bool {
        guard let bundleID, let title, let markers = browserMarkers[bundleID] else { return false }
        return markers.contains { title.localizedCaseInsensitiveContains($0) }
    }

    /// The note added to the screenshot's label, so the AI knows something was left out on purpose.
    static func leftOutNote(count: Int) -> String {
        count == 0 ? "" : " (\(count) private \(count == 1 ? "window was" : "windows were") left out of this picture)"
    }
}

// MARK: - What is on screen right now

extension ScreenPrivacy {
    /// True when a password field has the keyboard in any app.
    @MainActor static func isTypingPassword() -> Bool {
        if IsSecureEventInputEnabled() { return true }
        let systemWide = AXUIElementCreateSystemWide()
        var focused: CFTypeRef?
        guard AXUIElementCopyAttributeValue(systemWide, kAXFocusedUIElementAttribute as CFString, &focused) == .success,
              let element = focused, CFGetTypeID(element) == AXUIElementGetTypeID() else { return false }
        var subrole: CFTypeRef?
        AXUIElementCopyAttributeValue(element as! AXUIElement, kAXSubroleAttribute as CFString, &subrole)
        return (subrole as? String) == (kAXSecureTextFieldSubrole as String)
    }
}

// MARK: - Erase everything

@MainActor
enum ThambiErase {
    /// Removes every trace of Thambi's data from this Mac, then quits:
    /// the study library, notes, conversations, friends and chat history, settings, the access
    /// token and chat key in the Keychain, and the online friends profile on the server.
    /// The voice (a separate 98 MB download in "Thambi Voice") is kept unless `includingVoice`.
    static func eraseEverything(includingVoice: Bool) async {
        // Leave online friends first, while the access token still exists. If the server can't be
        // reached, ask: once the token is gone, the profile on the server can't be removed from here.
        if !(await OnlineChatStore.shared.leaveAndForget()) {
            let alert = NSAlert()
            alert.alertStyle = .warning
            alert.messageText = "Can't reach the Thambi server"
            alert.informativeText = "Your online friends profile (your name, friend list and any messages waiting for you) would stay on the server, and without your access token you couldn't remove it later. Try again when you are online, or ask whoever runs your Thambi server to remove it."
            alert.addButton(withTitle: "Cancel")
            alert.addButton(withTitle: "Erase this Mac anyway")
            NSApp.activate(ignoringOtherApps: true)
            guard alert.runModal() == .alertSecondButtonReturn else { return }
            await OnlineChatStore.shared.leaveAndForget(evenIfOffline: true)
        }
        // From here on nothing may write a setting or a Keychain item back while they are deleted:
        // not "last used", and not the screen switch.
        NetworkUseLog.close()
        ScreenEyeControl.shared.forget()
        for key in ThambiKeychain.KeyName.allCases { ThambiKeychain.delete(key) }

        let fileManager = FileManager.default
        let library = fileManager.homeDirectoryForCurrentUser.appendingPathComponent("Library", isDirectory: true)
        var folders = [
            StudyLibraryStore.baseDirectory,
            library.appendingPathComponent("Caches/com.dharoon.thambi", isDirectory: true),
            library.appendingPathComponent("HTTPStorages/com.dharoon.thambi", isDirectory: true),
            library.appendingPathComponent("WebKit/com.dharoon.thambi", isDirectory: true),
        ]
        if includingVoice {
            _ = ThambiShutdown.stopHelperProcesses(matching: ThambiShutdown.defaultHelperProcessPatterns())
            folders.append(PocketVoiceModel.voiceFolder)
        }
        // A save still queued would recreate the folder after it is deleted and bring data back.
        ThambiFiles.waitForWrites()
        for folder in folders { try? fileManager.removeItem(at: folder) }

        if let bundleID = Bundle.main.bundleIdentifier {
            UserDefaults.standard.removePersistentDomain(forName: bundleID)
            UserDefaults.standard.synchronize()
        }
        NSApp.terminate(nil)
    }

    /// Asks first, in plain words, then erases.
    static func confirmAndErase() {
        let alert = NSAlert()
        alert.alertStyle = .critical
        alert.messageText = "Erase everything Thambi keeps on this Mac?"
        alert.informativeText = "This deletes your study library, notes, saved conversations, flashcards, friends and messages, settings, your access token and your chat key, and removes you from online friends. Your own files (PDFs, slides) are not touched. This can't be undone. Thambi quits afterwards."
        alert.addButton(withTitle: "Erase everything")
        alert.addButton(withTitle: "Cancel")
        let voice = NSButton(checkboxWithTitle: "Also delete Thambi's voice (98 MB, downloads again if needed)", target: nil, action: nil)
        voice.state = .off
        alert.accessoryView = voice
        NSApp.activate(ignoringOtherApps: true)
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        Task { await eraseEverything(includingVoice: voice.state == .on) }
    }
}
