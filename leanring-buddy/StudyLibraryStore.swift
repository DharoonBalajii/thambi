//
//  StudyLibraryStore.swift
//  leanring-buddy
//
//  Your study library on disk: the materials you add (PDFs, Word files, slides, photos of notes,
//  text) and the notes Thambi writes for you, read once and kept as searchable passages.
//
//  • Everything lives in ~/Library/Application Support/Thambi/Library and .../Notes on this Mac.
//    Originals are never moved, changed or uploaded; only their text is kept.
//  • Reading text from pictures (scans, photos of notes) and finding passages by meaning both use
//    Apple's on-device models, so adding a material is free and private.
//  • Remove a material and its passages are deleted with it.
//

import AppKit
import Combine
import Foundation
import ImageIO
import NaturalLanguage
import PDFKit
import Vision

// MARK: - Reading files (runs off the main thread)

nonisolated enum StudyMaterialReader {

    struct ReadResult: Sendable {
        var pageTexts: [String]
        var pagesReadFromPictures: Int
    }

    enum ReadError: LocalizedError {
        case unsupported(String)
        case unreadable(String)
        case empty(String)
        case tooLarge(String)
        case notWhatItSays(String)

        var errorDescription: String? {
            switch self {
            case .unsupported(let name): return "\(name) can't be read. Export it as PDF or Word first."
            case .unreadable(let name): return "\(name) couldn't be opened. It may be locked or damaged."
            case .empty(let name): return "No text was found in \(name)."
            case .tooLarge(let name): return "\(name) is too large to read. Split it into smaller files, or export the chapters you need as PDF."
            case .notWhatItSays(let name): return "\(name) isn't really the kind of file its name says, so Thambi didn't open it."
            }
        }
    }

    static let maximumPages = 1_200
    static let maximumPicturePages = 80

    static func read(_ fileURL: URL, kind: StudyMaterial.Kind) throws -> ReadResult {
        let name = fileURL.lastPathComponent
        let fileExtension = fileURL.pathExtension.lowercased()
        let values = try? fileURL.resourceValues(forKeys: [.fileSizeKey, .isDirectoryKey])
        // An .rtfd is a folder; anything else must be a plain file of a sensible size.
        if values?.isDirectory == true, fileExtension != "rtfd" { throw ReadError.unreadable(name) }
        if (values?.fileSize ?? 0) > StudyFileCheck.maximumBytes(for: kind) { throw ReadError.tooLarge(name) }
        // Check the first bytes before any reader sees the file.
        if values?.isDirectory != true, StudyFileCheck.contentMatches(fileExtension: fileExtension, header: header(of: fileURL)) == false {
            throw ReadError.notWhatItSays(name)
        }
        switch kind {
        case .pdf:
            guard let document = PDFDocument(url: fileURL), !document.isLocked else { throw ReadError.unreadable(name) }
            var pageTexts: [String] = []
            var picturePages = 0
            for pageIndex in 0..<min(document.pageCount, maximumPages) {
                guard let page = document.page(at: pageIndex) else { pageTexts.append(""); continue }
                var text = page.string ?? ""
                // A scanned page has no text layer: read it from its picture instead.
                if text.trimmingCharacters(in: .whitespacesAndNewlines).count < 25, picturePages < maximumPicturePages {
                    let thumbnail = page.thumbnail(of: NSSize(width: 1700, height: 2200), for: .mediaBox)
                    if let image = thumbnail.cgImage(forProposedRect: nil, context: nil, hints: nil) {
                        text = recognizedText(in: image)
                        picturePages += 1
                    }
                }
                pageTexts.append(text)
            }
            return ReadResult(pageTexts: pageTexts, pagesReadFromPictures: picturePages)

        case .image:
            return ReadResult(pageTexts: [recognizedText(in: try readingImage(of: fileURL))], pagesReadFromPictures: 1)

        case .slides:
            guard fileExtension == "pptx" else { throw ReadError.unsupported(name) }
            try refuseZipBomb(fileURL)
            return ReadResult(pageTexts: try slideTexts(ofPowerPoint: fileURL), pagesReadFromPictures: 0)

        case .document:
            // HTML is read as plain text here: handing it to the system's HTML reader would load
            // the pictures and styles it links to from the internet.
            if ["html", "htm"].contains(fileExtension) {
                guard let data = try? Data(contentsOf: fileURL) else { throw ReadError.unreadable(name) }
                let html = String(data: data, encoding: .utf8) ?? String(decoding: data, as: UTF8.self)
                return ReadResult(pageTexts: [StudyFileCheck.textOfHTML(html)], pagesReadFromPictures: 0)
            }
            // Always say which format the file is, so the system never guesses (and never picks HTML).
            let documentTypes: [String: NSAttributedString.DocumentType] = [
                "docx": .officeOpenXML, "doc": .docFormat, "rtf": .rtf, "rtfd": .rtfd, "odt": .openDocument
            ]
            guard var documentType = documentTypes[fileExtension] else { throw ReadError.unsupported(name) }
            if fileExtension == "doc", header(of: fileURL).starts(with: Array("{\\rtf".utf8)) { documentType = .rtf }
            if ["docx", "odt"].contains(fileExtension) { try refuseZipBomb(fileURL) }
            guard let attributed = try? NSAttributedString(url: fileURL, options: [.documentType: documentType], documentAttributes: nil) else {
                throw ReadError.unreadable(name)
            }
            return ReadResult(pageTexts: [attributed.string], pagesReadFromPictures: 0)

        case .text, .note:
            guard let data = try? Data(contentsOf: fileURL) else { throw ReadError.unreadable(name) }
            let text = String(data: data, encoding: .utf8) ?? String(decoding: data, as: UTF8.self)
            return ReadResult(pageTexts: [text], pagesReadFromPictures: 0)
        }
    }

    /// The first kilobytes of a file, to check what it really is.
    private static func header(of fileURL: URL) -> [UInt8] {
        guard let handle = try? FileHandle(forReadingFrom: fileURL) else { return [] }
        defer { try? handle.close() }
        return [UInt8]((try? handle.read(upToCount: 8_192)) ?? Data())
    }

    /// A picture, checked and shrunk for reading: the size is read from its header first, so a
    /// picture that would take gigabytes to open is refused without being opened.
    private static func readingImage(of fileURL: URL) throws -> CGImage {
        let name = fileURL.lastPathComponent
        guard let source = CGImageSourceCreateWithURL(fileURL as CFURL, [kCGImageSourceShouldCache: false] as CFDictionary),
              CGImageSourceGetCount(source) > 0,
              let properties = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any],
              let width = properties[kCGImagePropertyPixelWidth] as? Int,
              let height = properties[kCGImagePropertyPixelHeight] as? Int, width > 0, height > 0 else {
            throw ReadError.unreadable(name)
        }
        guard width * height <= StudyFileCheck.maximumImagePixels else { throw ReadError.tooLarge(name) }
        let options: [CFString: Any] = [
            kCGImageSourceCreateThumbnailFromImageAlways: true,
            kCGImageSourceCreateThumbnailWithTransform: true,
            kCGImageSourceShouldCacheImmediately: true,
            kCGImageSourceThumbnailMaxPixelSize: min(max(width, height), StudyFileCheck.readingImageSide)
        ]
        guard let image = CGImageSourceCreateThumbnailAtIndex(source, 0, options as CFDictionary) else { throw ReadError.unreadable(name) }
        return image
    }

    /// Refuses a zip (a .pptx or .docx) that would unpack into something enormous.
    private static func refuseZipBomb(_ fileURL: URL) throws {
        guard let totals = StudyFileCheck.zipTotals(fromSummary: runUnzip(["-Zt", fileURL.path])) else {
            throw ReadError.unreadable(fileURL.lastPathComponent)
        }
        if StudyFileCheck.isZipBomb(files: totals.files, uncompressed: totals.uncompressed, compressed: totals.compressed) {
            throw ReadError.tooLarge(fileURL.lastPathComponent)
        }
    }

    // MARK: Page pictures for reading with AI

    /// Pages worth reading with AI: those with no text of their own, or every page when asked.
    static func pagesToReadWithAI(_ fileURL: URL, kind: StudyMaterial.Kind, everyPage: Bool) -> [Int] {
        guard kind == .pdf else { return kind == .image ? [1] : [] }
        guard let document = PDFDocument(url: fileURL), !document.isLocked else { return [] }
        return (0..<min(document.pageCount, maximumPages)).filter { index in
            everyPage || (document.page(at: index)?.string ?? "").trimmingCharacters(in: .whitespacesAndNewlines).count < 25
        }.map { $0 + 1 }
    }

    /// One page as a JPEG, small enough to send. Pages count from 1.
    static func pagePicture(_ fileURL: URL, kind: StudyMaterial.Kind, page: Int) -> Data? {
        let side = StudyPageReading.longestImageSide
        var picture: CGImage?
        if kind == .pdf {
            picture = PDFDocument(url: fileURL)?.page(at: page - 1)?
                .thumbnail(of: NSSize(width: side, height: side), for: .mediaBox).cgImage(forProposedRect: nil, context: nil, hints: nil)
        } else if kind == .image, let source = CGImageSourceCreateWithURL(fileURL as CFURL, nil), (try? readingImage(of: fileURL)) != nil {
            picture = CGImageSourceCreateThumbnailAtIndex(source, 0, [
                kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceCreateThumbnailWithTransform: true,
                kCGImageSourceThumbnailMaxPixelSize: side
            ] as CFDictionary)
        }
        // Redrawn, so nothing hidden in the file (the place a photo was taken) goes along.
        return picture.flatMap { NSBitmapImageRep(cgImage: $0).representation(using: .jpeg, properties: [.compressionFactor: 0.75]) }
    }

    /// Text in a picture, using Apple's on-device text recognition.
    static func recognizedText(in image: CGImage) -> String {
        let request = VNRecognizeTextRequest()
        request.recognitionLevel = .accurate
        request.usesLanguageCorrection = true
        let handler = VNImageRequestHandler(cgImage: image, options: [:])
        guard (try? handler.perform([request])) != nil, let observations = request.results else { return "" }
        // Lines come back top to bottom; join them into paragraphs where the gap is small.
        return observations.compactMap { $0.topCandidates(1).first?.string }.joined(separator: "\n")
    }

    /// A .pptx is a zip of XML files; each slide's words sit in <a:t> elements. Read with the
    /// system's own unzip tool, nothing installed.
    static func slideTexts(ofPowerPoint fileURL: URL) throws -> [String] {
        let listing = runUnzip(["-Z1", fileURL.path])
        let slideNames = listing.components(separatedBy: .newlines)
            .filter { $0.range(of: #"^ppt/slides/slide\d{1,5}\.xml$"#, options: .regularExpression) != nil }
            .sorted { slideNumber($0) < slideNumber($1) }
            .prefix(maximumPages)
        guard !slideNames.isEmpty else { throw ReadError.unreadable(fileURL.lastPathComponent) }
        return slideNames.map { slideName in
            let xml = runUnzip(["-p", fileURL.path, slideName])
            guard let regex = try? NSRegularExpression(pattern: #"<a:t>([^<]*)</a:t>"#) else { return "" }
            let pieces = regex.matches(in: xml, range: NSRange(xml.startIndex..., in: xml)).compactMap { match in
                Range(match.range(at: 1), in: xml).map { String(xml[$0]) }
            }
            return pieces.joined(separator: "\n")
                .replacingOccurrences(of: "&amp;", with: "&").replacingOccurrences(of: "&lt;", with: "<")
                .replacingOccurrences(of: "&gt;", with: ">").replacingOccurrences(of: "&quot;", with: "\"")
                .replacingOccurrences(of: "&apos;", with: "'")
        }
    }

    private static func slideNumber(_ name: String) -> Int {
        Int(name.filter(\.isNumber)) ?? 0
    }

    private static func runUnzip(_ arguments: [String]) -> String {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/unzip")
        process.arguments = arguments
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = FileHandle.nullDevice
        process.standardInput = FileHandle.nullDevice
        do { try process.run() } catch { return "" }
        // A damaged file must not keep unzip running for ever.
        let watchdog = DispatchWorkItem { if process.isRunning { process.terminate() } }
        DispatchQueue.global(qos: .utility).asyncAfter(deadline: .now() + 20, execute: watchdog)
        defer { watchdog.cancel() }
        // A slide's XML is small; anything far bigger is not a real slide (or is a zip bomb).
        var data = Data()
        let handle = pipe.fileHandleForReading
        while let chunk = try? handle.read(upToCount: 65_536), !chunk.isEmpty {
            data.append(chunk)
            if data.count > 8_000_000 { process.terminate(); break }
        }
        process.waitUntilExit()
        return String(decoding: data, as: UTF8.self)
    }
}

// MARK: - Meaning vectors (Apple's on-device sentence model)

nonisolated enum StudyMeaning {
    /// Nil when this Mac has no English sentence model; search then uses words alone.
    static func vectors(for texts: [String]) -> [[Float]] {
        guard let embedding = NLEmbedding.sentenceEmbedding(for: .english) else { return texts.map { _ in [] } }
        return texts.map { text in
            // The model reads the start of a passage best; long text adds time, not meaning.
            let input = String(text.prefix(700))
            return embedding.vector(for: input).map { $0.map(Float.init) } ?? []
        }
    }
}

// MARK: - The library

@MainActor
final class StudyLibraryStore: ObservableObject {

    static let shared = StudyLibraryStore()

    struct ImportItem: Identifiable, Equatable {
        let id = UUID()
        var fileName: String
        var status: Status
        enum Status: Equatable { case reading, failed(String) }
    }

    @Published private(set) var materials: [StudyMaterial] = []
    @Published private(set) var importItems: [ImportItem] = []
    @Published private(set) var isLoaded = false

    /// A note to show when the Notes page opens (from ⌘K).
    @Published var noteToOpen: UUID?

    private var passagesByMaterial: [UUID: [StudyPassage]] = [:]
    private var searchIndex = StudyLibrary.SearchIndex(passages: [])

    static let notesSubject = "My notes"
    /// Files added at once (a folder can hold many more).
    static let maximumFilesPerAdd = 200

    var subjects: [String] {
        Array(Set(materials.map(\.subject))).sorted { lhs, rhs in
            if lhs == Self.notesSubject { return false }
            if rhs == Self.notesSubject { return true }
            return lhs.localizedCaseInsensitiveCompare(rhs) == .orderedAscending
        }
    }

    var totalPassageCount: Int { materials.reduce(0) { $0 + $1.passageCount } }

    // MARK: Places on disk

    nonisolated static var baseDirectory: URL {
        #if DEBUG
        // Test runs keep their library apart from the real one.
        if let testDirectory = UserDefaults.standard.string(forKey: "ThambiDebugLibraryDirectory") {
            return URL(fileURLWithPath: testDirectory, isDirectory: true)
        }
        #endif
        return FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Thambi", isDirectory: true)
    }
    nonisolated static var libraryDirectory: URL { baseDirectory.appendingPathComponent("Library", isDirectory: true) }
    nonisolated static var notesDirectory: URL { baseDirectory.appendingPathComponent("Notes", isDirectory: true) }
    nonisolated private static var materialsFile: URL { libraryDirectory.appendingPathComponent("materials.json") }
    nonisolated private static func passagesFile(for materialID: UUID) -> URL {
        libraryDirectory.appendingPathComponent("passages/\(materialID.uuidString).json")
    }

    // MARK: Loading

    func loadIfNeeded() {
        guard !isLoaded else { return }
        isLoaded = true
        Task {
            let loaded = await Task.detached(priority: .userInitiated) { () -> ([StudyMaterial], [UUID: [StudyPassage]]) in
                // An unreadable list is moved aside rather than overwritten by the next import.
                guard let materials = ThambiFiles.load([StudyMaterial].self, from: Self.materialsFile) else { return ([], [:]) }
                var passages: [UUID: [StudyPassage]] = [:]
                for material in materials {
                    // A material whose passages can't be read stays listed (dropping it here would
                    // make the loss permanent at the next save); it just isn't searched until re-added.
                    if let decoded = ThambiFiles.load([StudyPassage].self, from: Self.passagesFile(for: material.id)) {
                        passages[material.id] = decoded
                    } else {
                        print("⚠️ Library: passages missing for one material; it stays listed")
                    }
                }
                return (materials, passages)
            }.value
            materials = loaded.0
            passagesByMaterial = loaded.1
            await rebuildIndex()
            print("📚 Library: \(materials.count) materials, \(totalPassageCount) passages")
        }
    }

    /// Limits how many files are read at once.
    private static let readingSlots = ReadingSlots(count: 2)
    private var indexIsStale = false

    /// The search index is rebuilt once a batch of files has been read, not after every file
    /// (each rebuild goes through every passage in the library).
    private func rebuildIndexWhenImportsFinish() async {
        guard indexIsStale, !importItems.contains(where: { $0.status == .reading }) else { return }
        indexIsStale = false
        await rebuildIndex()
    }

    private func rebuildIndex() async {
        subjectMemoryCache.removeAll()
        let allPassages = materials.flatMap { passagesByMaterial[$0.id] ?? [] }
        searchIndex = await Task.detached(priority: .userInitiated) { StudyLibrary.SearchIndex(passages: allPassages) }.value
    }

    /// In order on ThambiFiles' queue: two imports finishing together can't leave the older list on disk.
    private func saveMaterialsList() {
        ThambiFiles.write(materials, to: Self.materialsFile)
    }

    // MARK: Adding

    /// Adds files (folders are opened, and their name becomes the subject unless one is given).
    func add(_ urls: [URL], subject: String?) {
        loadIfNeeded()
        var work: [(url: URL, subject: String)] = []
        for url in urls {
            var isDirectory: ObjCBool = false
            guard FileManager.default.fileExists(atPath: url.path, isDirectory: &isDirectory) else { continue }
            // An .rtfd looks like a folder but is one document.
            if isDirectory.boolValue, url.pathExtension.lowercased() != "rtfd" {
                let folderSubject = subject ?? StudyLibrary.cleanedSubjectName(url.lastPathComponent)
                // Links inside a folder are skipped: a shared folder of "notes" could otherwise point
                // at any file on this Mac, whose text would then be sent with questions. The walk
                // stops early, so dropping a huge folder (a whole home folder) can't stall the app.
                let folderPath = url.resolvingSymlinksInPath().standardizedFileURL.path
                let keys: [URLResourceKey] = [.isSymbolicLinkKey, .isRegularFileKey, .isPackageKey]
                let enumerator = FileManager.default.enumerator(at: url, includingPropertiesForKeys: keys, options: [.skipsHiddenFiles, .skipsPackageDescendants])
                var visited = 0
                while let fileURL = enumerator?.nextObject() as? URL, work.count < Self.maximumFilesPerAdd, visited < 20_000 {
                    visited += 1
                    guard StudyLibrary.kind(forFileExtension: fileURL.pathExtension) != nil,
                          let values = try? fileURL.resourceValues(forKeys: Set(keys)), values.isSymbolicLink != true,
                          values.isRegularFile == true || (values.isPackage == true && fileURL.pathExtension.lowercased() == "rtfd"),
                          StudyFileCheck.isPath(fileURL.resolvingSymlinksInPath().standardizedFileURL.path, inside: folderPath) else { continue }
                    work.append((fileURL, folderSubject))
                }
            } else {
                work.append((url, subject ?? "General"))
            }
        }
        for item in work.prefix(Self.maximumFilesPerAdd) {
            addFile(item.url, subject: item.subject, kind: nil)
        }
    }

    @discardableResult
    private func addFile(_ fileURL: URL, subject: String, kind requestedKind: StudyMaterial.Kind?) -> UUID? {
        guard let kind = requestedKind ?? StudyLibrary.kind(forFileExtension: fileURL.pathExtension) else {
            importItems.append(ImportItem(fileName: fileURL.lastPathComponent, status: .failed("\(fileURL.lastPathComponent) can't be read. Thambi reads PDF, Word, PowerPoint, pictures and text files.")))
            return nil
        }
        let importItem = ImportItem(fileName: fileURL.lastPathComponent, status: .reading)
        importItems.append(importItem)
        // Adding the same file again replaces it.
        let replacedID = materials.first(where: { $0.sourcePath == fileURL.path })?.id
        let materialID = replacedID ?? UUID()

        Task {
            // Two files are read at a time: a folder of 200 PDFs and scans read all at once would
            // fill the memory and make every one of them slower.
            await Self.readingSlots.acquire()
            let outcome = await Task.detached(priority: .userInitiated) { () -> Result<(StudyMaterial, [StudyPassage]), Error> in
                do {
                    let readResult = try StudyMaterialReader.read(fileURL, kind: kind)
                    var passages: [StudyPassage] = []
                    for (pageIndex, pageText) in readResult.pageTexts.enumerated() {
                        let hasPages = readResult.pageTexts.count > 1 || kind == .pdf
                        for passageText in StudyLibrary.passages(fromPageText: pageText) {
                            passages.append(StudyPassage(materialID: materialID, page: hasPages ? pageIndex + 1 : nil, text: passageText))
                            if passages.count >= StudyLibrary.maximumPassagesPerMaterial { break }
                        }
                    }
                    // A picture this Mac can't read stays in the library, so it can be read with AI.
                    guard !passages.isEmpty || readResult.pagesReadFromPictures > 0 else { throw StudyMaterialReader.ReadError.empty(fileURL.lastPathComponent) }
                    let vectors = StudyMeaning.vectors(for: passages.map(\.text))
                    for index in passages.indices { passages[index].meaning = vectors[index] }

                    let material = StudyMaterial(
                        id: materialID,
                        title: StudyLibrary.displayTitle(forFileName: fileURL.lastPathComponent),
                        subject: subject, kind: kind, sourcePath: fileURL.path,
                        pageCount: readResult.pageTexts.count, passageCount: passages.count,
                        characterCount: passages.reduce(0) { $0 + $1.text.count }, addedAt: Date(),
                        pagesReadFromPictures: readResult.pagesReadFromPictures,
                        looksGarbled: [.pdf, .image].contains(kind) && (passages.isEmpty || StudyPageReading.looksGarbled(passages.prefix(12).map(\.text).joined(separator: " "))) ? true : nil
                    )
                    try FileManager.default.createDirectory(at: Self.passagesFile(for: materialID).deletingLastPathComponent(), withIntermediateDirectories: true)
                    try JSONEncoder().encode(passages).write(to: Self.passagesFile(for: materialID), options: .atomic)
                    return .success((material, passages))
                } catch {
                    return .failure(error)
                }
            }.value
            await Self.readingSlots.release()

            switch outcome {
            case .success(let (material, passages)):
                importItems.removeAll { $0.id == importItem.id }
                materials.removeAll { $0.id == material.id }
                materials.insert(material, at: 0)
                passagesByMaterial[material.id] = passages
                saveMaterialsList()
                indexIsStale = true
                await rebuildIndexWhenImportsFinish()
                print("📚 Added \(material.kind.rawValue): \(material.pageCount) pages, \(material.passageCount) passages")
            case .failure(let error):
                if let index = importItems.firstIndex(where: { $0.id == importItem.id }) {
                    importItems[index].status = .failed(error.localizedDescription)
                }
                await rebuildIndexWhenImportsFinish()
            }
        }
        return materialID
    }

    // MARK: Reading pages with AI

    /// Sends the pictures of the given pages to the AI and keeps what it reads in place of what
    /// was there. Started only by the student, who has seen the pages and the cost.
    func readWithAI(_ material: StudyMaterial, pages: [Int]) {
        let item = ImportItem(fileName: material.title, status: .reading)
        let pages = Array(pages.prefix(StudyPageReading.maximumPagesAtOnce))
        guard !pages.isEmpty, !importItems.contains(where: { $0.fileName.hasPrefix(material.title) && $0.status == .reading }) else { return }
        importItems.append(item)
        let fileURL = URL(fileURLWithPath: material.sourcePath)
        let hasPages = material.kind == .pdf
        Task {
            var read: [Int: String] = [:]
            var problem: String?
            for (count, page) in pages.enumerated() {
                setImportItem(item.id, fileName: pages.count > 1 ? "\(material.title), page \(count + 1) of \(pages.count)" : material.title)
                guard let picture = await Task.detached(priority: .userInitiated, operation: { StudyMaterialReader.pagePicture(fileURL, kind: material.kind, page: page) }).value else {
                    problem = "The original of \(material.title) couldn't be opened. Was it moved?"
                    break
                }
                do {
                    let reply = try await StudyAI.complete(system: StudyPageReading.systemPrompt, document: nil, prompt: StudyPageReading.prompt(page: page, title: material.title),
                                                           images: [(picture, "the page")], maximumOutputTokens: StudyPageReading.maximumOutputTokens)
                    if let text = StudyPageReading.text(fromReply: reply.text) { read[page] = text }
                } catch {
                    problem = StudyAI.friendlyError(error)
                    break
                }
            }
            if !read.isEmpty { await replaceText(of: material.id, pages: read, hasPages: hasPages) }
            if let problem, let index = importItems.firstIndex(where: { $0.id == item.id }) {
                importItems[index].status = .failed(read.isEmpty ? problem : "\(read.count) of \(pages.count) pages of \(material.title) were read. \(problem)")
            } else if read.isEmpty, let index = importItems.firstIndex(where: { $0.id == item.id }) {
                importItems[index].status = .failed("No readable text was found in \(material.title).")
            } else {
                importItems.removeAll { $0.id == item.id }
            }
        }
    }

    private func setImportItem(_ id: UUID, fileName: String) {
        if let index = importItems.firstIndex(where: { $0.id == id }) { importItems[index].fileName = fileName }
    }

    private func replaceText(of materialID: UUID, pages: [Int: String], hasPages: Bool) async {
        guard materials.contains(where: { $0.id == materialID }) else { return }
        let kept = (passagesByMaterial[materialID] ?? []).filter { passage in hasPages && pages[passage.page ?? 0] == nil }
        let passages = await Task.detached(priority: .userInitiated) { () -> [StudyPassage] in
            var fresh: [StudyPassage] = []
            for (page, text) in pages {
                fresh += StudyLibrary.passages(fromPageText: text).map { StudyPassage(materialID: materialID, page: hasPages ? page : nil, text: $0) }
            }
            let vectors = StudyMeaning.vectors(for: fresh.map(\.text))
            for index in fresh.indices { fresh[index].meaning = vectors[index] }
            // Reading order, so quizzes and subject memory still run through the book.
            let all = Array((kept + fresh).enumerated()).sorted { ($0.element.page ?? 0, $0.offset) < ($1.element.page ?? 0, $1.offset) }.map(\.element)
            let limited = Array(all.prefix(StudyLibrary.maximumPassagesPerMaterial))
            if let data = try? JSONEncoder().encode(limited) { try? data.write(to: Self.passagesFile(for: materialID), options: .atomic) }
            return limited
        }.value
        guard let index = materials.firstIndex(where: { $0.id == materialID }) else {
            try? FileManager.default.removeItem(at: Self.passagesFile(for: materialID))
            return
        }
        passagesByMaterial[materialID] = passages
        materials[index].passageCount = passages.count
        materials[index].characterCount = passages.reduce(0) { $0 + $1.text.count }
        materials[index].pagesReadWithAI = Array(Set(materials[index].pagesReadWithAI ?? []).union(pages.keys)).sorted()
        materials[index].looksGarbled = nil
        saveMaterialsList()
        await rebuildIndex()
    }

    func dismissImportItem(_ item: ImportItem) {
        importItems.removeAll { $0.id == item.id }
    }

    func remove(_ material: StudyMaterial) {
        materials.removeAll { $0.id == material.id }
        passagesByMaterial[material.id] = nil
        try? FileManager.default.removeItem(at: Self.passagesFile(for: material.id))
        // Only Thambi's own files are ever deleted, and only from its Notes folder.
        if let ownFile = Self.ownFile(of: material) { try? FileManager.default.removeItem(atPath: ownFile) }
        saveMaterialsList()
        Task { await rebuildIndex() }
    }

    /// The path of a file Thambi made for the student, a note or a saved marked screen in its Notes
    /// folder. Nil for everything the student added: those are never touched.
    private static func ownFile(of material: StudyMaterial) -> String? {
        guard material.kind == .note || material.kind == .image else { return nil }
        let path = URL(fileURLWithPath: material.sourcePath).resolvingSymlinksInPath().standardizedFileURL.path
        return StudyFileCheck.isPath(path, inside: notesDirectory.resolvingSymlinksInPath().standardizedFileURL.path) ? path : nil
    }

    func isSavedByThambi(_ material: StudyMaterial) -> Bool { material.kind == .note || Self.ownFile(of: material) != nil }

    /// Removes every added material at once (the originals stay where they are; notes and saved
    /// marked screens are kept).
    func removeAllMaterials() {
        let removed = materials.filter { !isSavedByThambi($0) }
        guard !removed.isEmpty else { return }
        for material in removed {
            passagesByMaterial[material.id] = nil
            try? FileManager.default.removeItem(at: Self.passagesFile(for: material.id))
        }
        materials.removeAll { material in removed.contains { $0.id == material.id } }
        saveMaterialsList()
        Task { await rebuildIndex() }
    }

    func move(_ material: StudyMaterial, toSubject subject: String) {
        guard let index = materials.firstIndex(where: { $0.id == material.id }) else { return }
        materials[index].subject = StudyLibrary.cleanedSubjectName(subject)
        saveMaterialsList()
        Task { await rebuildIndex() }
    }

    func revealOriginal(_ material: StudyMaterial) {
        let url = URL(fileURLWithPath: material.sourcePath)
        if FileManager.default.fileExists(atPath: url.path) {
            NSWorkspace.shared.activateFileViewerSelecting([url])
        }
    }

    func openOriginal(_ material: StudyMaterial) {
        let url = URL(fileURLWithPath: material.sourcePath)
        if FileManager.default.fileExists(atPath: url.path) { NSWorkspace.shared.open(url) }
    }

    // MARK: Subjects kept in memory

    /// Subjects the student chose to keep in memory. Questions about one of them carry the whole
    /// subject (up to about 15,000 tokens) in a block cached for an hour.
    @Published private(set) var memorySubjects: Set<String> = Set(UserDefaults.standard.stringArray(forKey: "studyMemorySubjects") ?? [])
    private var subjectMemoryCache: [String: (text: String, isComplete: Bool)] = [:]

    func isKeptInMemory(_ subject: String) -> Bool { memorySubjects.contains(subject) }

    func setKeptInMemory(_ subject: String, _ isKept: Bool) {
        if isKept { memorySubjects.insert(subject) } else { memorySubjects.remove(subject) }
        UserDefaults.standard.set(Array(memorySubjects).sorted(), forKey: "studyMemorySubjects")
    }

    /// The cached block for a subject kept in memory, or nil when it isn't kept.
    func subjectMemory(for subject: String?) -> (text: String, isComplete: Bool)? {
        guard let subject, memorySubjects.contains(subject) else { return nil }
        if let cached = subjectMemoryCache[subject] { return cached }
        guard let built = StudyLibrary.subjectMemory(subject: subject, materials: materials, passages: passagesByMaterial) else { return nil }
        subjectMemoryCache[subject] = built
        return built
    }

    /// Which kept subject a question belongs to: the chosen scope, or else the subject of the
    /// best passage found for it.
    func memorySubject(scope: String?, sources: [StudySource]) -> String? {
        if let scope { return memorySubjects.contains(scope) ? scope : nil }
        guard let best = sources.first, memorySubjects.contains(best.subject) else { return nil }
        return best.subject
    }

    // MARK: Notes

    /// Saves a note as a Markdown file and adds it to the library so later questions can find it.
    /// Only called in Write mode, or when the student saves their own note.
    @discardableResult
    func saveNote(title: String, markdown: String, replacing existingPath: String? = nil) -> URL? {
        let fileManager = FileManager.default
        try? fileManager.createDirectory(at: Self.notesDirectory, withIntermediateDirectories: true)
        let safeTitle = String(title.replacingOccurrences(of: #"[/:\\?%*|"<>]"#, with: "-", options: .regularExpression)
            .trimmingCharacters(in: .whitespaces).prefix(60))
        let baseName = safeTitle.isEmpty || safeTitle.hasPrefix(".") ? "Note" : safeTitle
        func freeFileURL() -> URL { Self.freeNotesFile(named: baseName, extension: "md") }
        let fileURL: URL
        if let existingPath {
            let existingURL = URL(fileURLWithPath: existingPath)
            if StudyLibrary.displayTitle(forFileName: existingURL.lastPathComponent) == StudyLibrary.displayTitle(forFileName: baseName + ".md") {
                fileURL = existingURL
            } else {
                // The title changed: the note's file is renamed to match, and its old entry goes.
                fileURL = freeFileURL()
                try? fileManager.moveItem(at: existingURL, to: fileURL)
                if let oldMaterial = materials.first(where: { $0.sourcePath == existingPath }) {
                    materials.removeAll { $0.id == oldMaterial.id }
                    passagesByMaterial[oldMaterial.id] = nil
                    try? fileManager.removeItem(at: Self.passagesFile(for: oldMaterial.id))
                    saveMaterialsList()
                }
            }
        } else {
            fileURL = freeFileURL()
        }
        do {
            try markdown.write(to: fileURL, atomically: true, encoding: .utf8)
        } catch {
            return nil
        }
        addFile(fileURL, subject: Self.notesSubject, kind: .note)
        return fileURL
    }

    /// A name in the Notes folder that is not taken: "Heaps.md", then "Heaps 2.md".
    private static func freeNotesFile(named baseName: String, extension fileExtension: String) -> URL {
        var candidate = notesDirectory.appendingPathComponent("\(baseName).\(fileExtension)")
        var counter = 2
        while FileManager.default.fileExists(atPath: candidate.path) {
            candidate = notesDirectory.appendingPathComponent("\(baseName) \(counter).\(fileExtension)")
            counter += 1
        }
        return candidate
    }

    /// Keeps a marked screen ("Save as picture") beside the notes. A note is plain text and can't
    /// hold a picture, so it is added to the library as a picture of its own, read on this Mac like
    /// any other. `title` must be fit for a file name.
    @discardableResult
    func savePicture(_ png: Data, title: String) -> URL? {
        try? FileManager.default.createDirectory(at: Self.notesDirectory, withIntermediateDirectories: true)
        let fileURL = Self.freeNotesFile(named: title, extension: "png")
        do { try png.write(to: fileURL, options: .atomic) } catch { return nil }
        loadIfNeeded()
        addFile(fileURL, subject: Self.notesSubject, kind: .image)
        return fileURL
    }

    func noteText(for material: StudyMaterial) -> String {
        (try? String(contentsOfFile: material.sourcePath, encoding: .utf8)) ?? ""
    }

    var notes: [StudyMaterial] { materials.filter { $0.kind == .note } }

    /// Passages in reading order, for quizzes, cards and revision. Nil subject and material means all.
    func passages(subject: String? = nil, materialID: UUID? = nil) -> [(passage: StudyPassage, material: StudyMaterial)] {
        materials
            .filter { material in
                if let materialID { return material.id == materialID }
                if let subject { return material.subject == subject }
                return true
            }
            .sorted { $0.addedAt < $1.addedAt }
            .flatMap { material in (passagesByMaterial[material.id] ?? []).map { ($0, material) } }
    }

    // MARK: Searching

    /// The best passages for a question, numbered as sources. Free: runs on this Mac.
    func sources(for question: String, subject: String? = nil, limit: Int = 6) async -> (sources: [StudySource], isRelevant: Bool) {
        let index = searchIndex
        guard !index.isEmpty else { return ([], false) }
        let allowed: Set<UUID>? = subject.map { chosen in Set(materials.filter { $0.subject == chosen }.map(\.id)) }
        let materialsByID = Dictionary(uniqueKeysWithValues: materials.map { ($0.id, $0) })
        return await Task.detached(priority: .userInitiated) {
            let questionMeaning = StudyMeaning.vectors(for: [question]).first ?? []
            let matches = StudyLibrary.search(question, questionMeaning: questionMeaning, in: index, allowedMaterials: allowed, limit: limit)
            let sources = StudyLibrary.sources(from: matches, in: index, materials: materialsByID)
            return (sources, StudyLibrary.matchesAreRelevant(matches))
        }.value
    }
}

/// A fixed number of turns: `acquire` waits for a free one, `release` hands it to the next waiter.
private actor ReadingSlots {
    private var free: Int
    private var waiting: [CheckedContinuation<Void, Never>] = []

    init(count: Int) { free = count }

    func acquire() async {
        if free > 0 {
            free -= 1
            return
        }
        await withCheckedContinuation { waiting.append($0) }
    }

    func release() {
        if waiting.isEmpty {
            free += 1
        } else {
            waiting.removeFirst().resume()
        }
    }
}
