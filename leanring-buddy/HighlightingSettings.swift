//
//  HighlightingSettings.swift
//  leanring-buddy
//
//  "Highlighting" in the menu bar panel: how the marks look and how long they stay, with a small
//  slide that shows every change at once. And the row that is there while marks are on the screen,
//  with "Clear marks" and "Save as picture".
//

import SwiftUI

extension CompanionPanelView {

    var highlightingSummary: String {
        [markOptions.color.title, markOptions.style.title].joined(separator: ", ")
    }

    @ViewBuilder var highlightingRows: some View {
        // The slide at two thirds of its size fits the panel, and so do its lines.
        let scale = 288 / MarkSample.size.width
        MarkPreview(options: markOptions)
            .scaleEffect(scale)
            .frame(width: MarkSample.size.width * scale, height: MarkSample.size.height * scale)
            .padding(.vertical, 6)
        settingRow("Colour", help: "What Thambi marks on your screen. Your own pen is always orange.") {
            segmentedChoice(MarkColor.allCases.map { ($0.title, $0) }, selection: markOptions.color, onSelect: { change(\.color, to: $0) })
        }
        settingRow("Style", help: "Clean shapes, or slightly uneven ones like a teacher's pen") {
            segmentedChoice(MarkStyle.allCases.map { ($0.title, $0) }, selection: markOptions.style, onSelect: { change(\.style, to: $0) })
        }
        settingRow("Line") {
            segmentedChoice(MarkLine.allCases.map { ($0.title, $0) }, selection: markOptions.line, onSelect: { change(\.line, to: $0) })
        }
        settingRow("Blink", help: "A new mark blinks softly, twice. Never when Reduce Motion is on.") {
            smallToggle(Binding(get: { markOptions.blinks }, set: { change(\.blinks, to: $0) }), label: "Blink")
        }
        settingRow("Keep marks on screen", help: "Seven seconds are counted from when Thambi stops speaking") {
            Menu {
                ForEach(MarkKeep.allCases, id: \.self) { keep in
                    Button(action: { change(\.keep, to: keep) }) {
                        if keep == markOptions.keep { Label(keep.title, systemImage: "checkmark") } else { Text(keep.title) }
                    }
                }
            } label: {
                menuLabel(markOptions.keep.title)
            }
            .menuStyle(.borderlessButton)
            .menuIndicator(.hidden)
            .fixedSize()
        }
        settingRow("Prefer marks to the pointer", help: "Thambi marks the part it talks about instead of pointing at it") {
            smallToggle(Binding(get: { markOptions.prefersMarks }, set: { change(\.prefersMarks, to: $0) }), label: "Prefer marks to the pointer")
        }
        noteText("Clear marks with Escape or \(BuddyPushToTalkShortcut.clearMarksShortcutDisplayText). While marks are on the screen, this panel can also save them as a picture, drawn on the screenshot of your question.")
    }

    private func change<Value>(_ choice: WritableKeyPath<MarkOptions, Value>, to value: Value) {
        markOptions[keyPath: choice] = value
        ThambiSettings.markOptions = markOptions
    }
}

/// In the panel while Thambi's marks are on the screen.
struct MarksOnScreenRow: View {
    @ObservedObject var marks: MarkController

    var body: some View {
        if marks.isShowing || marks.savedStatus != nil {
            VStack(alignment: .leading, spacing: 5) {
                if marks.isShowing {
                    HStack(spacing: 8) {
                        button("Clear marks", help: "Take Thambi's marks off the screen (Escape, or \(BuddyPushToTalkShortcut.clearMarksShortcutDisplayText))") { marks.clear() }
                        if marks.hasPicture {
                            button("Save as picture", help: "Save the screenshot of your question with these marks in your library. Thambi doesn't look at the screen again.") { marks.saveAsPicture() }
                        }
                        Spacer(minLength: 0)
                    }
                }
                if let status = marks.savedStatus {
                    Text(status)
                        .font(DS.font(11))
                        .foregroundColor(DS.Colors.textTertiary)
                }
            }
            .padding(.horizontal, 16)
            .padding(.bottom, 14)
        }
    }

    private func button(_ title: String, help: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(title).font(DS.font(12, .medium))
        }
        .buttonStyle(WindowButtonStyle(prominence: .secondary, height: 24))
        .pointerCursor()
        .help(help)
    }
}
