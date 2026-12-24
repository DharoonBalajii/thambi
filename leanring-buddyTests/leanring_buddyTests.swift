//
//  leanring_buddyTests.swift
//  leanring-buddyTests
//
//  What needs the app itself to check: 3D scenes, colours, the library on disk. The rules are
//  tested without Xcode, by scripts/run-tests.sh.
//

import AppKit
import SceneKit
import SwiftUI
import Testing
@testable import Thambi

@MainActor
struct PermissionTests {

    @Test func firstRequestUsesTheSystemPrompt() {
        #expect(WindowPositionManager.permissionRequestPresentationDestination(hasPermissionNow: false, hasAttemptedSystemPrompt: false) == .systemPrompt)
    }

    @Test func laterRequestsOpenSystemSettings() {
        #expect(WindowPositionManager.permissionRequestPresentationDestination(hasPermissionNow: false, hasAttemptedSystemPrompt: true) == .systemSettings)
    }

    @Test func screenRecordingGrantedBeforeIsTrusted() {
        #expect(WindowPositionManager.shouldTreatScreenRecordingPermissionAsGrantedForSessionLaunch(
            hasScreenRecordingPermissionNow: false, hasPreviouslyConfirmedScreenRecordingPermission: true))
    }
}

@MainActor
struct SafetyTests {

    @Test func testsNeverReadTheKeychain() {
        #expect(ThambiTestRun.isActive)
        for name in ThambiKeychain.KeyName.allCases { #expect(ThambiKeychain.read(name) == nil) }
    }
}

@MainActor
struct SceneTests {

    /// Every ready-made model, molecule and lattice: something to see, a camera, and every part named in
    /// the catalogue found in the model.
    @Test(arguments: ThambiDrawing.modelCatalogue.map(\.id))
    func modelBuilds(id: String) throws {
        let entry = try #require(ThambiDrawing.modelEntry(for: id))
        let parts = entry.parts.enumerated().map { ThambiDrawing.ShownPart(name: $1, step: $0) }
        let built = DrawingSceneBuilder.makeScene(for: .model(.init(id: id, shownParts: parts)), isMoving: false)
        #expect(hasGeometry(built.scene))
        #expect(built.camera.camera != nil)
        #expect(Set(built.stepNodes.map(\.step)).isSuperset(of: Set(0..<entry.parts.count)), "a part of \(id) has no place in the model")
    }

    @Test(arguments: ["molecule: H2O", "molecule: C6H6", "lattice: nacl", "lattice: diamond"])
    func shortFormBuilds(line: String) throws {
        let drawing = try #require(ThambiDrawing.parse("3d: Test\n\(line)"))
        #expect(hasGeometry(DrawingSceneBuilder.makeScene(for: drawing.content, isMoving: false).scene))
    }

    @Test func aFileThatIsNotAModelIsRefused() throws {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("\(UUID()).obj")
        try Data("not a model".utf8).write(to: file)
        defer { try? FileManager.default.removeItem(at: file) }
        #expect(ThambiModels.load(file) == nil)
    }

    private func hasGeometry(_ scene: SCNScene) -> Bool {
        var found = false
        scene.rootNode.enumerateHierarchy { node, stop in
            if node.geometry != nil { found = true; stop.pointee = true }
        }
        return found
    }
}

/// Text has to be readable: WCAG asks for 4.5:1 for normal text.
@MainActor
struct ContrastTests {

    private static let surfaces: [(String, Color)] = [
        ("background", DS.Colors.background), ("surface1", DS.Colors.surface1), ("surface2", DS.Colors.surface2), ("surface3", DS.Colors.surface3)
    ]
    private static let texts: [(String, Color)] = [
        ("primary", DS.Colors.textPrimary), ("secondary", DS.Colors.textSecondary), ("tertiary", DS.Colors.textTertiary),
        ("accent", DS.Colors.accentText), ("cool", DS.Colors.cool), ("destructive", DS.Colors.destructiveText),
        ("success", DS.Colors.success), ("warning", DS.Colors.warningText)
    ]

    @Test(arguments: [NSAppearance.Name.aqua, .darkAqua])
    func textIsReadable(name: NSAppearance.Name) throws {
        for (textName, text) in Self.texts {
            for (surfaceName, surface) in Self.surfaces {
                let ratio = try contrast(text, surface, in: name)
                #expect(ratio >= 4.5, "\(textName) on \(surfaceName) in \(name.rawValue) is \(ratio)")
            }
        }
        let button = try contrast(DS.Colors.textOnAccent, DS.Colors.accent, in: name)
        #expect(button >= 4.5, "the main button's label in \(name.rawValue) is \(button)")
    }

    private func contrast(_ first: Color, _ second: Color, in name: NSAppearance.Name) throws -> Double {
        let appearance = try #require(NSAppearance(named: name))
        var values: [Double] = []
        appearance.performAsCurrentDrawingAppearance {
            values = [first, second].compactMap { NSColor($0).usingColorSpace(.sRGB).map(luminance) }
        }
        try #require(values.count == 2)
        return (values.max()! + 0.05) / (values.min()! + 0.05)
    }

    private func luminance(_ color: NSColor) -> Double {
        let parts = [color.redComponent, color.greenComponent, color.blueComponent].map { part -> Double in
            let part = Double(part)
            return part <= 0.03928 ? part / 12.92 : pow((part + 0.055) / 1.055, 2.4)
        }
        return 0.2126 * parts[0] + 0.7152 * parts[1] + 0.0722 * parts[2]
    }
}

/// A file goes in, and a question finds it. In a folder of its own, never the real library.
@MainActor
struct LibraryTests {

    @Test func addedFileIsFound() async throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("thambi-tests-\(UUID())", isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        // Registered, so it is only ever in this process and never saved.
        UserDefaults.standard.register(defaults: ["ThambiDebugLibraryDirectory": folder.path])
        try #require(StudyLibraryStore.baseDirectory.path == folder.path)

        let file = folder.appendingPathComponent("osmosis.txt")
        try "Osmosis is the movement of water across a semipermeable membrane from low to high solute concentration. It needs no energy from the cell and stops at equilibrium.".write(to: file, atomically: true, encoding: .utf8)
        let store = StudyLibraryStore()
        store.add([file], subject: "Biology")
        for _ in 0..<100 where store.passages().isEmpty { try await Task.sleep(for: .milliseconds(100)) }
        #expect(store.subjects.contains("Biology"))
        var found = await store.sources(for: "what is osmosis")
        for _ in 0..<50 where found.sources.isEmpty {
            try await Task.sleep(for: .milliseconds(100))
            found = await store.sources(for: "what is osmosis")
        }
        #expect(found.isRelevant)
        #expect(found.sources.first?.text.contains("semipermeable") == true)
        #expect(await store.sources(for: "what is osmosis", subject: "History").sources.isEmpty)
    }
}

struct PageTests {

    @Test @MainActor func everyPageHasAShortcutAndASymbolThatExists() {
        #expect(MainWindowPage.ordered.count == 9)
        #expect(!MainWindowPage.ordered.contains(.whatLeaves), "there is no tenth number key")
        for page in MainWindowPage.ordered + [.whatLeaves] {
            #expect(!page.title.isEmpty)
            #expect(NSImage(systemSymbolName: page.icon, accessibilityDescription: nil) != nil, "\(page.title) has no symbol")
        }
    }
}
