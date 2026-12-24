//
//  CompanionManager+ScreenEye.swift
//  leanring-buddy
//
//  What changes around the buddy when "Thambi can see my screen" is switched off or on.
//  Whether anything may look at the screen is not decided here: whatever looks asks
//  ScreenEyeControl itself.
//

import Combine
import Foundation
import SwiftUI

extension CompanionManager {

    func bindScreenEye() {
        screenEyeCancellable = ScreenEyeControl.shared.$state
            .dropFirst()
            .receive(on: DispatchQueue.main)
            .sink { [weak self] state in self?.screenEyeDidChange(to: state) }
    }

    private func screenEyeDidChange(to state: ScreenEye.State) {
        print("👁️ \(state == .on ? ScreenEye.title : ScreenEye.closedStatus)")
        // The panel's list of missing permissions depends on the switch.
        objectWillChange.send()
        if state != .on { letGoOfTheScreen() }
        showOverlayIfReady()
    }

    /// Everything that came from looking at the screen goes: Thambi's marks, the student's own
    /// circles, a task in progress, the text of the PDF that was open. The buddy flies home from
    /// what it was pointing at. An answer that is being spoken goes on, without pointing.
    private func letGoOfTheScreen() {
        studentSketchController.end()
        clearStudentSketches()
        clearScreenMarks()
        clearDetectedElementLocation()
        pendingSpeechSyncedPointTargetCount = 0
        stopComputerControl()
        openDocumentContext = nil
    }

    /// Pictures of all screens for a question, or none while the screen is switched off.
    func screenCapturesForQuestion() async throws -> [CompanionScreenCapture] {
        do {
            return try await CompanionScreenCaptureUtility.captureAllScreensAsJPEG()
        } catch is ScreenEye.Closed {
            print("👁️ The screen is switched off: answering from the words alone")
            return []
        }
    }

    /// Shows the buddy once setup is finished and nothing is missing, if it is not there already.
    func showOverlayIfReady() {
        guard hasCompletedOnboarding, allPermissionsGranted, !isOverlayVisible, isThambiCursorEnabled else { return }
        overlayWindowManager.hasShownOverlayBefore = true
        overlayWindowManager.showOverlay(onScreens: NSScreen.screens, companionManager: self)
        isOverlayVisible = true
    }
}

/// Closes the eyes of every Thambi inside while "Thambi can see my screen" is off.
private struct ScreenEyeLook: ViewModifier {
    @ObservedObject private var screenEye = ScreenEyeControl.shared

    func body(content: Content) -> some View {
        content.environment(\.thambiEyesClosed, screenEye.isClosed)
    }
}

extension View {
    func followsScreenEye() -> some View { modifier(ScreenEyeLook()) }
}
