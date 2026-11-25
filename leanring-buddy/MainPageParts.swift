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

struct PageHeader<Trailing: View>: View {
    let title: String
    let subtitle: String
    @ViewBuilder let trailing: () -> Trailing

    var body: some View {
        HStack(alignment: .center, spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                    .font(DS.font(20, .semibold))
                    .foregroundColor(DS.Colors.textPrimary)
                    .accessibilityAddTraits(.isHeader)
                Text(subtitle)
                    .font(DS.font(12))
                    .foregroundColor(DS.Colors.textTertiary)
                    .lineLimit(1)
            }
            Spacer()
            trailing()
        }
        .padding(.horizontal, 28)
        .padding(.top, 46)
        .padding(.bottom, 16)
    }
}

struct WindowButton: View {
    enum Prominence { case primary, secondary }
    let title: String
    var systemImage: String? = nil
    var prominence: Prominence = .secondary
    var isEnabled = true
    let action: () -> Void

    @State private var isHovered = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 6) {
                if let systemImage { Image(systemName: systemImage).font(DS.font(11, .semibold)) }
                Text(title).font(DS.font(13, .medium))
            }
            .foregroundColor(!isEnabled ? DS.Colors.textSecondary : (prominence == .primary ? DS.Colors.textOnAccent : DS.Colors.textPrimary))
            .padding(.horizontal, 12)
            .frame(height: 30)
            .background(
                RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous)
                    .fill(prominence == .primary && isEnabled ? (isHovered ? DS.Colors.accentHover : DS.Colors.accent) : (isHovered ? DS.Colors.surface3 : DS.Colors.surface2))
            )
            .overlay(
                RoundedRectangle(cornerRadius: DS.CornerRadius.small, style: .continuous)
                    .strokeBorder(prominence == .primary && isEnabled ? Color.clear : (isEnabled ? DS.Colors.borderStrong : DS.Colors.borderSubtle), lineWidth: 1)
            )
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .disabled(!isEnabled)
        .onHover { isHovered = $0 && isEnabled }
        .pointerCursor(isEnabled: isEnabled)
    }
}
