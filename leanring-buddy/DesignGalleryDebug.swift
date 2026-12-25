//
//  DesignGalleryDebug.swift
//  leanring-buddy
//
//  Pictures of every surface, Debug builds only (none of this is in the released app).
//  `-ThambiDebugGallery <dir> -ThambiDebugLibraryDirectory <test dir>` draws the main window
//  pages, the menu bar panel, the overlay, the drawing box, the notes box, the control card,
//  the captions and the consent sheet in light and dark, writes PNG files, then quits.
//  It runs before the usual start: no voice, no overlay on screen, no Keychain, no AI.
//

#if DEBUG
import AppKit
import SwiftUI

@MainActor
enum DesignGalleryDebug {

    /// True when the gallery was asked for; the caller then skips the usual start.
    static func runIfAsked(companionManager: CompanionManager) -> Bool {
        let defaults = UserDefaults.standard
        guard let outputPath = defaults.string(forKey: "ThambiDebugGallery") else { return false }
        // Only ever on a test library, so a real one is never seeded or changed.
        guard defaults.string(forKey: "ThambiDebugLibraryDirectory") != nil else {
            print("🖼️ Gallery needs -ThambiDebugLibraryDirectory <test dir>")
            NSApp.terminate(nil)
            return true
        }
        let output = URL(fileURLWithPath: outputPath, isDirectory: true)
        try? FileManager.default.createDirectory(at: output, withIntermediateDirectories: true)
        Task { await run(companionManager: companionManager, output: output) }
        return true
    }

    private static func run(companionManager: CompanionManager, output: URL) async {
        let library = StudyLibraryStore.shared
        library.loadIfNeeded()
        if library.materials.isEmpty {
            await MainWindowDebug.seed(library)
            library.saveNote(title: "Scheduling in one page", markdown: "# Scheduling in one page\n\n- **Round robin** gives each process a time slice, then moves on.\n- Ageing raises the priority of a process the longer it waits.\n- A quantum that is too small spends the CPU on context switches.\n\n| Method | Starves? |\n|---|---|\n| FCFS | No |\n| SJF | Long jobs |\n| Priority | Low priority, unless ageing |")
            while library.importItems.contains(where: { $0.status == .reading }) { try? await Task.sleep(nanoseconds: 200_000_000) }
        }
        DS.Motion.picturesAreStill = true
        ScreenEyeControl.shared.galleryState = .on
        let only = UserDefaults.standard.string(forKey: "ThambiDebugGalleryOnly")
        func wanted(_ name: String) -> Bool { only.map { name.hasPrefix($0) } ?? true }

        // Main window, every page, with an empty Ask page and one with a conversation.
        let chat = StudyChatModel(library: library)
        for page in MainWindowPage.ordered + [.whatLeaves] where wanted("window-\(page.slug)") {
            for dark in [false, true] {
                await render(MainWindowView(library: library, chat: chat, page: page), size: CGSize(width: 1080, height: 720),
                             to: output, name: "window-\(page.slug)", dark: dark)
            }
        }
        // Increase Contrast, light and dark, on the busiest page.
        if wanted("window-today-contrast") {
            DS.picturesUseIncreasedContrast = true
            for dark in [false, true] {
                await render(MainWindowView(library: library, chat: chat, page: .today), size: CGSize(width: 1080, height: 720), to: output,
                             name: "window-today-contrast", dark: dark)
            }
            DS.picturesUseIncreasedContrast = false
        }
        if wanted("window-ask-conversation") {
            let found = await library.sources(for: "what does ageing do in scheduling", limit: 3)
            chat.setMessagesForTesting([
                StudyChatMessage(role: .student, text: "What does ageing do in CPU scheduling?"),
                StudyChatMessage(role: .thambi, text: "Ageing slowly raises the priority of a process the longer it waits [1]. That way a low priority job is never starved: sooner or later it becomes the most urgent one and gets the CPU [1].\n\n- Without ageing, a steady stream of short jobs can block a long one forever.\n- The cost is a little bookkeeping each time the scheduler runs [2].",
                                 sources: found.sources, citedNumbers: [1, 2], modeUsed: .write, costRupees: 0.03),
            ])
            for dark in [false, true] {
                await render(MainWindowView(library: library, chat: chat, page: .ask), size: CGSize(width: 1080, height: 720),
                             to: output, name: "window-ask-conversation", dark: dark)
            }
            chat.setMessagesForTesting([])
        }

        // The menu bar panel: first run, ready to start, everyday, everyday with every section open.
        if wanted("panel") {
            let savedOnboarding = companionManager.hasCompletedOnboarding
            let states: [(String, Bool, Bool)] = [("panel-permissions", false, false), ("panel-start", false, true), ("panel-everyday", true, true)]
            for (name, onboarded, granted) in states {
                companionManager.hasCompletedOnboarding = onboarded
                companionManager.hasAccessibilityPermission = granted
                companionManager.hasScreenRecordingPermission = granted
                companionManager.hasMicrophonePermission = granted
                companionManager.hasScreenContentPermission = granted
                for dark in [false, true] {
                    await render(CompanionPanelView(companionManager: companionManager), width: 320, to: output, name: name, dark: dark)
                }
            }
            // "Thambi can see my screen" switched off, both ways.
            for (name, state) in [("panel-eye-off", ScreenEye.State.off), ("panel-eye-hour", ScreenEye.offForAnHour(now: ScreenEye.seconds(Date())))] {
                ScreenEyeControl.shared.galleryState = state
                for dark in [false, true] {
                    await render(CompanionPanelView(companionManager: companionManager), width: 320, to: output, name: name, dark: dark)
                }
            }
            ScreenEyeControl.shared.galleryState = .on
            let sectionKeys = ["panelSectionAnswersExpanded", "panelSectionHighlightingExpanded", "panelSectionVoiceExpanded", "panelSectionControlExpanded"]
            let savedSections = sectionKeys.map { UserDefaults.standard.object(forKey: $0) }
            sectionKeys.forEach { UserDefaults.standard.set(true, forKey: $0) }
            for dark in [false, true] {
                await render(CompanionPanelView(companionManager: companionManager), width: 320, to: output, name: "panel-settings", dark: dark)
            }
            for (key, value) in zip(sectionKeys, savedSections) { UserDefaults.standard.set(value, forKey: key) }
            companionManager.hasCompletedOnboarding = savedOnboarding
        }

        // The computer-control card in its three looks.
        if wanted("card") {
            let agent = companionManager.computerControlAgent
            let phases: [(String, String, ComputerControlAgent.Phase)] = [
                ("card-ask", "open TextEdit and type hello", .waitingForApproval(step: 2, description: "Press Command + N in TextEdit", why: "a new document gives a place to type", isRisky: false)),
                ("card-risky", "send this email", .waitingForApproval(step: 3, description: "Click “Send” in Mail", why: "the reply is written, sending it finishes the task", isRisky: true)),
                ("card-done", "open Calculator and work out 12 times 8", .finished(message: "the calculator shows 96, which is 12 times 8.", succeeded: true)),
            ]
            for (name, task, phase) in phases {
                agent.showForTesting(task: task, phase: phase)
                for dark in [false, true] { await render(ControlCardView(agent: agent, onStop: {}), width: 400, to: output, name: name, dark: dark) }
            }
            agent.showForTesting(task: "", phase: .idle)
        }

        // The notes box and the drawing box (a flow chart, and a 3D model as a still).
        if wanted("notes") {
            let notes = companionManager.notesPanelController
            notes.setForTesting(markdown: "## AH vs ESP\n| | AH | ESP |\n|---|---|---|\n| Full name | Authentication Header | Encapsulating Security Payload |\n| Encryption | No | **Yes** |\n| Integrity | Yes | Optional |\n\n- Both run in transport or tunnel mode\n- ESP is the one used for VPNs")
            for dark in [false, true] { await render(NotesPanelView(controller: notes), size: CGSize(width: 400, height: 340), to: output, name: "notes-box", dark: dark) }
        }
        if wanted("drawing") {
            let drawingBox = companionManager.drawingPanelController
            let flow = "type: flow\ntitle: How a process moves between states\ndirection: right\nround n \"New\"\nbox r \"Ready\"\nbox u \"Running\" amber\nbox w \"Waiting\"\nround d \"Done\"\narrow n -> r\narrow r -> u \"scheduled\"\narrow u -> w \"asks for input\"\narrow w -> r \"input arrives\"\narrow u -> d"
            if let drawing = ThambiDrawing.parse(flow) {
                drawingBox.setForTesting(drawing)
                for dark in [false, true] { await render(DrawingPanelView(controller: drawingBox), size: CGSize(width: 560, height: 460), to: output, name: "drawing-box", dark: dark) }
            }
            if let model = ThambiDrawing.parse(StudySocial.modelDrawingSource("heart")),
               let image = DrawingSceneBuilder.snapshot(of: model.content, size: CGSize(width: 800, height: 600)) {
                write(image, to: output.appendingPathComponent("drawing-3d.png"))
            }
        }

        // The overlay over a light and a dark page: the buddy, its label, an arrow and a mark.
        if wanted("overlay") {
            for dark in [false, true] {
                await render(OverlayGalleryScene(pageIsDark: dark), size: CGSize(width: 900, height: 520), to: output, name: "overlay", dark: dark, forcedDark: true)
            }
            if let captions = companionManager.captionsPanelController.contentViewForTesting(text: "Ageing raises a waiting process's priority, so it is never starved.") {
                writeSnapshot(of: captions, to: output.appendingPathComponent("captions.png"))
            }
            await render(MascotGalleryStrip(), width: 640, to: output, name: "mascot", dark: true)
            await render(MascotGalleryStrip().environment(\.thambiEyesClosed, true), width: 640, to: output, name: "mascot-eyes-closed", dark: true)
        }

        // Thambi's marks: every kind in every colour and both styles, on a light and a dark slide.
        if wanted("marks") {
            for color in MarkColor.allCases {
                for dark in [false, true] {
                    await render(MarksGallerySheet(color: color, pageIsDark: dark), size: MarksGallerySheet.size, to: output, name: "marks-\(color.rawValue)", dark: dark, forcedDark: true)
                }
            }
        }

        // The welcome window, every step. Permissions half granted, so both row looks show.
        if wanted("onboarding") {
            let saved = (companionManager.hasMicrophonePermission, companionManager.hasAccessibilityPermission,
                         companionManager.hasScreenRecordingPermission, companionManager.hasScreenContentPermission)
            companionManager.hasMicrophonePermission = true
            companionManager.hasAccessibilityPermission = true
            companionManager.hasScreenRecordingPermission = false
            companionManager.hasScreenContentPermission = false
            for (index, step) in OnboardingStep.allCases.enumerated() {
                for dark in [false, true] {
                    await render(OnboardingView(companionManager: companionManager, startAt: step, showsPrivacy: true, onDone: {}), size: OnboardingView.windowSize,
                                 to: output, name: "onboarding-\(index + 1)-\(step)", dark: dark)
                }
            }
            (companionManager.hasMicrophonePermission, companionManager.hasAccessibilityPermission,
             companionManager.hasScreenRecordingPermission, companionManager.hasScreenContentPermission) = saved
        }

        // Onboarding: the consent sheet shown before first use, and the command palette.
        if wanted("consent") {
            for dark in [false, true] { await render(ConsentSheet(onAgree: {}), width: 560, to: output, name: "consent", dark: dark) }
        }
        if wanted("palette") {
            let items = MainWindowPage.ordered.enumerated().map { index, page in
                PaletteItem(id: "p\(index)", group: .actions, icon: page.icon, title: page.title, detail: "⌘\(index + 1)", run: {})
            } + library.materials.prefix(3).map { PaletteItem(id: $0.id.uuidString, group: .materials, icon: "doc.text", title: $0.title, detail: $0.subject, run: {}) }
            for dark in [false, true] {
                await render(CommandPalette(items: items, findPassages: { _ in [] }, onClose: {}).padding(40), width: 720, to: output, name: "palette", dark: dark)
            }
        }
        if wanted("connect-phone") {
            for dark in [false, true] {
                await render(ConnectPhoneView(model: .preview(connected: false), sync: .preview(isOn: false)), width: ConnectPhoneView.width, to: output, name: "connect-phone", dark: dark)
                await render(ConnectPhoneView(model: .preview(connected: true), sync: .preview(isOn: true)), width: ConnectPhoneView.width, to: output, name: "connect-phone-done", dark: dark)
                await render(SendToPhoneExplanation(endsPrivateMode: true) { _ in }, width: 400, to: output, name: "send-to-phone-first", dark: dark)
                await render(DeleteAccountQuestion { _ in }, width: 400, to: output, name: "delete-account", dark: dark)
            }
        }
        print("🖼️ Gallery written to \(output.path)")
        NSApp.terminate(nil)
    }

    // MARK: Drawing to files

    /// Draws a view in a never-shown window (so scroll views and AppKit controls draw too).
    /// With no height the view gets the height it asks for at that width.
    private static func render<Content: View>(_ view: Content, size: CGSize? = nil, width: CGFloat? = nil, to folder: URL,
                                              name: String, dark: Bool, forcedDark: Bool = false, appearanceName: NSAppearance.Name? = nil) async {
        let appearance = NSAppearance(named: appearanceName ?? ((dark || forcedDark) ? .darkAqua : .aqua))
        let hostingView: NSView
        var finalSize: CGSize
        if let size {
            hostingView = NSHostingView(rootView: view.frame(width: size.width, height: size.height))
            finalSize = size
        } else {
            let fitted = NSHostingView(rootView: view.frame(width: width ?? 400))
            fitted.appearance = appearance
            finalSize = CGSize(width: width ?? 400, height: max(60, fitted.fittingSize.height))
            hostingView = fitted
        }
        let window = NSWindow(contentRect: CGRect(origin: .zero, size: finalSize), styleMask: [.borderless], backing: .buffered, defer: false)
        window.appearance = appearance
        window.contentView = hostingView
        hostingView.frame = CGRect(origin: .zero, size: finalSize)
        hostingView.layoutSubtreeIfNeeded()
        try? await Task.sleep(nanoseconds: 700_000_000)
        hostingView.layoutSubtreeIfNeeded()
        if size == nil, hostingView.fittingSize.height > 0, abs(hostingView.fittingSize.height - finalSize.height) > 1 {
            finalSize.height = hostingView.fittingSize.height
            window.setContentSize(finalSize)
            hostingView.frame = CGRect(origin: .zero, size: finalSize)
            hostingView.layoutSubtreeIfNeeded()
            try? await Task.sleep(nanoseconds: 200_000_000)
        }
        let suffix = forcedDark ? (dark ? "-darkpage" : "-lightpage") : (dark ? "-dark" : "-light")
        writeSnapshot(of: hostingView, to: folder.appendingPathComponent(name + suffix + ".png"))
    }

    private static func writeSnapshot(of view: NSView, to url: URL) {
        guard let bitmap = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { return }
        view.cacheDisplay(in: view.bounds, to: bitmap)
        try? bitmap.representation(using: .png, properties: [:])?.write(to: url)
    }

    private static func write(_ image: NSImage, to url: URL) {
        guard let tiff = image.tiffRepresentation, let png = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) else { return }
        try? png.write(to: url)
    }
}

private extension MainWindowPage {
    var slug: String { self == .whatLeaves ? "leaves" : title.lowercased() }
}

/// A plain made-up page under the overlay, so the buddy, its label, the arrow and a mark can be
/// seen over light and dark content. Drawn from rectangles only.
private struct OverlayGalleryScene: View {
    let pageIsDark: Bool

    var body: some View {
        let paper = pageIsDark ? Color(white: 0.12) : Color(white: 0.97)
        let ink = pageIsDark ? Color(white: 0.82) : Color(white: 0.22)
        ZStack(alignment: .topLeading) {
            paper
            VStack(alignment: .leading, spacing: 14) {
                RoundedRectangle(cornerRadius: 3).fill(ink.opacity(0.85)).frame(width: 320, height: 22)
                ForEach(0..<5, id: \.self) { row in
                    RoundedRectangle(cornerRadius: 2).fill(ink.opacity(0.28)).frame(width: row == 4 ? 260 : 520, height: 10)
                }
                HStack(spacing: 16) {
                    ForEach(0..<3, id: \.self) { _ in RoundedRectangle(cornerRadius: 6).strokeBorder(ink.opacity(0.4), lineWidth: 1.5).frame(width: 150, height: 90) }
                }
                .padding(.top, 10)
            }
            .padding(48)
            let mark = ScreenMark(kind: .box, localRect: CGRect(x: 48, y: 248, width: 150, height: 90), displayFrame: CGRect(x: 0, y: 0, width: 900, height: 520), label: "Ready queue")
            MarkPictures(marks: MarkSample.shown([mark], options: MarkOptions(), reduceMotion: false, startingAt: 0), time: 60, options: MarkOptions())
            TargetHighlightView(target: CGPoint(x: 530, y: 300), buddyRestingPosition: CGPoint(x: 700, y: 400), startsDrawn: true)
            ThambiMascot(mood: .speaking, size: 22, audioLevel: 0.5).position(x: 700, y: 400)
            OverlayBubble(text: "this one!").position(x: 760, y: 420)
            OverlayBubble(text: "hey! i'm thambi").position(x: 120, y: 470)
        }
    }
}

/// Rows: clean, hand-drawn, the spotlight. Columns: half drawn, the height of a pulse, standing still.
struct MarksGallerySheet: View {
    let color: MarkColor
    let pageIsDark: Bool

    static let size = CGSize(width: MarkSample.size.width * 3 + 24, height: MarkSample.size.height * 3 + 24)

    var body: some View {
        let isOnLight = !pageIsDark
        let rows: [(marks: [ScreenMark], style: MarkStyle)] = [
            (MarkSample.all(isOnLight: isOnLight), .clean), (MarkSample.all(isOnLight: isOnLight), .handDrawn), (MarkSample.spotlight(isOnLight: isOnLight), .clean)
        ]
        VStack(spacing: 12) {
            ForEach(Array(rows.enumerated()), id: \.offset) { _, row in
                HStack(spacing: 12) {
                    ForEach(0..<3, id: \.self) { moment in slide(row.marks, style: row.style, moment: moment) }
                }
            }
        }
    }

    private func slide(_ marks: [ScreenMark], style: MarkStyle, moment: Int) -> some View {
        var options = MarkOptions()
        options.color = color
        options.style = style
        return ZStack {
            MarkSample.Slide(isDark: pageIsDark)
            // Each at its own moment: a long line is half drawn later than a short one.
            ForEach(MarkSample.shown(marks, options: options, reduceMotion: false, startingAt: 0)) { shown in
                let time = [shown.timeline.drawnAt / 2, shown.timeline.drawnAt + MarkMotion.pulseDuration / 2, 60][moment]
                MarkPictures(marks: [shown], time: time, options: options)
            }
        }
        .frame(width: MarkSample.size.width, height: MarkSample.size.height)
    }
}

private struct MascotGalleryStrip: View {
    var body: some View {
        let moods: [ThambiMascot.Mood] = [.idle, .listening, .thinking, .speaking, .acting, .asking, .happy, .sorry]
        HStack(spacing: 18) { ForEach(Array(moods.enumerated()), id: \.offset) { _, mood in ThambiMascot(mood: mood, size: 56, audioLevel: 0.6) } }
            .padding(20)
            .background(DS.Colors.background)
    }
}
#endif
