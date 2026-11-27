//
//  leanring_buddyApp.swift
//  leanring-buddy
//
//  Thambi is a full Mac app: a study window (Ask, Library, Notes) with a Dock icon, plus the
//  always-available buddy in the menu bar that you talk to while you work.
//

import SwiftUI

@main
struct leanring_buddyApp: App {
    @NSApplicationDelegateAdaptor(CompanionAppDelegate.self) var appDelegate

    var body: some Scene {
        // The study window is an AppKit window managed by the AppDelegate. Settings (⌘,) shows
        // the same controls as the menu bar panel.
        Settings {
            CompanionPanelView(companionManager: appDelegate.companionManager)
                .frame(width: 340)
        }
        .commands {
            CommandGroup(replacing: .newItem) {
                Button("Thambi Window") { appDelegate.showMainWindow() }
                    .keyboardShortcut("0", modifiers: .command)
            }
        }
    }
}

#if DEBUG
/// Xcode starts the app to run its tests inside it. Then nothing else starts: no Keychain, no
/// microphone, no windows, no library.
nonisolated enum ThambiTestRun {
    static let isActive = ProcessInfo.processInfo.environment["XCTestConfigurationFilePath"] != nil
}
#endif

/// Manages the companion lifecycle: creates the menu bar panel and starts
/// the companion voice pipeline on launch.
@MainActor
final class CompanionAppDelegate: NSObject, NSApplicationDelegate {
    private var menuBarPanelManager: MenuBarPanelManager?
    let companionManager = CompanionManager()
    private let mainWindowController = MainWindowController()
    private let voiceServerLauncher = VoiceServerLauncher()

    func applicationDidFinishLaunching(_ notification: Notification) {
        #if DEBUG
        if ThambiTestRun.isActive { return }
        #endif
        print("🎯 Thambi: Starting...")
        print("🎯 Thambi: Version \(Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "unknown")")

        UserDefaults.standard.register(defaults: ["NSInitialToolTipDelay": 0])
        DS.Typeface.register()
        #if DEBUG
        // Pictures of every surface for design work: nothing else starts.
        if DesignGalleryDebug.runIfAsked(companionManager: companionManager) { return }
        #endif
        Task.detached(priority: .utility) { ThambiPrivacy.secureDataDirectory() }
        ThambiSettings.applyAppearance()

        // LOCAL: API keys live in the Keychain. A ~/clicky/thambi-keys.env file, if present, is imported and deleted.
        let importedKeyCount = ThambiKeychain.importFromKeyFileIfPresent()
        if importedKeyCount > 0 { print("🔑 Imported \(importedKeyCount) API key(s) into the Keychain") }

        // LOCAL: opening Thambi also starts its local voice; quitting stops it.
        voiceServerLauncher.startIfNeeded()


        menuBarPanelManager = MenuBarPanelManager(companionManager: companionManager)
        companionManager.start()
        // Auto-open the panel if the user still needs to do something:
        // either they haven't onboarded yet, or permissions were revoked.
        if !companionManager.hasCompletedOnboarding || !companionManager.allPermissionsGranted {
            menuBarPanelManager?.showPanelOnLaunch()
        }
        StudyLibraryStore.shared.loadIfNeeded()
        NotificationCenter.default.addObserver(forName: .thambiShowMainWindow, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.showMainWindow() }
        }
        // A drawing or 3D model a friend shared is drawn by the same panel Thambi's own drawings use.
        NotificationCenter.default.addObserver(forName: StudySocialStore.showDrawingNotification, object: nil, queue: .main) { [weak self] note in
            let source = note.userInfo?["source"] as? String ?? ""
            let file = note.userInfo?["file"] as? URL
            MainActor.assumeIsolated {
                if let file {
                    if ThambiModels.load(file) != nil {
                        self?.companionManager.drawingPanelController.show(.init(title: file.deletingPathExtension().lastPathComponent, content: .file(file)))
                    } else {
                        let alert = NSAlert()
                        alert.messageText = "That 3D model couldn't be opened"
                        alert.informativeText = "Thambi reads USDZ, OBJ, STL and PLY files up to 80 MB."
                        alert.runModal()
                    }
                    return
                }
                guard let drawing = ThambiDrawing.parse(source) else { return }
                self?.companionManager.drawingPanelController.show(drawing)
            }
        }
        _ = StudySocialStore.shared
        StudyReminder.shared.reschedule()
        StudySkillStore.shared.startRoutines()
        showMainWindow()
        #if DEBUG
        MainWindowDebug.runIfAsked(mainWindowController)
        #endif
    }

    func showMainWindow() {
        mainWindowController.show()
    }

    /// Clicking the Dock icon brings the study window back after it was closed.
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        if !flag { showMainWindow() }
        return true
    }

    /// Closing the window keeps Thambi in the menu bar, ready to talk.
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { false }

    func applicationWillTerminate(_ notification: Notification) {
        companionManager.stop()
        voiceServerLauncher.stop()
    }
}

extension Notification.Name {
    static let thambiShowMainWindow = Notification.Name("ThambiShowMainWindow")
    static let thambiShowLegalDocument = Notification.Name("ThambiShowLegalDocument")
}
