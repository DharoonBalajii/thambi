//
//  PhoneImport.swift
//  leanring-buddy
//
//  "From iPhone": macOS's own Continuity Camera. The menu lists nearby iPhones and iPads signed in
//  to the same Apple Account, and a photo or scanned pages come straight back into Thambi.
//

import AppKit
import SwiftUI

struct PhoneImportButton: View {
    let onReceive: ([URL]) -> Void

    var body: some View {
        WindowButton(title: "From iPhone", systemImage: "iphone") {}
            .allowsHitTesting(false)
            .accessibilityHidden(true)
            .overlay(PhoneImportHost(onReceive: onReceive))
            .fixedSize()
            .help("Photograph a page or scan notes with your iPhone")
    }
}

private struct PhoneImportHost: NSViewRepresentable {
    let onReceive: ([URL]) -> Void

    func makeNSView(context: Context) -> PhoneImportView { PhoneImportView() }
    func updateNSView(_ view: PhoneImportView, context: Context) { view.onReceive = onReceive }
}

/// macOS fills the menu's import item with the devices it finds, and hands what they send to the
/// view in the responder chain that says it accepts pictures.
private final class PhoneImportView: NSView, NSServicesMenuRequestor {
    var onReceive: (([URL]) -> Void)?

    override var acceptsFirstResponder: Bool { true }
    override func resetCursorRects() { addCursorRect(bounds, cursor: .pointingHand) }
    override func isAccessibilityElement() -> Bool { true }
    override func accessibilityRole() -> NSAccessibility.Role? { .menuButton }
    override func accessibilityLabel() -> String? { "Import from iPhone" }
    override func accessibilityPerformPress() -> Bool { openMenu(); return true }
    override func mouseDown(with event: NSEvent) { openMenu() }
    override func keyDown(with event: NSEvent) {
        if [" ", "\r"].contains(event.charactersIgnoringModifiers) { openMenu() } else { super.keyDown(with: event) }
    }
    override func drawFocusRingMask() { NSBezierPath(roundedRect: bounds, xRadius: 6, yRadius: 6).fill() }
    override var focusRingMaskBounds: NSRect { bounds }

    private func openMenu() {
        window?.makeFirstResponder(self)
        let menu = NSMenu()
        let item = NSMenuItem(title: "No iPhone or iPad nearby", action: nil, keyEquivalent: "")
        item.identifier = NSMenuItem.importFromDeviceIdentifier
        menu.addItem(item)
        menu.popUp(positioning: nil, at: NSPoint(x: 0, y: -4), in: self)
    }

    override func validRequestor(forSendType sendType: NSPasteboard.PasteboardType?, returnType: NSPasteboard.PasteboardType?) -> Any? {
        if let returnType, NSImage.imageTypes.contains(returnType.rawValue) || returnType == .pdf { return self }
        return super.validRequestor(forSendType: sendType, returnType: returnType)
    }

    func readSelection(from pasteboard: NSPasteboard) -> Bool {
        let folder = StudyLibraryStore.baseDirectory.appendingPathComponent("From iPhone", isDirectory: true)
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        let stamp = Date().formatted(.verbatim("\(year: .defaultDigits)-\(month: .twoDigits)-\(day: .twoDigits) \(hour: .twoDigits(clock: .twentyFourHour, hourCycle: .zeroBased)).\(minute: .twoDigits).\(second: .twoDigits)", timeZone: .current, calendar: .current))
        var urls: [URL] = []
        for (index, item) in (pasteboard.pasteboardItems ?? []).enumerated() {
            let name = "iPhone \(stamp)\(index == 0 ? "" : " \(index + 1)")"
            let data: Data?, file: URL
            if let pdf = item.data(forType: .pdf) {
                (data, file) = (pdf, folder.appendingPathComponent(name + ".pdf"))
            } else if let jpeg = item.data(forType: NSPasteboard.PasteboardType("public.jpeg")) {
                (data, file) = (jpeg, folder.appendingPathComponent(name + ".jpg"))
            } else if let type = item.availableType(from: NSImage.imageTypes.map { NSPasteboard.PasteboardType($0) }), let raw = item.data(forType: type),
                      let bitmap = NSBitmapImageRep(data: raw) {
                (data, file) = (bitmap.representation(using: .jpeg, properties: [.compressionFactor: 0.85]), folder.appendingPathComponent(name + ".jpg"))
            } else {
                continue
            }
            if let data, (try? data.write(to: file, options: .atomic)) != nil { urls.append(file) }
        }
        guard !urls.isEmpty else { return false }
        onReceive?(urls)
        return true
    }
}
