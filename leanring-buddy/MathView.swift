//
//  MathView.swift
//  leanring-buddy
//
//  Draws a formula: fractions, roots, powers, sums with limits, matrices. Read aloud and copied as
//  one line of text.
//

import AppKit
import SwiftUI

/// The line a formula hangs on: where fraction bars and minus signs sit.
private extension VerticalAlignment {
    enum MathAxis: AlignmentID { static func defaultValue(in dimensions: ViewDimensions) -> CGFloat { dimensions[VerticalAlignment.center] } }
    static let mathAxis = VerticalAlignment(MathAxis.self)
}

struct FormulaView: View, Equatable {
    let latex: String
    var size: CGFloat = 17

    var body: some View {
        let node = StudyMath.parse(latex)
        ScrollView(.horizontal, showsIndicators: false) {
            MathNodeView(node: node, size: size)
                .foregroundColor(DS.Colors.textPrimary)
                .padding(.vertical, 6).padding(.horizontal, 2)
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(StudyMath.linear(node))
        .contextMenu {
            Button("Copy formula") { copy(StudyMath.linear(node)) }
            Button("Copy as LaTeX") { copy(latex) }
        }
    }

    private func copy(_ text: String) {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text, forType: .string)
    }
}

private struct MathNodeView: View {
    let node: MathNode
    let size: CGFloat

    private var small: CGFloat { max(9, size * 0.7) }
    private var rule: CGFloat { max(1, size * 0.055) }

    // Nested views of its own kind need type erasure, or the compiler can't settle on a type.
    var body: AnyView {
        switch node {
        case .text(let text, let style): return AnyView(symbol(text, style))
        case .row(let nodes):
            return AnyView(HStack(alignment: .mathAxis, spacing: 0) {
                ForEach(Array(nodes.enumerated()), id: \.offset) { index, child in
                    MathNodeView(node: child, size: size).padding(.horizontal, spacing(of: child, at: index, in: nodes))
                }
            })
        case .space(let width): return AnyView(Color.clear.frame(width: size * width, height: 1))
        case .fraction(let top, let bottom):
            return AnyView(VStack(spacing: size * 0.12) {
                MathNodeView(node: top, size: inner)
                Rectangle().frame(height: rule).alignmentGuide(.mathAxis) { $0[VerticalAlignment.center] }
                MathNodeView(node: bottom, size: inner)
            }
            .fixedSize()
            .alignmentGuide(.mathAxis) { $0[explicit: .mathAxis] ?? $0[VerticalAlignment.center] }
            .padding(.horizontal, size * 0.08))
        case .binomial(let top, let bottom):
            return AnyView(bracketed("(", VStack(spacing: size * 0.2) {
                MathNodeView(node: top, size: inner)
                MathNodeView(node: bottom, size: inner)
            }, ")"))
        case .root(let body, let index):
            return AnyView(HStack(alignment: .bottom, spacing: 0) {
                if let index {
                    MathNodeView(node: index, size: small * 0.8).offset(x: size * 0.12, y: -size * 0.42)
                }
                MathNodeView(node: body, size: size)
                    .padding(.leading, size * 0.62).padding(.trailing, size * 0.1).padding(.top, size * 0.2)
                    .overlay(RootShape(lead: size * 0.6).stroke(style: StrokeStyle(lineWidth: rule, lineJoin: .miter)))
            })
        case .script(let base, let sub, let sup, let stacked):
            if stacked {
                return AnyView(VStack(spacing: size * 0.06) {
                    if let sup { MathNodeView(node: sup, size: small) }
                    MathNodeView(node: base, size: size).alignmentGuide(.mathAxis) { $0[VerticalAlignment.center] }
                    if let sub { MathNodeView(node: sub, size: small) }
                }
                .fixedSize().padding(.horizontal, size * 0.06))
            }
            return AnyView(HStack(alignment: .mathAxis, spacing: 0) {
                MathNodeView(node: base, size: size)
                VStack(alignment: .leading, spacing: sub != nil && sup != nil ? size * 0.12 : 0) {
                    if let sup { MathNodeView(node: sup, size: small) }
                    if let sub { MathNodeView(node: sub, size: small) }
                }
                .alignmentGuide(.mathAxis) { dimensions in
                    // Above the line for a power, below it for an index.
                    if sup != nil && sub != nil { return dimensions[VerticalAlignment.center] }
                    return dimensions[VerticalAlignment.center] + (sup != nil ? size * 0.36 : -size * 0.36)
                }
                .padding(.leading, size * 0.04)
            })
        case .accent(let base, let mark):
            return AnyView(MathNodeView(node: base, size: size)
                .padding(.top, size * 0.16)
                .overlay(alignment: .top) {
                    if mark == "‾" {
                        Rectangle().frame(height: rule).padding(.horizontal, 1)
                    } else {
                        Text(mark).font(.system(size: size * (mark == "→" ? 0.55 : 0.75))).fixedSize().offset(y: mark == "→" ? -size * 0.16 : -size * 0.2)
                    }
                })
        case .delimited(let left, let body, let right): return AnyView(bracketed(left, MathNodeView(node: body, size: size), right))
        case .matrix(let rows, let left, let right):
            return AnyView(bracketed(left, Grid(alignment: left == "{" && right.isEmpty || left.isEmpty ? .leading : .center, horizontalSpacing: left.isEmpty && right.isEmpty ? size * 0.2 : size * 0.8, verticalSpacing: size * 0.4) {
                ForEach(Array(rows.enumerated()), id: \.offset) { _, row in
                    GridRow(alignment: .mathAxis) {
                        ForEach(Array(row.enumerated()), id: \.offset) { _, cell in MathNodeView(node: cell, size: size) }
                    }
                }
            }, right))
        }
    }

    private var inner: CGFloat { max(10, size * 0.88) }

    private func symbol(_ text: String, _ style: MathNode.Style) -> some View {
        let isBig = ["∑", "∏", "∫", "∬", "∭", "∮", "⋃", "⋂"].contains(text)
        let fontSize = isBig ? size * 1.5 : size
        var font = Font.custom("STIX Two Text", size: fontSize)
        if style == .variable { font = font.italic() }
        if style == .bold { font = font.bold() }
        return Text(text).font(font).fixedSize()
            .alignmentGuide(.mathAxis) { $0[.firstTextBaseline] - fontSize * (isBig ? 0.34 : 0.26) }
    }

    /// Space around signs: more for relations than for operators, none before the first.
    private func spacing(of child: MathNode, at index: Int, in nodes: [MathNode]) -> CGFloat {
        if case .text(let name, .upright) = child, StudyMath.functions.contains(name) { return size * 0.08 }
        guard case .text(let text, .symbol) = child else { return 0 }
        if ["=", "<", ">", "≤", "≥", "≠", "≈", "≡", "→", "⇒", "⇔", "←", "↦", "∈", "∉", "⊂", "⊆", "∝", "∼", "⇌"].contains(text) { return size * 0.26 }
        if ["+", "−", "±", "∓", "×", "·", "÷", "∗", "∪", "∩", "∧", "∨", "⊕", "⊗", "⋈"].contains(text) {
            if index == 0 { return 0 }
            if case .text(let before, .symbol) = nodes[index - 1], "([=<>≤≥,".contains(before) { return 0 }
            return size * 0.18
        }
        return text == "," ? size * 0.06 : 0
    }

    private func bracketed<Content: View>(_ left: String, _ content: Content, _ right: String) -> some View {
        HStack(alignment: .center, spacing: size * 0.08) {
            if !left.isEmpty { BracketView(symbol: left, isLeft: true, size: size, lineWidth: rule) }
            content
            if !right.isEmpty { BracketView(symbol: right, isLeft: false, size: size, lineWidth: rule) }
        }
        .fixedSize()
        .alignmentGuide(.mathAxis) { $0[VerticalAlignment.center] }
    }
}

/// A bracket as tall as what it holds.
private struct BracketView: View {
    let symbol: String
    let isLeft: Bool
    let size: CGFloat
    let lineWidth: CGFloat

    private var width: CGFloat {
        switch symbol {
        case "|", "∣": return size * 0.1
        case "‖": return size * 0.22
        case "{", "}": return size * 0.42
        default: return size * 0.3
        }
    }

    var body: some View {
        BracketShape(symbol: symbol).stroke(style: StrokeStyle(lineWidth: lineWidth * 1.15, lineCap: .round, lineJoin: .round))
            .frame(width: width).frame(maxHeight: .infinity).frame(minHeight: size * 1.1)
            .accessibilityHidden(true)
    }
}

private struct BracketShape: Shape {
    let symbol: String

    func path(in rect: CGRect) -> Path {
        var path = Path()
        let opensRight = ["(", "[", "{", "⟨", "⌊", "⌈"].contains(symbol)
        func point(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: opensRight ? rect.minX + x * rect.width : rect.maxX - x * rect.width, y: rect.minY + y * rect.height) }
        switch symbol {
        case "(", ")":
            path.move(to: point(0.85, 0))
            path.addCurve(to: point(0.85, 1), control1: point(-0.05, 0.28), control2: point(-0.05, 0.72))
        case "[", "]":
            path.move(to: point(0.9, 0)); path.addLine(to: point(0.2, 0)); path.addLine(to: point(0.2, 1)); path.addLine(to: point(0.9, 1))
        case "⌊", "⌋":
            path.move(to: point(0.2, 0)); path.addLine(to: point(0.2, 1)); path.addLine(to: point(0.9, 1))
        case "⌈", "⌉":
            path.move(to: point(0.9, 0)); path.addLine(to: point(0.2, 0)); path.addLine(to: point(0.2, 1))
        case "{", "}":
            path.move(to: point(0.95, 0))
            path.addCurve(to: point(0.05, 0.5), control1: point(0.1, 0.02), control2: point(0.95, 0.46))
            path.addCurve(to: point(0.95, 1), control1: point(0.95, 0.54), control2: point(0.1, 0.98))
        case "⟨", "⟩":
            path.move(to: point(0.9, 0)); path.addLine(to: point(0.1, 0.5)); path.addLine(to: point(0.9, 1))
        case "‖":
            path.move(to: point(0.2, 0)); path.addLine(to: point(0.2, 1))
            path.move(to: point(0.8, 0)); path.addLine(to: point(0.8, 1))
        default:
            path.move(to: point(0.5, 0)); path.addLine(to: point(0.5, 1))
        }
        return path
    }
}

private struct RootShape: Shape {
    let lead: CGFloat

    func path(in rect: CGRect) -> Path {
        var path = Path()
        path.move(to: CGPoint(x: rect.minX + lead * 0.08, y: rect.minY + rect.height * 0.58))
        path.addLine(to: CGPoint(x: rect.minX + lead * 0.3, y: rect.minY + rect.height * 0.52))
        path.addLine(to: CGPoint(x: rect.minX + lead * 0.55, y: rect.maxY - 1))
        path.addLine(to: CGPoint(x: rect.minX + lead * 0.95, y: rect.minY + 1))
        path.addLine(to: CGPoint(x: rect.maxX, y: rect.minY + 1))
        return path
    }
}
