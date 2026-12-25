//
//  CompanionManager+Control.swift
//  leanring-buddy
//
//  Doing things on the Mac when asked: starting a task, the steps, what is said at the end.
//

import AVFoundation
import Combine
import Foundation
import ScreenCaptureKit
import SwiftUI

extension CompanionManager {

    func setComputerControlEnabled(_ isEnabled: Bool) {
        ThambiSettings.computerControlEnabled = isEnabled
        isComputerControlEnabled = isEnabled
        if !isEnabled { stopComputerControl() }
    }

    func setControlApprovalMode(_ approvalMode: ControlApprovalMode) {
        ThambiSettings.controlApprovalMode = approvalMode
        controlApprovalMode = approvalMode
    }

    func setLongControlTasks(_ isOn: Bool) {
        ThambiSettings.controlLongTasks = isOn
        areLongControlTasksOn = isOn
    }

    func setQuestionSpeechOnDevice(_ isOnDevice: Bool) {
        if !isOnDevice { PrivateModeControl.shared.opened(.cloudHearing) }
        ThambiSettings.questionSpeechOnDevice = isOnDevice
        isQuestionSpeechOnDevice = isOnDevice
        buddyDictationManager.reloadTranscriptionProvider()
    }

    func setControlStepsVisible(_ isVisible: Bool) {
        ThambiSettings.controlStepsVisible = isVisible
        areControlStepsVisible = isVisible
        controlCardController.showsEveryStep = isVisible
    }

    /// Stops the running computer-control task, if there is one.
    func stopComputerControl() {
        guard computerControlAgent.isRunning else { return }
        computerControlAgent.stop()
    }

    /// One request for the next action: the screenshot and the task go to the same AI service as
    /// a normal question, on the cheaper model, with a short reply.
    func decideNextControlAction(imageData: Data, imageLabel: String, prompt: String) async throws -> String {
        // Web pages are busy, so the stronger model reads them when the student allowed it.
        let usesStrongModel = areLongControlTasksOn && ComputerControl.isBrowser(NSWorkspace.shared.frontmostApplication?.bundleIdentifier)
        claudeAPI.model = usesStrongModel ? ThambiModelRouter.sonnetModelID : ThambiModelRouter.haikuModelID
        let reply = try await claudeAPI.analyzeImageStreaming(
            images: [(data: imageData, label: imageLabel)],
            systemPrompt: ComputerControl.systemPrompt,
            maximumOutputTokens: usesStrongModel ? 700 : 220,
            userPrompt: prompt,
            onTextChunk: { _ in }
        ).text
        computerControlAgent.addCost(claudeAPI.lastTokenUsage.rupees)
        return reply
    }

    /// Starts a computer-control task when it is switched on and the words ask Thambi to do
    /// something. Returns false when the words should be answered the normal way.
    /// `isHandedOver` is true when the answering model itself said the words are a task
    /// (see `controlPromptSection`), so the wording check is skipped.
    func startComputerControlIfAsked(transcript: String, isHandedOver: Bool = false) -> Bool {
        // "make a diagram of..." is a drawing, not something to do on the Mac.
        guard isComputerControlEnabled, hasAccessibilityPermission, ThambiSettings.studyMode.mayOperate, !ThambiDrawing.userAskedToDraw(transcript),
              isHandedOver || ComputerControl.userAskedToOperate(transcript), !computerControlAgent.isRunning else { return false }

        // Every step takes its own picture.
        dropEarlyLook()
        currentResponseTask?.cancel()
        currentResponseTask = nil
        systemSpeechTTSClient.stopPlayback()
        bargeInMonitor.stop()
        clearDetectedElementLocation()
        pendingSpeechSyncedPointTargetCount = 0
        isAnswerInProgress = true
        isControlTaskRunning = true
        voiceState = .processing

        // Every step starts with a look at the screen, so nothing starts while it is switched off.
        guard ScreenEyeControl.shared.isOpenNow() else {
            computerControlDidFinish(.couldNot(say: ScreenEye.cannotOperateLine), transcript: transcript)
            return true
        }

        // "do it" leans on what was just said, so the last exchange rides along as background.
        var task = transcript
        if transcript.range(of: #"\b(it|this|that)\b"#, options: [.regularExpression, .caseInsensitive]) != nil,
           transcript.count < 40, let lastExchange = conversationHistory.last {
            task += "\n(background, for what \"it\" means only. just before this the user said: \"\(lastExchange.userTranscript.prefix(200))\" and you answered: \"\(lastExchange.assistantResponse.prefix(300))\")"
        }

        // The menu bar panel would sit on top of what Thambi needs to click.
        NotificationCenter.default.post(name: .thambiDismissPanel, object: nil)
        controlCardController.showsEveryStep = areControlStepsVisible
        controlCardController.show()
        computerControlAgent.onPointAtTarget = { [weak self] appKitPoint, displayFrame, label in
            guard let self else { return }
            self.detectedElementBubbleText = label.isEmpty ? nil : label
            self.detectedElementDisplayFrame = displayFrame
            self.detectedElementScreenLocation = appKitPoint
        }
        computerControlAgent.onClearPointer = { [weak self] in self?.clearDetectedElementLocation() }
        computerControlAgent.onTargetChosen = { [weak self] appKitPoint in
            self?.controlCardController.keepClear(of: appKitPoint)
        }
        print("🖱️ Control: task started (\(transcript.count) chars, \(controlApprovalMode.rawValue))")

        computerControlAgent.start(
            task: task,
            approvalMode: controlApprovalMode,
            isLongTask: areLongControlTasksOn,
            decide: { [weak self] imageData, imageLabel, prompt in
                guard let self else { throw CancellationError() }
                return try await self.decideNextControlAction(imageData: imageData, imageLabel: imageLabel, prompt: prompt)
            },
            onFinished: { [weak self] outcome in
                self?.computerControlDidFinish(outcome, transcript: transcript)
            }
        )
        return true
    }

    func computerControlDidFinish(_ outcome: ComputerControlAgent.Outcome, transcript: String) {
        isControlTaskRunning = false
        print("🖱️ Control: task ended (\(computerControlAgent.stepLog.count) step(s))")
        let spokenLine: String
        switch outcome {
        case .notATask:
            // It was a question after all: answer it the normal way.
            controlCardController.hide()
            sendTranscriptToClaudeWithScreenshot(transcript: transcript, allowsControlHandoff: false)
            return
        case .stopped:
            isAnswerInProgress = false
            if !buddyDictationManager.isDictationInProgress { voiceState = .idle }
            scheduleTransientHideIfNeeded()
            return
        case .finished(let say):
            spokenLine = say.isEmpty ? "done." : say
        case .couldNot(let say):
            spokenLine = say.isEmpty ? "sorry, i couldn't finish that." : say
        }

        rememberExchange(question: transcript, answer: spokenLine)

        currentResponseTask = Task {
            do {
                try await systemSpeechTTSClient.speakSegments(
                    [SpokenSegment(text: spokenLine, onSegmentStartedSpeaking: nil)],
                    onSpeechFinished: { [weak self] in
                        self?.isAnswerInProgress = false
                        self?.voiceDidFinish()
                    }
                )
                if isAnswerInProgress, !Task.isCancelled { voiceState = .responding }
            } catch {
                isAnswerInProgress = false
            }
            if !Task.isCancelled {
                if voiceState != .responding { voiceState = .idle }
                scheduleTransientHideIfNeeded()
            }
        }
    }
}
