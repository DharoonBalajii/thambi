//
//  CompanionManager+LocalReplies.swift
//  leanring-buddy
//
//  A spoken question, or one typed in the menu bar panel, that needs no AI (LocalReply.swift): done
//  here, before anything is looked at or sent. It uses up none of the day's questions, and works offline,
//  in private mode and after the daily limit.
//

import Foundation

extension Notification.Name {
    /// Opens the study window at the `MainWindowPage` in `userInfo["page"]`.
    static let thambiShowPage = Notification.Name("ThambiShowPage")
}

extension CompanionManager {

    /// False when the words go to the AI, and then nothing has happened. Before the privacy agreement
    /// everything goes its usual way.
    func answerLocallyIfPossible(_ words: String) -> Bool {
        guard let reply = localReply(to: words) else { return false }
        switch reply {
        case .stop:
            RevisionStore.shared.pause()
            stopAnswer()
        case .clearMarks:
            stopAnswer()
            clearScreenMarks()
        case .open(let page):
            stopAnswer()
            NotificationCenter.default.post(name: .thambiShowPage, object: nil, userInfo: ["page": Self.windowPage(page)])
        case .startFocus(let minutes):
            // The minutes of a session that is running count too.
            StudyFocusTimer.shared.stop()
            StudyFocusTimer.shared.start(minutes: minutes, subject: nil)
            sayHere(LocalReply.started(minutes: minutes))
        case .stopFocus:
            sayHere(stopFocusTimer())
        case .repeatLast:
            guard let said = systemSpeechTTSClient.lastSaid.whole() else { return false }
            sayHere(said, isRepeat: true)
        case .repeatEnd:
            guard let said = systemSpeechTTSClient.lastSaid.end() else { return false }
            sayHere(said, isRepeat: true)
        case .repeatSlower:
            guard let said = systemSpeechTTSClient.lastSaid.whole() else { return false }
            sayHere(said, pace: LocalReply.slowerPace, isRepeat: true)
        case .sum(let sum):
            // It is said in English, and Restricted promises answers from the materials only.
            guard [.english, .sameAsQuestion].contains(StudyLanguage.current), !ThambiSettings.studyMode.usesOnlyMaterials else { return false }
            // A question after it may be about it.
            rememberExchange(question: words, answer: sum.voice)
            sayHere(sum.voice)
        }
        // Pictures may have been taken as the keys were let go.
        dropEarlyLook()
        // What went wrong with the question before this one.
        answerProblem = nil
        print("⚡️ Answered here, nothing was sent")
        return true
    }

    /// For words that may not be all of them yet: whether they need no look at the screen.
    func isAnsweredLocally(_ words: String) -> Bool { localReply(to: words) != nil }

    private func localReply(to words: String) -> LocalReply? {
        guard ThambiPrivacy.hasAcceptedCurrentVersion else { return nil }
        return LocalReply.match(words, pages: LocalPage.onMac, usualMinutes: StudyTimerRules.defaultFocusMinutes)
    }

    private func stopFocusTimer() -> String {
        let timer = StudyFocusTimer.shared
        guard timer.isRunning, let startedAt = timer.startedAt else { return LocalReply.noTimer }
        timer.stop()
        return LocalReply.stopped(minutes: max(0, Int(Date().timeIntervalSince(startedAt) / 60)))
    }

    private static func windowPage(_ page: LocalPage) -> MainWindowPage {
        switch page {
        // `settings` is not among `LocalPage.onMac`.
        case .today, .settings: return .today
        case .ask: return .ask
        case .library: return .library
        case .notes: return .notes
        case .practice: return .practice
        case .plan: return .plan
        case .skills: return .skills
        case .friends: return .friends
        }
    }

    /// Says it like an answer, with captions, and so that Stop, Escape and a new question end it.
    private func sayHere(_ words: String, pace: Double = 1, isRepeat: Bool = false) {
        stopAnswer()
        // The buddy stays until it has been said.
        transientHideTask?.cancel()
        transientHideTask = nil
        isAnswerInProgress = true
        currentResponseTask = Task {
            do {
                try await systemSpeechTTSClient.speakSegments(
                    [SpokenSegment(text: words, onSegmentStartedSpeaking: nil)], pace: pace, isRepeat: isRepeat,
                    onSpeechFinished: { [weak self] in
                        self?.bargeInMonitor.stop()
                        self?.isAnswerInProgress = false
                        self?.voiceDidFinish()
                    }
                )
                if isAnswerInProgress, !Task.isCancelled { voiceState = .responding }
                startBargeInListeningIfEnabled()
            } catch {
                // Something else was asked while the voice was starting.
            }
            if !Task.isCancelled {
                // While the voice speaks, it says itself when it is done.
                if voiceState != .responding { voiceState = .idle }
                scheduleTransientHideIfNeeded()
            }
        }
    }
}
