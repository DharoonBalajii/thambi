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
            CommandGroup(after: .appInfo) {
                Button("Welcome to Thambi") { appDelegate.showOnboarding(fromStart: true) }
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
    private let onboardingWindowController = OnboardingWindowController()
    private let connectPhoneWindowController = ConnectPhoneWindowController()
    private var hasStarted = false

    /// Start-up in three steps. macOS draws the menu bar icon only when this function has returned, so
    /// the icon comes first, then what the student sees and speaks to, then the rest.
    func applicationDidFinishLaunching(_ notification: Notification) {
        #if DEBUG
        if ThambiTestRun.isActive { return }
        #endif
        // Before anything that could send: private mode may have to close something again.
        PrivateModeControl.shared.start(companionManager: companionManager)
        ThambiCrashReports.start()
        print("🎯 Thambi: Starting...")
        // "Sign in" in the menu bar panel opens setup at the account step.
        NotificationCenter.default.addObserver(forName: ThambiAccount.openSignInNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self else { return }
                self.onboardingWindowController.show(companionManager: self.companionManager, startAt: .cloud) { [weak self] in
                    self?.showMainWindow()
                }
            }
        }
        // "Connect phone" in the menu bar panel: the pairing code for the Thambi Phone app.
        NotificationCenter.default.addObserver(forName: ConnectPhoneWindowController.openNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.connectPhoneWindowController.show() }
        }
        print("🎯 Thambi: Version \(Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "unknown")")

        UserDefaults.standard.register(defaults: ["NSInitialToolTipDelay": 0])
        // Asking another app what is focused waits up to 6 seconds when that app hangs, long enough
        // for macOS to switch Thambi's keyboard listener off. Set on the system-wide element, this
        // limit holds for every accessibility question Thambi asks.
        AXUIElementSetMessagingTimeout(AXUIElementCreateSystemWide(), 0.5)
        #if DEBUG
        // Pictures of every surface for design work: nothing else starts.
        if DesignGalleryDebug.runIfAsked(companionManager: companionManager) { return }
        #endif
        Task.detached(priority: .utility) {
            ThambiPrivacy.secureDataDirectory()
            // Conversations and friends' messages that an older version left open.
            SealedFiles.app.sealOldFiles()
        }
        ThambiSettings.applyAppearance()

        menuBarPanelManager = MenuBarPanelManager(companionManager: companionManager)
        // On the screen once this turn of the main thread is over.
        DispatchQueue.main.async { TimingStore.startReached(.icon) }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.05) { [weak self] in
            MainActor.assumeIsolated { self?.startCompanion() }
        }
    }

    /// The buddy, its keys and the window.
    private func startCompanion() {
        hasStarted = true
        // LOCAL: API keys live in the Keychain. A thambi-keys.env file in Thambi's data folder, if present, is imported and deleted.
        let importedKeyCount = ThambiKeychain.importFromKeyFileIfPresent()
        if importedKeyCount > 0 { print("🔑 Imported \(importedKeyCount) API key(s) into the Keychain") }
        // Notes go to Notion by copy and paste now, so a Notion key from an older version is removed.
        if !UserDefaults.standard.bool(forKey: "notionKeyRemoved") {
            ThambiKeychain.delete(.notion)
            UserDefaults.standard.removeObject(forKey: "notionPageID")
            if !ThambiKeychain.isOffLimits { UserDefaults.standard.set(true, forKey: "notionKeyRemoved") }
        }

        // Thambi's voice runs inside the app: fetch it the first time, then load it.
        SystemSpeechTTSClient.warmUpNeuralVoice()

        companionManager.start()
        // First run: the welcome window. Later, if permissions were revoked, the panel opens.
        let showsWelcome = !companionManager.hasCompletedOnboarding && !Self.isDebugRun
        if !showsWelcome && !companionManager.allPermissionsGranted {
            menuBarPanelManager?.showPanelOnLaunch()
        }
        // Off the main thread, and a spoken question may need it at once.
        StudyLibraryStore.shared.loadIfNeeded()
        PhoneSync.shared.start()
        // Signed in, signed out or another account: a run finds out which.
        for name in [ThambiCloud.changedNotification, ThambiAccount.changedNotification] {
            NotificationCenter.default.addObserver(forName: name, object: nil, queue: .main) { _ in
                MainActor.assumeIsolated { PhoneSync.shared.sync(.launch) }
            }
        }
        NotificationCenter.default.addObserver(forName: .thambiShowMainWindow, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.showMainWindow() }
        }
        NotificationCenter.default.addObserver(forName: .thambiShowWhatLeaves, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.mainWindowController.show(.whatLeaves) }
        }
        NotificationCenter.default.addObserver(forName: .thambiShowPage, object: nil, queue: .main) { [weak self] note in
            let page = note.userInfo?["page"] as? MainWindowPage
            MainActor.assumeIsolated { self?.mainWindowController.show(page) }
        }
        // A drawing or 3D model a friend shared is drawn by the same panel Thambi's own drawings use.
        NotificationCenter.default.addObserver(forName: StudySocialStore.showDrawingNotification, object: nil, queue: .main) { [weak self] note in
            let source = note.userInfo?["source"] as? String ?? ""
            let file = note.userInfo?["file"] as? URL
            let buildsUp = note.userInfo?["buildsUp"] as? Bool ?? false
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
                if buildsUp { self?.companionManager.drawingPanelController.showPartByPart(drawing) }
                else { self?.companionManager.drawingPanelController.show(drawing) }
            }
        }
        if showsWelcome {
            showOnboarding(fromStart: false)
        } else {
            showMainWindow()
            // On the screen once this turn of the main thread is over.
            DispatchQueue.main.async { TimingStore.startReached(.window) }
        }
        #if DEBUG
        MainWindowDebug.runIfAsked(mainWindowController)
        #endif
        DispatchQueue.main.asyncAfter(deadline: .now() + 1) { [weak self] in
            MainActor.assumeIsolated { self?.startTheRest() }
        }
    }

    /// What nobody waits for in the first second: friends, reminders and routines, which read their
    /// files on the main thread.
    private func startTheRest() {
        _ = StudySocialStore.shared
        StudyReminder.shared.reschedule()
        StudySkillStore.shared.startRoutines()
    }

    func showMainWindow() {
        mainWindowController.show()
    }

    /// The welcome window. The study window opens when it closes, finished or not.
    func showOnboarding(fromStart: Bool) {
        onboardingWindowController.show(companionManager: companionManager, startAt: fromStart ? .welcome : nil) { [weak self] in
            self?.showMainWindow()
        }
    }

    /// Debug test runs (started with -ThambiDebug… arguments) keep the old start, straight to the window.
    private static var isDebugRun: Bool {
        #if DEBUG
        return CommandLine.arguments.contains { $0.hasPrefix("-ThambiDebug") }
        #else
        return false
        #endif
    }

    /// Clicking the Dock icon brings the study window back after it was closed.
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        // Opened twice in a row: the first start shows the right window itself.
        if !flag, hasStarted { showMainWindow() }
        return true
    }

    /// Closing the window keeps Thambi in the menu bar, ready to talk.
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { false }

    func applicationWillTerminate(_ notification: Notification) {
        companionManager.stop()
        if !ThambiErase.isErasing { StudyLibraryStore.shared.saveUnsavedNote() }
        // The minutes studied so far count.
        StudyFocusTimer.shared.stop()
        // Saves are queued off the main thread; without this, a change made just before
        // Command + Q never reaches the disk.
        // One that failed gets a last try.
        _ = ThambiFiles.finishWrites()
        SealedFiles.app.finish()
    }
}

extension Notification.Name {
    static let thambiShowMainWindow = Notification.Name("ThambiShowMainWindow")
    static let thambiShowLegalDocument = Notification.Name("ThambiShowLegalDocument")
    /// Opens the study window at "What leaves this Mac".
    static let thambiShowWhatLeaves = Notification.Name("ThambiShowWhatLeaves")
}
