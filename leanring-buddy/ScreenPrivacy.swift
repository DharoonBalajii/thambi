//
//  ScreenPrivacy.swift
//  leanring-buddy
//
//  What is left out of every screenshot Thambi takes:
//   - Thambi's own windows (as before);
//   - password managers, and any app the student adds to "Never capture";
//   - browser windows that say they are private: Firefox, Edge, Chrome and Brave in the window
//     title, Safari in the name it gives the window for screen readers ("..., Private Browsing").
//     That name can be read with the Accessibility permission only. Without it, or if Safari
//     ever stops saying so, a private Safari window is not left out;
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
        guard let bundleID, let title else { return false }
        if safariApps.contains(bundleID) { return saysPrivateInSafari(title) }
        guard let markers = browserMarkers[bundleID] else { return false }
        return markers.contains { title.localizedCaseInsensitiveContains($0) }
    }

    // MARK: Safari

    static let safariApps: Set<String> = ["com.apple.Safari", "com.apple.SafariTechnologyPreview"]

    /// How Safari ends the name of a private window, in each of its languages: "Start Page, Private
    /// Browsing". The words are the ones in Safari 27.2. English is the same in Safari 18.6.
    private static let safariEndings = [
        ", Private Browsing", "، التصفح الخاص", ", navegació privada", ", anonymní procházení", ", privat browser",
        ", „Privates Surfen“", ", Ιδιωτική περιήγηση", ", navegación privada", " con navegación privada", ", yksityinen selaus",
        ", navigation privée", ", בגלישה פרטית", ", गोपनीय ब्राउज़िंग", ", privatno pretraživanje", ", privát böngészés",
        ", Penelusuran Pribadi", ", navigazione privata", "、プライベートブラウズ", ", 개인정보 보호 브라우징", ", Pelayaran Peribadi",
        ", privémodus", ", Privat nettlesing", ", przeglądanie prywatne", ", navegação privada", ", navigare privată",
        ", частный доступ", ", anonymné prezeranie", ", zasebno brskanje", ", privat surfning", ", Özel Dolaşma",
        ", приватний перегляд", ", Duyệt riêng tư", "，无痕浏览", "，「私密瀏覽」", "，私密瀏覽",
    ]
    /// Thai says it first.
    private static let safariBeginnings = ["ท่องเว็บแบบส่วนตัว"]
    /// A window without a page is called only that. In most languages these are the words above.
    private static let safariNames = ["تصفح خاص", "גלישה פרטית"]
    private static let marksAroundWords = CharacterSet(charactersIn: ",،、， \u{00A0}„“「」")

    /// True for the name of a private Safari window. A page can be called that too; its window is
    /// then left out for nothing, which does no harm.
    static func saysPrivateInSafari(_ name: String) -> Bool {
        // Marks for the direction of writing can stand anywhere and are not seen.
        let hidden = Set("\u{200E}\u{200F}\u{202A}\u{202B}\u{202C}\u{2066}\u{2067}\u{2068}\u{2069}".unicodeScalars)
        var plain = String.UnicodeScalarView()
        plain.append(contentsOf: name.unicodeScalars.filter { !hidden.contains($0) })
        let name = String(plain).trimmingCharacters(in: .whitespacesAndNewlines)
        func isSame(_ one: some StringProtocol, _ other: String) -> Bool { one.compare(other, options: .caseInsensitive) == .orderedSame }
        return safariEndings.contains { ending in
            isSame(name.suffix(ending.count), ending) || isSame(name, ending.trimmingCharacters(in: marksAroundWords))
        } || safariBeginnings.contains { name.hasPrefix($0) } || safariNames.contains(name)
    }

    struct SafariWindow: Equatable, Sendable {
        var id: UInt32
        var title: String?
        var frame: CGRect
    }

    /// Which of Safari's windows on the screen to leave out.
    /// - Parameter named: Where the windows are that Safari names as private.
    static func privateSafariWindows(_ windows: [SafariWindow], named: [CGRect]) -> Set<UInt32> {
        func isAt(_ one: CGRect, _ other: CGRect) -> Bool {
            abs(one.minX - other.minX) <= 2 && abs(one.minY - other.minY) <= 2 && abs(one.width - other.width) <= 2 && abs(one.height - other.height) <= 2
        }
        let found = windows.filter { window in window.title.map(saysPrivateInSafari) == true || named.contains { isAt($0, window.frame) } }
        // What belongs to such a window, like the list under the address field, is a window without a title.
        let parts = windows.filter { window in
            (window.title ?? "").isEmpty && found.contains { $0.frame.contains(CGPoint(x: window.frame.midX, y: window.frame.midY)) }
        }
        return Set((found + parts).map(\.id))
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

    /// Where the windows are that Safari names as private, from the top left of the main screen. None
    /// without the Accessibility permission.
    @MainActor static func framesNamedPrivate(inSafari process: pid_t) -> [CGRect] {
        let safari = AXUIElementCreateApplication(process)
        // A busy Safari must not hold up the question. The time counts for one element, not for all of them.
        AXUIElementSetMessagingTimeout(safari, 0.5)
        var found: CFTypeRef?
        guard AXUIElementCopyAttributeValue(safari, kAXWindowsAttribute as CFString, &found) == .success, let windows = found as? [AXUIElement] else { return [] }
        return windows.compactMap { window in
            AXUIElementSetMessagingTimeout(window, 0.5)
            var name: CFTypeRef?, position: CFTypeRef?, size: CFTypeRef?
            guard AXUIElementCopyAttributeValue(window, kAXTitleAttribute as CFString, &name) == .success, let name = name as? String, saysPrivateInSafari(name),
                  AXUIElementCopyAttributeValue(window, kAXPositionAttribute as CFString, &position) == .success,
                  AXUIElementCopyAttributeValue(window, kAXSizeAttribute as CFString, &size) == .success,
                  let position, let size, CFGetTypeID(position) == AXValueGetTypeID(), CFGetTypeID(size) == AXValueGetTypeID() else { return nil }
            var frame = CGRect.zero
            guard AXValueGetValue(position as! AXValue, .cgPoint, &frame.origin), AXValueGetValue(size as! AXValue, .cgSize, &frame.size) else { return nil }
            return frame
        }
    }
}

// MARK: - Erase everything

@MainActor
enum ThambiErase {
    /// From here until Thambi quits, no page may save what is typed in it.
    private(set) static var isErasing = false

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
        // Waited for here, because nothing below may wait: other work could run in between.
        if includingVoice { _ = await ThambiShutdown.run(ThambiShutdown.helperCommands()) }
        // From here on nothing may write a setting or a Keychain item back while they are deleted:
        // not "last used", not the waits, not the screen switch, and not a conversation whose answer ends just now.
        NetworkUseLog.close()
        isErasing = true
        PhoneSync.shared.close()
        StudyLibraryStore.shared.unsavedNote = nil
        StudyFocusTimer.shared.forget()
        TimingStore.close()
        ThambiUsageLog.close()
        ScreenEyeControl.shared.forget()
        SealedFiles.app.close()
        for key in ThambiKeychain.KeyName.allCases { ThambiKeychain.delete(key) }

        let fileManager = FileManager.default
        let library = fileManager.homeDirectoryForCurrentUser.appendingPathComponent("Library", isDirectory: true)
        var folders = [
            StudyLibraryStore.baseDirectory,
            library.appendingPathComponent("Caches/com.dharoon.thambi", isDirectory: true),
            library.appendingPathComponent("HTTPStorages/com.dharoon.thambi", isDirectory: true),
            library.appendingPathComponent("WebKit/com.dharoon.thambi", isDirectory: true),
        ]
        if includingVoice { folders.append(PocketVoiceModel.voiceFolder) }
        // A save still queued, or a file still being read, would recreate the folder after it is deleted
        // and bring data back.
        ThambiFiles.close()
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
            + (PhoneSync.shared.hasSent ? " " + PhoneSyncRules.erasingKeeps : "")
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
