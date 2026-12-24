//
//  MarkChip.swift
//  leanring-buddy
//
//  The small "Clear" button near the newest mark, shown when marks do not go by themselves. It is
//  the only part of the overlay that takes clicks: a tiny window of its own, as large as the button,
//  so everything around it stays usable. It never takes the keyboard from the app in front, and it is
//  never in Thambi's own screenshots.
//

import AppKit
import SwiftUI

@MainActor
final class MarkChipPanelController {
    private var panel: NSPanel?
    private var hostingView: ChipHostingView?

    /// `region` and `taken` are places on the screen `displayFrame`, from its top left.
    func show(title: String, beside region: CGRect, taken: [CGRect], on displayFrame: CGRect, onClear: @escaping () -> Void) {
        let panel = panel ?? makePanel()
        self.panel = panel
        let chip = MarkChip(title: title, onClear: onClear)
        let content: ChipHostingView
        if let hostingView, hostingView.rootView.title == title {
            hostingView.rootView = chip
            content = hostingView
        } else {
            content = ChipHostingView(rootView: chip)
            hostingView = content
            panel.contentView = content
        }
        let place = MarkGuide.chipRect(size: content.fittingSize, beside: region, taken: taken, on: displayFrame.size)
        let frame = CGRect(x: displayFrame.minX + place.minX, y: displayFrame.maxY - place.maxY, width: place.width, height: place.height)
        if panel.frame != frame { panel.setFrame(frame, display: true) }
        if !panel.isVisible { panel.orderFrontRegardless() }
    }

    func hide() {
        guard let panel, panel.isVisible else { return }
        panel.orderOut(nil)
    }

    private func makePanel() -> NSPanel {
        let panel = NSPanel(contentRect: CGRect(x: 0, y: 0, width: 60, height: MarkChip.height), styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.appearance = NSAppearance(named: .darkAqua)
        // Above the overlay, which covers the whole screen and lets every click through.
        panel.level = NSWindow.Level(rawValue: NSWindow.Level.screenSaver.rawValue + 1)
        panel.collectionBehavior = [.canJoinAllSpaces, .stationary, .fullScreenAuxiliary, .ignoresCycle]
        panel.hidesOnDeactivate = false
        panel.isReleasedWhenClosed = false
        panel.becomesKeyOnlyIfNeeded = true
        return panel
    }
}

/// The first click counts, although another app is in front.
private final class ChipHostingView: NSHostingView<MarkChip> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

struct MarkChip: View {
    let title: String
    let onClear: () -> Void

    static let height: CGFloat = 26

    @State private var isHovered = false
    @Environment(\.colorSchemeContrast) private var contrast

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous)
        Button(action: onClear) {
            Text(title)
                .font(DS.font(12, .semibold))
                .foregroundColor(.white)
                .padding(.horizontal, 10)
                .frame(height: Self.height)
                .background(shape.fill(DS.Colors.captionBar))
                .overlay(shape.fill(Color.white.opacity(isHovered ? DS.StateLayer.pressed : 0)))
                .overlay(shape.strokeBorder(Color.white.opacity(contrast == .increased ? 0.9 : 0.28), lineWidth: 1))
                .contentShape(shape)
        }
        .buttonStyle(.plain)
        .fixedSize()
        .onHover { isHovered = $0 }
        .pointerCursor()
        .help("Clear Thambi's marks (Escape, or \(BuddyPushToTalkShortcut.clearMarksShortcutDisplayText))")
        .accessibilityLabel("Clear Thambi's marks")
    }
}
