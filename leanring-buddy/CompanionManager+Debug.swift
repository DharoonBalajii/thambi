//
//  CompanionManager+Debug.swift
//  leanring-buddy
//
//  Test runs, Debug builds only: one answer, drawing or screen without the app's usual start.
//

#if DEBUG
import AVFoundation
import Combine
import Foundation
import ScreenCaptureKit
import SwiftUI

extension CompanionManager {

    /// Runs the test hook named on the command line. True when there was one and the usual start is skipped.
    func runDebugHook() -> Bool {
        if UserDefaults.standard.bool(forKey: "ThambiShowSampleNotes") {
            notesPanelController.show(markdown: "## Sample notes\n- **IPsec** is a *framework*, not one protocol\n  - **ESP** gives confidentiality\n  - **AH** gives integrity only\n1. Pick algorithms\n2. Negotiate keys with **IKE**", screenCaptures: [])
        }
        // Test hook: draw the menu bar panel and a notes table to PNG files (no screen recording needed), then quit.
        if let debugRenderDirectory = UserDefaults.standard.string(forKey: "ThambiDebugRenderDirectory") {
            // Drawn through a real (never shown) window so scroll views and AppKit controls render too.
            func writePNG<Content: View>(_ view: Content, named fileName: String, width: CGFloat) {
                let hostingView = NSHostingView(rootView: view.frame(width: width))
                let size = CGSize(width: width, height: max(60, hostingView.fittingSize.height))
                let window = NSWindow(contentRect: CGRect(origin: .zero, size: size), styleMask: [.borderless], backing: .buffered, defer: false)
                window.contentView = hostingView
                hostingView.frame = CGRect(origin: .zero, size: size)
                hostingView.layoutSubtreeIfNeeded()
                RunLoop.main.run(until: Date().addingTimeInterval(0.4))
                guard let bitmap = hostingView.bitmapImageRepForCachingDisplay(in: hostingView.bounds) else { return }
                hostingView.cacheDisplay(in: hostingView.bounds, to: bitmap)
                try? bitmap.representation(using: .png, properties: [:])?
                    .write(to: URL(fileURLWithPath: debugRenderDirectory).appendingPathComponent(fileName))
            }
            // Pretend setup is finished so the everyday controls are drawn.
            hasCompletedOnboarding = true
            hasAccessibilityPermission = true
            hasScreenRecordingPermission = true
            hasMicrophonePermission = true
            hasScreenContentPermission = true
            isAnswerInProgress = UserDefaults.standard.bool(forKey: "ThambiDebugRenderAnswering")
            writePNG(CompanionPanelView(companionManager: self), named: "panel.png", width: 320)
            let moods: [ThambiMascot.Mood] = [.idle, .listening, .thinking, .speaking, .acting, .asking, .happy, .sorry]
            writePNG(
                HStack(spacing: 18) { ForEach(Array(moods.enumerated()), id: \.offset) { _, mood in ThambiMascot(mood: mood, size: 56, audioLevel: 0.6) } }
                    .padding(20).background(DS.Colors.background),
                named: "mascot.png", width: 640
            )
            computerControlAgent.showForTesting(task: "open TextEdit and type hello", phase: .waitingForApproval(step: 2, description: "Press Command + N in TextEdit", why: "a new document gives a place to type", isRisky: false))
            writePNG(ControlCardView(agent: computerControlAgent, onStop: {}), named: "card-ask.png", width: 400)
            computerControlAgent.showForTesting(task: "send this email", phase: .waitingForApproval(step: 3, description: "Click “Send” in Mail", why: "the reply is written, sending it finishes the task", isRisky: true))
            writePNG(ControlCardView(agent: computerControlAgent, onStop: {}), named: "card-risky.png", width: 400)
            computerControlAgent.showForTesting(task: "open Calculator and work out 12 times 8", phase: .finished(message: "the calculator shows 96, which is 12 times 8.", succeeded: true))
            writePNG(ControlCardView(agent: computerControlAgent, onStop: {}), named: "card-done.png", width: 400)
            statusItemIconForTesting: do {
                let icon = ThambiMascotArt.menuBarIcon(pointSize: 72)
                if let tiff = icon.tiffRepresentation, let rep = NSBitmapImageRep(data: tiff) {
                    try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: debugRenderDirectory).appendingPathComponent("menubar-icon.png"))
                }
            }
            let sampleNotes = UserDefaults.standard.string(forKey: "ThambiDebugRenderNotes")
                ?? "## AH vs ESP\n| | AH | ESP |\n|---|---|---|\n| Full name | Authentication Header | Encapsulating Security Payload |\n| Encryption | No | **Yes** |\n| Integrity | Yes | Optional |\n\n- Both run in transport or tunnel mode"
            notesPanelController.show(markdown: sampleNotes, screenCaptures: [])
            writePNG(NotesPanelView(controller: notesPanelController).frame(height: 300), named: "notes.png", width: 400)
            DispatchQueue.main.async { NSApp.terminate(nil) }
        }
        // Test hook: every part name the AI may use must have a place on its model.
        if UserDefaults.standard.bool(forKey: "ThambiDebugCheckModels"), let debugOutputPath = UserDefaults.standard.string(forKey: "ThambiDebugOutput") {
            let missing = DrawingSceneBuilder.missingModelAnchors()
            try? (missing.isEmpty ? "all model parts have anchors" : "MISSING: " + missing.joined(separator: ", ")).write(toFile: debugOutputPath, atomically: true, encoding: .utf8)
            DispatchQueue.main.async { NSApp.terminate(nil) }
            return true
        }
        // Test hook: the moving scene at 0, 1 and 2.5 seconds, as <output>-0.png and so on.
        if let framesSource = UserDefaults.standard.string(forKey: "ThambiDebugMotionFrames"),
           let debugOutputPath = UserDefaults.standard.string(forKey: "ThambiDebugOutput"),
           let source = try? String(contentsOfFile: framesSource, encoding: .utf8) {
            let drawn = source.hasPrefix("file:") ? ThambiDrawing.Drawing(title: "File", content: .file(URL(fileURLWithPath: String(source.dropFirst(5)).trimmingCharacters(in: .whitespacesAndNewlines))))
                : ThambiDrawing.parse(ThambiDrawing.extractDrawing(from: source).source ?? source)
            if let drawing = drawn {
                let frames = DrawingSceneBuilder.motionFrames(of: drawing.content, size: CGSize(width: 700, height: 520), times: [0, 1, 2.5])
                for (index, image) in frames.enumerated() {
                    guard let tiff = image.tiffRepresentation, let png = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) else { continue }
                    try? png.write(to: URL(fileURLWithPath: "\(debugOutputPath)-\(index).png"))
                }
            }
            DispatchQueue.main.async { NSApp.terminate(nil) }
            return true
        }
        // Test hook: draw a description from a text file to a PNG (no AI call), then quit.
        if let debugDrawingPath = UserDefaults.standard.string(forKey: "ThambiDebugDrawing"),
           let debugOutputPath = UserDefaults.standard.string(forKey: "ThambiDebugOutput"),
           let source = try? String(contentsOfFile: debugDrawingPath, encoding: .utf8) {
            let drawn = source.hasPrefix("file:") ? ThambiDrawing.Drawing(title: "File", content: .file(URL(fileURLWithPath: String(source.dropFirst(5)).trimmingCharacters(in: .whitespacesAndNewlines))))
                : ThambiDrawing.parse(ThambiDrawing.extractDrawing(from: source).source ?? source)
            if let drawing = drawn {
                drawingPanelController.show(drawing)
                if let image = drawingPanelController.renderedImage(), let tiff = image.tiffRepresentation,
                   let png = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) {
                    try? png.write(to: URL(fileURLWithPath: debugOutputPath))
                }
            }
            DispatchQueue.main.async { NSApp.terminate(nil) }
            return true
        }
        // Test hook: ask a typed question about an image file and save the raw answer, then quit.
        if let debugQuestion = UserDefaults.standard.string(forKey: "ThambiDebugQuestion"),
           let debugImagePath = UserDefaults.standard.string(forKey: "ThambiDebugImage"),
           let debugOutputPath = UserDefaults.standard.string(forKey: "ThambiDebugOutput"),
           let debugImageData = FileManager.default.contents(atPath: debugImagePath),
           let debugImageRep = NSBitmapImageRep(data: debugImageData) {
            let label = "screen 1 of 1 — cursor is on this screen (primary focus) (image dimensions: \(debugImageRep.pixelsWide)x\(debugImageRep.pixelsHigh) pixels)"
            // Optional: test memory lines without touching the real memory file.
            let debugMemoryText = UserDefaults.standard.string(forKey: "ThambiDebugMemoryText") ?? ""
            // Optional: a PDF to read as "the open document".
            let debugPDFPath = UserDefaults.standard.string(forKey: "ThambiDebugPDF")
            Task { @MainActor in
                claudeAPI.model = ThambiModelRouter.haikuModelID
                var debugDocumentText: String?
                if let debugPDFPath, let document = await OpenDocumentReader.readPDF(at: URL(fileURLWithPath: debugPDFPath)) {
                    debugDocumentText = OpenDocumentReader.promptSection(for: document)
                }
                // With a test library, the library step runs exactly as in a real spoken question.
                var debugSubjectMemory: String?
                if UserDefaults.standard.string(forKey: "ThambiDebugLibraryDirectory") != nil {
                    StudyLibraryStore.shared.loadIfNeeded()
                    while StudyLibraryStore.shared.materials.isEmpty { try? await Task.sleep(nanoseconds: 100_000_000) }
                    try? await Task.sleep(nanoseconds: 500_000_000)
                    if let modeName = UserDefaults.standard.string(forKey: "ThambiDebugMode"), let mode = StudyMode(rawValue: modeName) { ThambiSettings.studyMode = mode }
                    let context = await Self.libraryContextForSpokenQuestion(debugQuestion, mode: ThambiSettings.studyMode)
                    debugSubjectMemory = context.subjectMemory
                    if let section = context.section { debugDocumentText = [debugDocumentText, section].compactMap { $0 }.joined(separator: "\n\n") }
                }
                let debugWantsDrawing = ThambiDrawing.userAskedToDraw(debugQuestion)
                var answer = (try? await claudeAPI.analyzeImageStreaming(
                    images: [(data: debugImageData, label: label)],
                    systemPrompt: Self.companionVoiceResponseSystemPrompt
                        + SpeechTimedTags.markPromptSection
                        + (UserDefaults.standard.bool(forKey: "ThambiDebugControlOn") ? Self.controlPromptSection(canOperate: true, isSwitchedOn: true) : "")
                        + ThambiMemory.promptSection(for: debugMemoryText),
                    subjectMemoryText: debugSubjectMemory,
                    documentText: debugDocumentText,
                    extraInstructions: debugWantsDrawing ? ThambiDrawing.promptSection
                        : (SpeechTimedTags.userAskedToMark(debugQuestion) ? SpeechTimedTags.markRequestSection : nil),
                    userPrompt: debugQuestion,
                    onTextChunk: { _ in }
                ).text) ?? "ERROR: request failed"
                answer += "\n\n[tokens: \(claudeAPI.lastTokenUsage.summary)]"
                // A drawing in the answer is drawn to a PNG beside the output, exactly as the app would show it.
                if let source = ThambiDrawing.extractDrawing(from: answer).source {
                    if let drawing = ThambiDrawing.parse(source) {
                        drawingPanelController.show(drawing)
                        if let image = drawingPanelController.renderedImage(), let tiff = image.tiffRepresentation,
                           let png = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) {
                            try? png.write(to: URL(fileURLWithPath: debugOutputPath + ".png"))
                        }
                        answer += "\n[drawing: parsed, \(drawing.stepCount) part(s)]"
                        // The build-up, one picture per part.
                        if drawing.stepCount > 1 {
                            for partsShown in 1...drawing.stepCount {
                                if let image = drawingPanelController.renderedImage(partsShown: partsShown), let tiff = image.tiffRepresentation,
                                   let png = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) {
                                    try? png.write(to: URL(fileURLWithPath: debugOutputPath + ".part\(partsShown).png"))
                                }
                            }
                        }
                    } else {
                        answer += "\n[drawing: COULD NOT BE READ]"
                    }
                }
                // Timed tags: how the spoken text is cut, and the marks drawn onto the test picture.
                let debugTimed = SpeechTimedTags.extract(from: ThambiDrawing.extractDrawing(from: answer.components(separatedBy: "\n\n[tokens:").first ?? answer).spokenText)
                if !debugTimed.events.isEmpty {
                    let pieces = SpeechTimedTags.split(Self.parsePointingCoordinates(from: debugTimed.text).spokenText)
                    answer += "\n[timed: \(debugTimed.events.count) event(s) -> " + pieces.map { "\($0.eventIndexes)\"\($0.text.prefix(28))\"" }.joined(separator: " | ") + "]"
                    let placedMarks: [ScreenMarksLayer.Placed] = debugTimed.events.compactMap { event in
                        guard case .mark(let tag) = event else { return nil }
                        let rect: CGRect
                        switch tag.kind {
                        case .circle: rect = CGRect(x: tag.numbers[0] - tag.numbers[2], y: tag.numbers[1] - tag.numbers[2], width: tag.numbers[2] * 2, height: tag.numbers[2] * 2)
                        case .underline: rect = CGRect(x: min(tag.numbers[0], tag.numbers[2]), y: max(tag.numbers[1], tag.numbers[3]), width: abs(tag.numbers[2] - tag.numbers[0]), height: 0)
                        case .box: rect = CGRect(x: min(tag.numbers[0], tag.numbers[2]), y: min(tag.numbers[1], tag.numbers[3]), width: abs(tag.numbers[2] - tag.numbers[0]), height: abs(tag.numbers[3] - tag.numbers[1]))
                        }
                        return ScreenMarksLayer.Placed(id: UUID(), kind: tag.kind, label: tag.label, rect: rect)
                    }
                    if !placedMarks.isEmpty, let screenshot = NSImage(data: debugImageData) {
                        let size = CGSize(width: debugImageRep.pixelsWide, height: debugImageRep.pixelsHigh)
                        let renderer = ImageRenderer(content:
                            ZStack(alignment: .topLeading) {
                                Image(nsImage: screenshot).resizable().frame(width: size.width, height: size.height)
                                ScreenMarksLayer(marks: placedMarks, drawsOn: false)
                            }
                            .frame(width: size.width, height: size.height)
                        )
                        if let tiff = renderer.nsImage?.tiffRepresentation, let png = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) {
                            try? png.write(to: URL(fileURLWithPath: debugOutputPath + ".marks.png"))
                        }
                    }
                }
                try? answer.write(toFile: debugOutputPath, atomically: true, encoding: .utf8)
                NSApp.terminate(nil)
            }
        }
        // Test hook: ask for ONE computer-control decision about an image file (nothing is clicked), then quit.
        if let debugControlTask = UserDefaults.standard.string(forKey: "ThambiDebugControlTask"),
           let debugImagePath = UserDefaults.standard.string(forKey: "ThambiDebugImage"),
           let debugOutputPath = UserDefaults.standard.string(forKey: "ThambiDebugOutput"),
           let debugImageData = FileManager.default.contents(atPath: debugImagePath),
           let debugImageRep = NSBitmapImageRep(data: debugImageData) {
            let history = (UserDefaults.standard.string(forKey: "ThambiDebugControlHistory") ?? "")
                .components(separatedBy: "|").filter { !$0.isEmpty }
            let frontAppName = UserDefaults.standard.string(forKey: "ThambiDebugControlFrontApp")
            Task { @MainActor in
                let label = "the user's screen right now (image dimensions: \(debugImageRep.pixelsWide)x\(debugImageRep.pixelsHigh) pixels)"
                let prompt = ComputerControl.userPrompt(task: debugControlTask, history: history, frontAppName: frontAppName, stepNumber: history.count + 1)
                var report = (try? await decideNextControlAction(imageData: debugImageData, imageLabel: label, prompt: prompt)) ?? "ERROR: request failed"
                if let decision = ComputerControl.parseDecision(from: report) {
                    report += "\n[parsed: \(ComputerControl.describe(decision.action, target: .init())) | why: \(decision.why)]"
                } else {
                    report += "\n[parsed: UNREADABLE]"
                }
                report += "\n[tokens: \(claudeAPI.lastTokenUsage.summary)]"
                try? report.write(toFile: debugOutputPath, atomically: true, encoding: .utf8)
                NSApp.terminate(nil)
            }
            return true
        }
        // Test hook: run a whole computer-control task for real, approving every step, and save what happened.
        if let debugLiveTask = UserDefaults.standard.string(forKey: "ThambiDebugControlLive"),
           let debugOutputPath = UserDefaults.standard.string(forKey: "ThambiDebugOutput") {
            let stepsDirectory = UserDefaults.standard.string(forKey: "ThambiDebugControlSteps")
            var report = "task: \(debugLiveTask)\n"
            var totalInputTokens = 0
            var totalOutputTokens = 0
            computerControlAgent.approvesEveryStepForTesting = true
            computerControlAgent.onStepForTesting = { [weak self] stepNumber, imageData, reply in
                report += "step \(stepNumber) reply: \(reply)\n"
                if let usage = self?.claudeAPI.lastTokenUsage {
                    totalInputTokens += usage.inputTokens + usage.cachedInputTokens + usage.cacheWriteTokens
                    totalOutputTokens += usage.outputTokens
                }
                if let stepsDirectory {
                    try? imageData.write(to: URL(fileURLWithPath: stepsDirectory).appendingPathComponent("step-\(stepNumber).jpg"))
                }
            }
            controlCardController.show()
            computerControlAgent.onTargetChosen = { [weak self] point in self?.controlCardController.keepClear(of: point) }
            DispatchQueue.main.asyncAfter(deadline: .now() + 1.0) { [self] in
                computerControlAgent.start(
                    task: debugLiveTask,
                    approvalMode: .everyStep,
                    decide: { [weak self] imageData, imageLabel, prompt in
                        guard let self else { throw CancellationError() }
                        return try await self.decideNextControlAction(imageData: imageData, imageLabel: imageLabel, prompt: prompt)
                    },
                    onFinished: { [weak self] outcome in
                        guard let self else { return }
                        report += "tokens for the whole task: input \(totalInputTokens), output \(totalOutputTokens)\noutcome: \(outcome)\nlog:\n" + self.computerControlAgent.stepLog.joined(separator: "\n") + "\n"
                        Task { @MainActor in
                            try? await Task.sleep(nanoseconds: 1_200_000_000)
                            if let stepsDirectory, let finalCapture = try? await CompanionScreenCaptureUtility.captureAllScreensAsJPEG().first(where: \.isCursorScreen) {
                                try? finalCapture.imageData.write(to: URL(fileURLWithPath: stepsDirectory).appendingPathComponent("final.jpg"))
                            }
                            try? report.write(toFile: debugOutputPath, atomically: true, encoding: .utf8)
                            NSApp.terminate(nil)
                        }
                    }
                )
            }
            return true
        }
        return false
    }
}
#endif
