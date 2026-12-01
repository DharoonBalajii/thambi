//
//  MainPageParts.swift
//  leanring-buddy
//
//  Pieces every page in the main window shares: the header and the buttons.
//

import AppKit
import Combine
import SwiftUI
import UniformTypeIdentifiers

// MARK: - Page header

/// The top of every page, drawn where a Mac toolbar sits: the page name, a short quiet note beside
/// it, and the page's actions on the right. A hairline separates it from the content.
struct PageHeader<Trailing: View>: View {
    let title: String
    let subtitle: String
    @ViewBuilder let trailing: () -> Trailing

    var body: some View {
        VStack(spacing: 0) {
            HStack(alignment: .center, spacing: 12) {
                HStack(alignment: .firstTextBaseline, spacing: 10) {
                    Text(title)
                        .font(DS.Text.pageTitle)
                        .foregroundColor(DS.Colors.textPrimary)
                        .lineLimit(1)
                        .layoutPriority(2)
                        .accessibilityAddTraits(.isHeader)
                    if !subtitle.isEmpty {
                        Text(subtitle)
                            .font(DS.Text.callout)
                            .foregroundColor(DS.Colors.textTertiary)
                            .lineLimit(1)
                            .truncationMode(.tail)
                            .help(subtitle)
                    }
                }
                .layoutPriority(1)
                Spacer(minLength: 16)
                HStack(spacing: 6) { trailing() }
            }
            .padding(.horizontal, 20)
            .frame(height: DS.Layout.toolbarHeight)
            Rectangle().fill(DS.Colors.borderSubtle).frame(height: 1)
        }
    }
}

/// The window's one button shape. Primary is ink (the page's one next step);
/// secondary is a quiet grey control; plain is text only, for low-weight actions.
struct WindowButton: View {
    enum Prominence { case primary, secondary, plain }
    let title: String
    var systemImage: String? = nil
    var prominence: Prominence = .secondary
    var isEnabled = true
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            HStack(spacing: 5) {
                if let systemImage { Image(systemName: systemImage).font(DS.font(12, .medium)).imageScale(.small) }
                Text(title).font(DS.font(13, .medium)).lineLimit(1)
            }
        }
        .buttonStyle(WindowButtonStyle(prominence: prominence, isEnabled: isEnabled))
        .disabled(!isEnabled)
        .pointerCursor(isEnabled: isEnabled)
    }
}

struct WindowButtonStyle: ButtonStyle {
    let prominence: WindowButton.Prominence
    var isEnabled = true
    /// The menu bar panel uses a smaller control than the window.
    var height: CGFloat = DS.Layout.controlHeight

    @State private var isHovered = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    func makeBody(configuration: Configuration) -> some View {
        let shape = RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous)
        let sinks = configuration.isPressed && isEnabled && !reduceMotion
        configuration.label
            .foregroundColor(foreground)
            .padding(.horizontal, prominence == .plain ? 6 : (height < DS.Layout.controlHeight ? 9 : 11))
            .frame(height: height)
            .background(shape.fill(fill(isPressed: configuration.isPressed)))
            .overlay(shape.strokeBorder(border, lineWidth: 1))
            .shadow(color: .black.opacity(prominence == .plain || !isEnabled ? 0 : 0.06), radius: 1, y: 0.5)
            .contentShape(shape)
            .onHover { isHovered = $0 && isEnabled }
            .scaleEffect(sinks ? DS.Motion.pressedScale : 1)
            .animation(.easeOut(duration: DS.Animation.fast), value: isHovered)
            .animation(DS.Motion.snappy, value: sinks)
    }

    private var foreground: Color {
        guard isEnabled else { return DS.Colors.textTertiary }
        switch prominence {
        case .primary: return DS.Colors.textOnInk
        case .secondary: return DS.Colors.textPrimary
        case .plain: return isHovered ? DS.Colors.textPrimary : DS.Colors.textSecondary
        }
    }

    private func fill(isPressed: Bool) -> Color {
        switch prominence {
        case .primary:
            guard isEnabled else { return DS.Colors.surface2 }
            return isPressed || isHovered ? DS.Colors.inkHover : DS.Colors.ink
        case .secondary:
            return isPressed ? DS.Colors.surface3 : (isHovered ? DS.Colors.surface1 : DS.Colors.background)
        case .plain:
            return isPressed ? DS.Colors.surface3 : (isHovered ? DS.Colors.surface2 : Color.clear)
        }
    }

    private var border: Color {
        switch prominence {
        case .primary: return isEnabled ? Color.clear : DS.Colors.borderSubtle
        case .secondary: return DS.Colors.borderStrong.opacity(0.55)
        case .plain: return Color.clear
        }
    }
}

extension View {
    /// The body of a page under its header: the page gutter, air under the hairline, and a width
    /// limit so rows and text do not stretch across a wide window.
    func pageContent(maxWidth: CGFloat = 1040) -> some View {
        self
            .frame(maxWidth: maxWidth, alignment: .topLeading)
            .padding(.horizontal, DS.Layout.pageGutter)
            .padding(.top, 28)
            .padding(.bottom, 40)
            .frame(maxWidth: .infinity, alignment: .topLeading)
    }
}
