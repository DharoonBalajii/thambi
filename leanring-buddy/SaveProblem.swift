//
//  SaveProblem.swift
//  leanring-buddy
//
//  Says in the study window that something could not be saved, for as long as that is so. What was
//  not saved is still in memory (`ThambiFiles.unsaved`), so freeing some space and trying again
//  loses nothing.
//

import Combine
import SwiftUI

@MainActor
final class SaveProblem: ObservableObject {
    static let shared = SaveProblem()

    /// What was being saved when it went wrong. Nil once everything is on the disk.
    @Published private(set) var lastSaveError: ThambiFiles.Kind?
    @Published private(set) var isTrying = false
    private var observer: NSObjectProtocol?

    private init() {
        observer = NotificationCenter.default.addObserver(forName: ThambiFiles.lastSaveErrorChanged, object: nil, queue: .main) { [weak self] note in
            let latest = note.object as? ThambiFiles.Kind
            MainActor.assumeIsolated { self?.show(latest) }
        }
        // It may have gone wrong before the window was opened for the first time.
        Task { [weak self] in
            let latest = await Task.detached { ThambiFiles.lastSaveError }.value
            self?.show(latest)
        }
    }

    private func show(_ latest: ThambiFiles.Kind?) {
        guard latest != lastSaveError else { return }
        if lastSaveError == nil { AccessibilityNotification.Announcement(SaveProblemLine.words).post() }
        lastSaveError = latest
    }

    func tryAgain() {
        guard !isTrying else { return }
        isTrying = true
        Task {
            _ = await Task.detached { ThambiFiles.finishWrites() }.value
            // Long enough to be seen: a full disk says no at once.
            try? await Task.sleep(for: .milliseconds(500))
            isTrying = false
        }
    }
}

/// One quiet line under the page. It takes its own room, so it never covers what is being typed.
struct SaveProblemLine: View {
    static let words = "Thambi could not save. Is the disk full?"
    @ObservedObject private var problem = SaveProblem.shared

    var body: some View {
        if problem.lastSaveError != nil {
            VStack(spacing: 0) {
                Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1)
                HStack(spacing: 12) {
                    Text(Self.words)
                        .font(DS.font(13))
                        .foregroundColor(DS.Colors.textSecondary)
                        .fixedSize(horizontal: false, vertical: true)
                    WindowButton(title: problem.isTrying ? "Trying" : "Try again", isEnabled: !problem.isTrying) { problem.tryAgain() }
                    Spacer(minLength: 0)
                }
                .padding(.horizontal, DS.Layout.pageGutter)
                .padding(.vertical, 8)
            }
        }
    }
}
