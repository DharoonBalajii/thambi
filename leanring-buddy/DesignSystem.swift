//
//  DesignSystem.swift
//  leanring-buddy
//
//  The one source of colour, type, spacing, radii and motion for every Thambi surface.
//
//  Graphite: neutral grey chrome around a white (or near-black) sheet, so the content and the
//  two meaningful colours carry the page. The one primary button is ink, not a colour. Amber
//  means the person: a focused field, a count that wants them, the step waiting for approval.
//  Cool blue means Thambi: the mascot, his pointer arrow and what he is doing.
//  Over the screen, yellow is what Thambi marks and orange is the person's own pen.
//  Green and red are for status only. Words use SF Pro, measured values use SF Mono.
//  Every colour has an Increase Contrast value; every animation has a Reduce Motion fallback.
//

import SwiftUI
import AppKit

enum DS {

    // MARK: - Colour

    enum Colors {

        // Surfaces, from the window up. Each step is a little further from the background.

        /// The page fill: the sheet the content sits on, inset from the window chrome.
        static let background = Color(light: "#FFFFFF", dark: "#1B1B1E")
        /// The window chrome around the sheet, under the sidebar when it is opaque.
        static let chrome = Color(light: "#F2F2F3", dark: "#121214", lightContrast: "#E9E9EC", darkContrast: "#0C0C0E")
        /// Grouped areas: a list, a card, the sidebar when it is not translucent.
        static let surface1 = Color(light: "#F4F4F5", dark: "#1F1F22", lightContrast: "#EFEFF1", darkContrast: "#232327")
        /// Controls at rest and rows on hover.
        static let surface2 = Color(light: "#EDEDEF", dark: "#28282C", lightContrast: "#E4E4E7", darkContrast: "#2E2E33")
        /// Controls on hover, the selected row.
        static let surface3 = Color(light: "#E4E4E7", dark: "#323237", lightContrast: "#D9D9DE", darkContrast: "#3A3A40")
        /// Controls while pressed.
        static let surface4 = Color(light: "#D8D8DD", dark: "#3D3D43", lightContrast: "#C9C9D0", darkContrast: "#47474E")

        /// Hairlines between areas and around cards.
        static let borderSubtle = Color(light: "#E5E5E8", dark: "#2C2C30", lightContrast: "#B9B9C0", darkContrast: "#55555D")
        /// Edges of controls and fields.
        static let borderStrong = Color(light: "#CBCBD1", dark: "#45454C", lightContrast: "#8E8E96", darkContrast: "#7A7A83")

        static let textPrimary = Color(light: "#1C1C1E", dark: "#F3F3F4", lightContrast: "#000000", darkContrast: "#FFFFFF")
        static let textSecondary = Color(light: "#48484D", dark: "#BDBDC2", lightContrast: "#2C2C30", darkContrast: "#DADADE")
        /// Labels, timestamps and hints. Still at least 4.5:1 on every surface.
        static let textTertiary = Color(light: "#64646A", dark: "#9A9AA0", lightContrast: "#46464B", darkContrast: "#BBBBC0")
        /// Text on the amber fill.
        static let textOnAccent = Color(light: "#FFFFFF", dark: "#1E1405")

        /// The deepest well: text fields, and the mascot's eyes.
        static let well = Color(light: "#FFFFFF", dark: "#111113")
        /// The raised thumb of a segmented control: lighter than its track in both modes.
        static let controlThumb = Color(light: "#FFFFFF", dark: "#55555C", lightContrast: "#FFFFFF", darkContrast: "#66666E")

        // Ink: the one primary button on a page. Graphite, so amber stays a signal and not a fill.

        static let ink = Color(light: "#1C1C1E", dark: "#F1F1F3", lightContrast: "#000000", darkContrast: "#FFFFFF")
        static let inkHover = Color(light: "#3A3A3F", dark: "#D6D6DA", lightContrast: "#26262A", darkContrast: "#E6E6EA")
        /// Text on the ink fill.
        static let textOnInk = Color(light: "#FFFFFF", dark: "#141416")

        // Amber: the person. The current choice, a focused field, a count that wants attention.

        static let accent = Color(light: "#B45309", dark: "#F5A524", lightContrast: "#8A3F06", darkContrast: "#FFC266")
        static let accentHover = Color(light: "#9A4507", dark: "#F7B547", lightContrast: "#713305", darkContrast: "#FFD08A")
        /// Amber text and icons on any surface.
        static let accentText = Color(light: "#A14A08", dark: "#F5A524", lightContrast: "#7A3805", darkContrast: "#FFC266")
        /// A quiet amber wash behind the current choice.
        static let accentSubtle = Color(light: "#FCF0DC", dark: "#33260F", lightContrast: "#F7DFB5", darkContrast: "#4A3612")

        // Cool blue: Thambi. A clear blue, never violet.

        static let cool = Color(light: "#1B60C9", dark: "#6AAEFF", lightContrast: "#0F4FB3", darkContrast: "#99C8FF")
        static let coolDeep = Color(light: "#1857BA", dark: "#3D8BF2")
        static let coolSubtle = Color(light: "#E7F0FD", dark: "#15263D", lightContrast: "#CFE0FA", darkContrast: "#1D3556")
        /// The buddy, its labels and its arrow on screen. Readable over light and dark pages.
        /// The captions bar: graphite in both modes, since it sits over any page.
        static let captionBar = Color(light: "#1C1C1E", dark: "#1C1C1E")
        static let overlayCursorBlue = Color(hex: "#2F7CF6")

        // Yellow: what Thambi marks on the screen, or the colour the student chose for that. A mark
        // lands on any page, so each colour is brighter for dark places and deeper for light ones,
        // whatever the app's own appearance is. The values, and which one to use, are in `MarkPalette`.

        static let highlightYellow = Color(hex: MarkPalette.yellow.onDark)
        static let highlightYellowDeep = Color(hex: MarkPalette.yellow.onLight)
        static let highlightBlue = Color(hex: MarkPalette.blue.onDark)
        static let highlightBlueDeep = Color(hex: MarkPalette.blue.onLight)
        static let highlightPink = Color(hex: MarkPalette.pink.onDark)
        static let highlightPinkDeep = Color(hex: MarkPalette.pink.onLight)
        static let highlightGreen = Color(hex: MarkPalette.green.onDark)
        static let highlightGreenDeep = Color(hex: MarkPalette.green.onLight)
        /// Right and wrong on the student's own work.
        static let highlightTick = Color(hex: MarkPalette.tick.onDark)
        static let highlightTickDeep = Color(hex: MarkPalette.tick.onLight)
        static let highlightCross = Color(hex: MarkPalette.cross.onDark)
        static let highlightCrossDeep = Color(hex: MarkPalette.cross.onLight)
        /// Under every line of a mark, at 0.65, and the words on one.
        static let highlightEdge = Color(hex: MarkPalette.edge)

        /// The person's own pen over the screen, with its edge.
        static let penOrange = Color(hex: MarkPalette.pen)
        static let penEdge = Color(hex: MarkPalette.penEdge)

        /// Three extra hues used only inside drawings, where shapes need telling apart.
        static let drawingTeal = Color(hex: "#4FC4B8")
        static let drawingGrey = Color(hex: "#9DA2A8")
        static let drawingWhite = Color(hex: "#D5DAE0")

        // Status.

        static let destructive = Color(light: "#D12C2C", dark: "#F47171", lightContrast: "#A31515", darkContrast: "#FF9C9C")
        static let destructiveText = Color(light: "#B42323", dark: "#F47171", lightContrast: "#8E1212", darkContrast: "#FF9C9C")
        static let destructiveSubtle = Color(light: "#FCE9E9", dark: "#341B1C")
        static let success = Color(light: "#17713A", dark: "#4FD483", lightContrast: "#0D5629", darkContrast: "#7CE9A6")
        static let successSubtle = Color(light: "#E4F4E9", dark: "#14281B")
        static let warning = Color(light: "#8F4A06", dark: "#F5C04A")
        static let warningText = Color(light: "#8F4A06", dark: "#F5C04A", lightContrast: "#6B3604", darkContrast: "#FFD77D")
        /// Inline code.
        static let codeText = Color(light: "#1857BA", dark: "#9CC7FF")
    }

    /// Debug pictures of the Increase Contrast colours, without changing the system setting.
    nonisolated(unsafe) static var picturesUseIncreasedContrast = false

    // MARK: - Type
    // SF Pro for words, SF Mono for measured values and code. Indian scripts fall back to the
    // system fonts automatically.

    /// The interface font at a fixed size.
    static func font(_ size: CGFloat, _ weight: SwiftUI.Font.Weight = .regular) -> SwiftUI.Font {
        .system(size: size, weight: weight, design: .default)
    }

    /// The monospaced face, for keys, counts, prices, times and step numbers.
    static func mono(_ size: CGFloat, _ weight: SwiftUI.Font.Weight = .regular) -> SwiftUI.Font {
        .system(size: size, weight: weight, design: .monospaced)
    }

    /// The type scale. Pages use these names rather than sizes.
    enum Text {
        /// The page title in the toolbar at the top of the sheet.
        static let pageTitle = DS.font(15, .semibold)
        /// The one large line a page may open with (Today's greeting, an empty page).
        static let display = DS.font(26, .semibold)
        /// A heading inside a page ("Do next", "Sources").
        static let section = DS.font(15, .semibold)
        /// The title of a row or card.
        static let headline = DS.font(13, .semibold)
        static let body = DS.font(13)
        static let callout = DS.font(12)
        static let caption = DS.font(11)
        /// A small label above a group of controls.
        static let label = DS.font(11, .medium)
    }

    // MARK: - Spacing

    enum Spacing {
        static let xs: CGFloat = 4
        static let sm: CGFloat = 8
        static let md: CGFloat = 12
        static let lg: CGFloat = 16
        static let xl: CGFloat = 20
        static let xxl: CGFloat = 24
        static let xxxl: CGFloat = 32
    }

    /// Page geometry in the main window.
    enum Layout {
        /// Left and right margin of every page.
        static let pageGutter: CGFloat = 32
        /// Text and lists stop growing here, so lines stay readable on a wide window.
        static let readableWidth: CGFloat = 820
        static let sidebarWidth: CGFloat = 224
        /// The gap between the window edge and the content sheet.
        static let sheetInset: CGFloat = 8
        /// The toolbar at the top of every page.
        static let toolbarHeight: CGFloat = 52
        /// Height of a standard control (buttons, fields, segmented pickers).
        static let controlHeight: CGFloat = 28
        static let rowHeight: CGFloat = 28
    }

    // MARK: - Corner radii (Mac proportions)

    enum CornerRadius {
        /// Controls, tags, sidebar rows.
        static let small: CGFloat = 6
        /// Fields and small cards.
        static let medium: CGFloat = 8
        /// Cards and grouped lists.
        static let large: CGFloat = 10
        /// Floating panels and sheets.
        static let extraLarge: CGFloat = 12
    }

    // MARK: - Motion

    enum Animation {
        static let fast: Double = 0.12
        static let normal: Double = 0.2
        static let slow: Double = 0.35
    }

    /// Movement explains a change: where something came from, what it became, what is next. It
    /// never decorates. Springs are critically damped or close to it, so nothing bounces. With
    /// Reduce Motion every one of them becomes a short fade and nothing travels.
    enum Motion {
        /// Presses and small toggles.
        static let snappy = SwiftUI.Animation.spring(response: 0.22, dampingFraction: 0.86)
        /// A selection sliding to its new row, a ring filling, a row settling.
        static let settle = SwiftUI.Animation.spring(response: 0.38, dampingFraction: 0.88)
        /// Moving between pages and onboarding steps: quick out, gentle in.
        static let page = SwiftUI.Animation.timingCurve(0.2, 0.8, 0.2, 1, duration: 0.32)
        /// Something arriving for the first time.
        static let reveal = SwiftUI.Animation.spring(response: 0.5, dampingFraction: 0.9)
        /// What all of the above become with Reduce Motion.
        static let fade = SwiftUI.Animation.easeOut(duration: 0.15)
        /// The gap between rows of a list arriving one after another.
        static let stagger: Double = 0.06
        /// How far a thing travels as it arrives.
        static let rise: CGFloat = 10
        /// How far a step slides sideways in onboarding.
        static let slide: CGFloat = 28
        /// A pressed button sinks this much.
        static let pressedScale: CGFloat = 0.97

        // One set of timings, in seconds, and two curves, the same on Windows (`MarkMotion` has the
        // numbers). The marks and the overlay use them; new animations should too.

        static let quick = MarkMotion.quick
        static let normal = MarkMotion.normal
        static let slow = MarkMotion.slow
        /// For arriving: quick at first, gentle at the end. The curve of `MarkMotion.out`.
        static func out(_ duration: Double = normal) -> SwiftUI.Animation { .timingCurve(0.33, 1, 0.68, 1, duration: duration) }
        /// For moving: gentle at both ends. The curve of `MarkMotion.inOut`.
        static func inOut(_ duration: Double = normal) -> SwiftUI.Animation { .timingCurve(0.45, 0, 0.55, 1, duration: duration) }

        static func choose(_ animation: SwiftUI.Animation, reduceMotion: Bool) -> SwiftUI.Animation {
            reduceMotion ? fade : animation
        }

        /// Debug pictures draw everything at rest, without waiting for arrivals to finish.
        nonisolated(unsafe) static var picturesAreStill = false
    }

    enum StateLayer {
        static let hover: Double = 0.06
        static let pressed: Double = 0.12
    }
}

// MARK: - Shared surfaces

extension View {
    /// A grouped area: a hairline and a radius on the page, no fill by default. Never put one
    /// inside another, and prefer plain rows with hairlines between them where a list will do.
    func dsCard(padding: CGFloat = 16, fill: Color = Color.clear) -> some View {
        self
            .padding(padding)
            .background(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).fill(fill))
            .overlay(RoundedRectangle(cornerRadius: DS.CornerRadius.large, style: .continuous).strokeBorder(DS.Colors.borderSubtle, lineWidth: 1))
    }

    /// A small heading over a group of controls or rows.
    func dsSectionTitle() -> some View {
        self.font(DS.Text.section).foregroundColor(DS.Colors.textPrimary).accessibilityAddTraits(.isHeader)
    }

    /// Attaches the shared pointing-hand cursor treatment used across interactive controls.
    /// Disabled controls can opt out so they keep the default arrow cursor.
    func pointerCursor(isEnabled: Bool = true) -> some View {
        self.overlay {
            if isEnabled {
                PointerCursorView()
            }
        }
    }
}

/// Fades and lifts a view into place the first time it appears. `order` staggers rows of a list.
/// With Reduce Motion it only fades.
private struct DSArrival: ViewModifier {
    let order: Int
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var hasArrived = DS.Motion.picturesAreStill

    func body(content: Content) -> some View {
        content
            .opacity(hasArrived ? 1 : 0)
            .offset(y: hasArrived || reduceMotion ? 0 : DS.Motion.rise)
            .onAppear {
                guard !hasArrived else { return }
                let delay = Double(min(order, 8)) * DS.Motion.stagger
                withAnimation(reduceMotion ? DS.Motion.fade : DS.Motion.reveal.delay(delay)) { hasArrived = true }
            }
    }
}

extension View {
    /// Arrives with a short lift and fade; see `DS.Motion`.
    func dsArrival(order: Int = 0) -> some View { modifier(DSArrival(order: order)) }
}

/// What to show when a list or page has nothing yet: what it is for, and the one thing to do next.
struct DSEmptyState<Actions: View>: View {
    let systemImage: String
    let title: String
    let message: String
    @ViewBuilder var actions: () -> Actions

    var body: some View {
        VStack(spacing: 10) {
            Image(systemName: systemImage)
                .font(DS.font(26, .regular))
                .foregroundColor(DS.Colors.textTertiary)
                .padding(.bottom, 4)
                .accessibilityHidden(true)
            Text(title)
                .font(DS.font(15, .semibold))
                .foregroundColor(DS.Colors.textPrimary)
                .multilineTextAlignment(.center)
            Text(message)
                .font(DS.Text.body)
                .foregroundColor(DS.Colors.textSecondary)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 380)
                .fixedSize(horizontal: false, vertical: true)
            HStack(spacing: 8) { actions() }
                .padding(.top, 6)
        }
        .padding(32)
        .frame(maxWidth: .infinity)
    }
}

extension DSEmptyState where Actions == EmptyView {
    init(systemImage: String, title: String, message: String) {
        self.init(systemImage: systemImage, title: title, message: message) { EmptyView() }
    }
}

/// The native translucent sidebar and popover materials, so Thambi sits in the Mac like its own apps.
/// With Reduce Transparency the system draws them opaque by itself.
struct DSMaterial: NSViewRepresentable {
    var material: NSVisualEffectView.Material = .sidebar
    var blending: NSVisualEffectView.BlendingMode = .behindWindow

    func makeNSView(context: Context) -> NSVisualEffectView {
        let view = NSVisualEffectView()
        view.material = material
        view.blendingMode = blending
        view.state = .followsWindowActiveState
        return view
    }

    func updateNSView(_ view: NSVisualEffectView, context: Context) {
        view.material = material
        view.blendingMode = blending
    }
}

// MARK: - Pointer cursor (AppKit bridge)

/// Uses AppKit's cursor rects to show a pointing hand. More reliable than NSCursor.push()/pop()
/// inside SwiftUI's .onHover, because cursor rects are managed by the window.
private class PointerCursorNSView: NSView {
    override func resetCursorRects() {
        super.resetCursorRects()
        addCursorRect(bounds, cursor: .pointingHand)
    }

    override func hitTest(_ point: NSPoint) -> NSView? { nil }
}

private struct PointerCursorView: NSViewRepresentable {
    func makeNSView(context: Context) -> NSView { PointerCursorNSView() }

    func updateNSView(_ nsView: NSView, context: Context) {
        nsView.window?.invalidateCursorRects(for: nsView)
    }
}

// MARK: - Colour utilities

extension NSColor {
    convenience init(hexString: String) {
        var value: UInt64 = 0
        Scanner(string: hexString.replacingOccurrences(of: "#", with: "")).scanHexInt64(&value)
        self.init(srgbRed: CGFloat((value & 0xFF0000) >> 16) / 255, green: CGFloat((value & 0x00FF00) >> 8) / 255,
                  blue: CGFloat(value & 0x0000FF) / 255, alpha: 1)
    }
}

extension Color {
    /// A colour with light and dark values, and optional stronger values for Increase Contrast.
    /// It follows the appearance of the window it is drawn in.
    init(light: String, dark: String, lightContrast: String? = nil, darkContrast: String? = nil) {
        self.init(nsColor: NSColor(name: nil) { appearance in
            let isDark = appearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua
            // Increase Contrast. (AppKit hands colour providers a plain Aqua or Dark Aqua appearance,
            // so the system switch is read directly.)
            let isContrast = NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast || DS.picturesUseIncreasedContrast
            switch (isDark, isContrast) {
            case (true, true): return NSColor(hexString: darkContrast ?? dark)
            case (false, true): return NSColor(hexString: lightContrast ?? light)
            case (true, false): return NSColor(hexString: dark)
            case (false, false): return NSColor(hexString: light)
            }
        })
    }

    /// A fixed colour from a hex string like "#FF5733".
    init(hex: String) {
        var value: UInt64 = 0
        Scanner(string: hex.trimmingCharacters(in: .whitespacesAndNewlines).replacingOccurrences(of: "#", with: "")).scanHexInt64(&value)
        self.init(red: Double((value & 0xFF0000) >> 16) / 255, green: Double((value & 0x00FF00) >> 8) / 255, blue: Double(value & 0x0000FF) / 255)
    }
}
