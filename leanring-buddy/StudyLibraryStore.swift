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
        /// Something on a page can't be seen by a reader, and was left out.
        var leftOutHiddenText = false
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
            var leftOutHiddenText = false
            for pageIndex in 0..<min(document.pageCount, maximumPages) {
                guard let page = document.page(at: pageIndex) else { pageTexts.append(""); continue }
                let read = autoreleasepool { PDFPageText.read(page) }
                var text = read.text
                if read.leftOut { leftOutHiddenText = true }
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
            return ReadResult(pageTexts: pageTexts, pagesReadFromPictures: picturePages, leftOutHiddenText: leftOutHiddenText)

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

    /// A note that could not be written when the Notes page was left.
    struct UnsavedNote {
        /// The file it belongs to, if it has one yet.
        var path: String?
        var title: String
        var text: String
        /// What that file held when the student began to write.
        var seen: String?
    }
    var unsavedNote: UnsavedNote?

    /// A last try before Thambi quits: the disk may have room again.
    func saveUnsavedNote() {
        guard let note = unsavedNote else { return }
        let title = note.title.trimmingCharacters(in: .whitespaces).isEmpty ? "Untitled note" : note.title
        if saveNote(title: title, markdown: "# \(title)\n\n\(note.text)", replacing: note.path, seen: note.seen) != nil { unsavedNote = nil }
    }

    /// The file name of the note with edits on the Notes page that are not saved yet. Sync never
    /// writes in that one.
    var noteBeingEdited: String?
    /// Goes up when sync changed note files, so that the Notes page shows an open note as it is now.
    @Published private(set) var noteChangesBySync = 0

    private var passagesByMaterial: [UUID: [StudyPassage]] = [:]
    private var searchIndex = StudyLibrary.SearchIndex(passages: [])
    /// Files whose text is being read or waits for it, by the id of their entry. Saving a note again
    /// meanwhile reads it anew, and only the last reading counts.
    private var reading: [UUID: (item: UUID, path: String)] = [:]
    private var loading: Task<Void, Never>?
    /// Until the saved list has been read nothing may be saved over it.
    private var listWasRead = false
    private var savesOnceRead = false
    /// Where a deleted note goes. The tests have a folder of their own.
    var moveToTrash: (URL) throws -> Void = { try FileManager.default.trashItem(at: $0, resultingItemURL: nil) }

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
        guard loading == nil else { return }
        isLoaded = true
        loading = Task {
            let noteFiles = await Task.detached(priority: .userInitiated) { Self.noteFiles() }.value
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
            // What was added while the list was read stays in it.
            materials = StudyLibrary.joined(added: materials, saved: loaded.0)
            let listed = Set(materials.map(\.id))
            passagesByMaterial.merge(loaded.1.filter { listed.contains($0.key) }) { added, _ in added }
            for double in loaded.0 where !listed.contains(double.id) {
                ThambiFiles.delete(Self.passagesFile(for: double.id))
                savesOnceRead = true
            }
            listWasRead = true
            takeInNotes(noteFiles)
            if savesOnceRead { saveMaterialsList() }
            await rebuildIndex()
            print("📚 Library: \(materials.count) materials, \(totalPassageCount) passages")
        }
    }

    /// Reads the saved list if that has not been done, and waits until it is there.
    func waitUntilLoaded() async {
        loadIfNeeded()
        await loading?.value
    }

    /// The Markdown files in the notes folder, oldest first. No links: they could point anywhere.
    nonisolated private static func noteFiles() -> [(file: URL, modified: Date)] {
        let keys: [URLResourceKey] = [.isRegularFileKey, .contentModificationDateKey, .fileSizeKey]
        let files = (try? FileManager.default.contentsOfDirectory(at: notesDirectory, includingPropertiesForKeys: keys, options: .skipsHiddenFiles)) ?? []
        return files.compactMap { file in
            guard file.pathExtension.lowercased() == "md", let values = try? file.resourceValues(forKeys: Set(keys)), values.isRegularFile == true,
                  let modified = values.contentModificationDate, (values.fileSize ?? 0) <= StudyFileCheck.maximumBytes(for: .note) else { return nil }
            return (notesDirectory.appendingPathComponent(file.lastPathComponent), modified)
        }
        .sorted { $0.modified < $1.modified }
    }

    /// Lists the notes whose file is there without an entry, and reads those whose text was not read
    /// since it was saved: Thambi was stopped in between.
    private func takeInNotes(_ files: [(file: URL, modified: Date)]) {
        for (file, modified) in files where FileManager.default.fileExists(atPath: file.path) {
            let known = materials.first { $0.sourcePath == file.path }
            if let known, known.addedAt >= modified, passagesByMaterial[known.id] != nil { continue }
            let subject = known?.subject ?? Self.notesSubject
            listNote(file, subject: subject, at: modified)
            addFile(file, subject: subject, kind: .note)
            savesOnceRead = true
        }
    }

    /// Limits how many files are read at once.
    private static let readingSlots = ReadingSlots(count: 2)
    private var indexIsStale = false
    /// Goes up with every rebuild. One that began earlier can end later, and then knows less.
    private var indexRound = 0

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
        indexRound += 1
        let round = indexRound
        let index = await Task.detached(priority: .userInitiated) { StudyLibrary.SearchIndex(passages: allPassages) }.value
        if round == indexRound { searchIndex = index }
    }

    /// In order on ThambiFiles' queue: two imports finishing together can't leave the older list on disk.
    private func saveMaterialsList() {
        guard listWasRead else {
            savesOnceRead = true
            loadIfNeeded()
            return
        }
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

    /// Adds one file and waits for it. True once it is in the library.
    func take(_ file: URL, subject: String) async -> Bool {
        await withCheckedContinuation { done in
            addFile(file, subject: subject, kind: nil) { done.resume(returning: self.materials.contains { $0.sourcePath == file.path }) }
        }
    }

    @discardableResult
    private func addFile(_ fileURL: URL, subject: String, kind requestedKind: StudyMaterial.Kind?, onEnd: (() -> Void)? = nil) -> UUID? {
        guard let kind = requestedKind ?? StudyLibrary.kind(forFileExtension: fileURL.pathExtension) else {
            importItems.append(ImportItem(fileName: fileURL.lastPathComponent, status: .failed("\(fileURL.lastPathComponent) can't be read. Thambi reads PDF, Word, PowerPoint, pictures and text files.")))
            onEnd?()
            return nil
        }
        let importItem = ImportItem(fileName: fileURL.lastPathComponent, status: .reading)
        importItems.append(importItem)
        // Adding the same file again replaces it, also while it is still being read.
        let replacedID = materials.first(where: { $0.sourcePath == fileURL.path })?.id ?? reading.first { $0.value.path == fileURL.path }?.key
        let materialID = replacedID ?? UUID()
        reading[materialID] = (importItem.id, fileURL.path)

        Task {
            defer { onEnd?() }
            // Two files are read at a time: a folder of 200 PDFs and scans read all at once would
            // fill the memory and make every one of them slower.
            await Self.readingSlots.acquire()
            // Saved again, renamed or removed meanwhile: there is a later reading, or nothing to read.
            guard reading[materialID]?.item == importItem.id else {
                await Self.readingSlots.release()
                importItems.removeAll { $0.id == importItem.id }
                await rebuildIndexWhenImportsFinish()
                return
            }
            let outcome = await Task.detached(priority: .userInitiated) { () -> Result<(StudyMaterial, [StudyPassage], Data), Error> in
                do {
                    let readResult = try StudyMaterialReader.read(fileURL, kind: kind)
                    // The place in this list is the page a citation names, so it never gets shorter.
                    let pageTexts = [.pdf, .slides].contains(kind) ? StudyLibrary.withoutRepeatedEdges(readResult.pageTexts) : readResult.pageTexts
                    let hasPages = readResult.pageTexts.count > 1 || kind == .pdf
                    var passages = StudyLibrary.passages(ofPages: pageTexts).map {
                        StudyPassage(materialID: materialID, page: hasPages ? $0.pageIndex + 1 : nil, text: $0.text)
                    }
                    // A picture this Mac can't read stays in the library, so it can be read with AI. A
                    // note may be as short as the student likes.
                    guard !passages.isEmpty || readResult.pagesReadFromPictures > 0 || kind == .note else { throw StudyMaterialReader.ReadError.empty(fileURL.lastPathComponent) }
                    let vectors = StudyMeaning.vectors(for: passages.map(\.text))
                    for index in passages.indices { passages[index].meaning = vectors[index] }

                    let material = StudyMaterial(
                        id: materialID,
                        title: StudyLibrary.displayTitle(forFileName: fileURL.lastPathComponent),
                        subject: subject, kind: kind, sourcePath: fileURL.path,
                        pageCount: readResult.pageTexts.count, passageCount: passages.count,
                        characterCount: passages.reduce(0) { $0 + $1.text.count }, addedAt: Date(),
                        pagesReadFromPictures: readResult.pagesReadFromPictures,
                        looksGarbled: [.pdf, .image].contains(kind) && (passages.isEmpty || StudyPageReading.looksGarbled(passages.prefix(12).map(\.text).joined(separator: " "))) ? true : nil,
                        leftOutHiddenText: readResult.leftOutHiddenText ? true : nil
                    )
                    return .success((material, passages, try JSONEncoder().encode(passages)))
                } catch {
                    return .failure(error)
                }
            }.value
            await Self.readingSlots.release()

            guard reading[materialID]?.item == importItem.id else {
                importItems.removeAll { $0.id == importItem.id }
                await rebuildIndexWhenImportsFinish()
                return
            }
            reading[materialID] = nil
            switch outcome {
            case .success(let (material, passages, encoded)):
                // Written only now: a reading that was overtaken must not leave its text on the disk.
                ThambiFiles.write(encoded: encoded, to: Self.passagesFile(for: material.id))
                importItems.removeAll { $0.id == importItem.id }
                if kind == .note, let index = materials.firstIndex(where: { $0.id == material.id }) {
                    // Listed since it was saved. It stays in the subject the student has put it in since.
                    materials[index].pageCount = material.pageCount
                    materials[index].passageCount = material.passageCount
                    materials[index].characterCount = material.characterCount
                } else {
                    materials.removeAll { $0.id == material.id }
                    materials.insert(material, at: 0)
                }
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
        let (passages, encoded) = await Task.detached(priority: .userInitiated) { () -> ([StudyPassage], Data?) in
            var fresh: [StudyPassage] = []
            for (page, text) in pages {
                fresh += StudyLibrary.passages(fromPageText: text).map { StudyPassage(materialID: materialID, page: hasPages ? page : nil, text: $0) }
            }
            let vectors = StudyMeaning.vectors(for: fresh.map(\.text))
            for index in fresh.indices { fresh[index].meaning = vectors[index] }
            // Reading order, so quizzes and subject memory still run through the book.
            let all = Array((kept + fresh).enumerated()).sorted { ($0.element.page ?? 0, $0.offset) < ($1.element.page ?? 0, $1.offset) }.map(\.element)
            let limited = Array(all.prefix(StudyLibrary.maximumPassagesPerMaterial))
            return (limited, try? JSONEncoder().encode(limited))
        }.value
        // Removed meanwhile: then nothing of it is written.
        guard let index = materials.firstIndex(where: { $0.id == materialID }) else { return }
        if let encoded { ThambiFiles.write(encoded: encoded, to: Self.passagesFile(for: materialID)) }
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

    /// False when a file Thambi made could not be moved to the Trash: then it is still there and still
    /// listed.
    @discardableResult
    func remove(_ material: StudyMaterial) -> Bool {
        // Only Thambi's own files ever go to the Trash, and only from its Notes folder. A file that is
        // listed twice goes with its last entry.
        if let ownFile = Self.ownFile(of: material), !materials.contains(where: { $0.id != material.id && $0.sourcePath == material.sourcePath }),
           FileManager.default.fileExists(atPath: ownFile) {
            do { try moveToTrash(URL(fileURLWithPath: ownFile)) } catch {
                print("⚠️ Library: a file couldn't be moved to the Trash")
                return false
            }
        }
        forget([material.id])
        saveMaterialsList()
        Task { await rebuildIndex() }
        return true
    }

    /// Takes entries out of the list with what was read from them. Their files are not touched.
    private func forget(_ ids: Set<UUID>) {
        materials.removeAll { ids.contains($0.id) }
        for id in ids {
            passagesByMaterial[id] = nil
            reading[id] = nil
            ThambiFiles.delete(Self.passagesFile(for: id))
        }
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
        forget(Set(removed.map(\.id)))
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

    /// Saves a note as a Markdown file and lists it at once; its text is read afterwards, so that later
    /// questions can find it. Nil when it could not be written: then the note that was there is still
    /// there. Only called in Write mode, or when the student saves their own note or asks for a revision.
    /// `seen` is what the file held when the student began to write in it. When it holds something else
    /// by now (the note was changed on the phone), that version is kept in a file of its own.
    @discardableResult
    func saveNote(title: String, markdown: String, replacing existingPath: String? = nil, seen: String? = nil) -> URL? {
        let fileManager = FileManager.default
        let safeTitle = String(title.replacingOccurrences(of: #"[/:\\?%*|"<>]"#, with: "-", options: .regularExpression)
            .trimmingCharacters(in: .whitespaces).prefix(60))
        let baseName = safeTitle.isEmpty || safeTitle.hasPrefix(".") ? "Note" : safeTitle
        // The note's own file is free for it: "Cells" may become "cells".
        func freeFileURL() -> URL { Self.freeNotesFile(named: baseName, extension: "md", own: existingPath) }
        var fileURL: URL
        if let existingPath {
            let existingURL = URL(fileURLWithPath: existingPath)
            if let seen, fileManager.fileExists(atPath: existingPath) {
                if let now = try? String(contentsOf: existingURL, encoding: .utf8) {
                    if now != seen, !keepOtherVersion(now, of: existingURL, unlike: markdown) { return nil }
                } else if !keepUnreadableVersion(of: existingURL) { return nil }
            }
            let hasTitle = StudyLibrary.displayTitle(forFileName: existingURL.lastPathComponent) == StudyLibrary.displayTitle(forFileName: baseName + ".md")
            // The title changed: the note's file is renamed to match, and its entry follows.
            fileURL = hasTitle ? existingURL : freeFileURL()
            let isRespelled = fileURL.path != existingPath && ThambiFiles.isSameFile(fileURL.path, existingPath)
            guard ThambiFiles.replace(isRespelled ? existingURL : fileURL, with: Data(markdown.utf8)) else { return nil }
            // The old file goes only now that the new one is on the disk.
            if isRespelled {
                if rename(existingPath, fileURL.path) != 0 { fileURL = existingURL }
            } else if fileURL.path != existingPath {
                try? fileManager.removeItem(at: existingURL)
            }
        } else {
            fileURL = freeFileURL()
            guard ThambiFiles.replace(fileURL, with: Data(markdown.utf8)) else { return nil }
        }
        listNote(fileURL, subject: Self.notesSubject, was: existingPath)
        saveMaterialsList()
        addFile(fileURL, subject: Self.notesSubject, kind: .note)
        return fileURL
    }

    /// Puts a note into the list, first. The entry keeps its id when the file had another name before.
    private func listNote(_ file: URL, subject: String, at date: Date = Date(), was before: String? = nil) {
        let known = materials.first { $0.sourcePath == before ?? file.path } ?? materials.first { $0.sourcePath == file.path }
        var note = known ?? StudyMaterial(id: UUID(), title: "", subject: subject, kind: .note, sourcePath: file.path, pageCount: 1, passageCount: 0, characterCount: 0, addedAt: date)
        note.title = StudyLibrary.displayTitle(forFileName: file.lastPathComponent)
        note.subject = subject
        note.sourcePath = file.path
        note.addedAt = date
        forget(Set(materials.filter { $0.id != note.id && $0.sourcePath == file.path }.map(\.id)))
        materials.removeAll { $0.id == note.id }
        materials.insert(note, at: 0)
        // What was read before is out of date. Without it the next launch reads the note again, should
        // Thambi be stopped before that is done now.
        ThambiFiles.delete(Self.passagesFile(for: note.id))
    }

    /// Another device changed the note while the student was writing in it here. False when its version
    /// can't be kept: then nothing may be written over it.
    private func keepOtherVersion(_ text: String, of file: URL, unlike markdown: String) -> Bool {
        let title = file.deletingPathExtension().lastPathComponent
        let document = SyncNotes.document(title: title, file: text), under = SyncNotes.hash(document).suffix(20)
        // The same words under another heading, or none at all, are not worth a file.
        guard under != SyncNotes.noText, under != SyncNotes.hash(markdown).suffix(20) else { return true }
        let titles = Set(((try? FileManager.default.contentsOfDirectory(atPath: Self.notesDirectory.path)) ?? []).map { ($0 as NSString).deletingPathExtension.lowercased() })
        let name = SyncNotes.freeTitle(SyncText.cut(title, to: 50) + " (copy)", taken: titles)
        let copy = Self.notesDirectory.appendingPathComponent(name + ".md")
        guard ThambiFiles.replace(copy, with: Data(SyncNotes.file(title: name, document: SyncNotes.copied(document)).utf8)) else { return false }
        listNote(copy, subject: Self.notesSubject)
        saveMaterialsList()
        addFile(copy, subject: Self.notesSubject, kind: .note)
        return true
    }

    /// The file is not text as Thambi writes it: another app saved it in another encoding, and the page
    /// shows some letters of it wrongly, or it can't be opened just now. As above, false when it can't be kept.
    private func keepUnreadableVersion(of file: URL) -> Bool {
        let copy = Self.freeNotesFile(named: file.deletingPathExtension().lastPathComponent + " (copy)", extension: "md")
        guard (try? FileManager.default.copyItem(at: file, to: copy)) != nil else { return false }
        listNote(copy, subject: Self.notesSubject)
        saveMaterialsList()
        addFile(copy, subject: Self.notesSubject, kind: .note)
        return true
    }

    /// Notes that sync wrote, renamed (`before` is the old file) or moved to the Trash. The files are in
    /// place already.
    func notesChangedBySync(written: [(file: URL, before: URL?)], removed: [URL]) {
        guard !written.isEmpty || !removed.isEmpty else { return }
        let gone = Set(removed.map(\.path))
        forget(Set(materials.filter { $0.kind == .note && gone.contains($0.sourcePath) }.map(\.id)))
        for (file, before) in written {
            let subject = materials.first { $0.sourcePath == (before ?? file).path }?.subject ?? Self.notesSubject
            listNote(file, subject: subject, was: before?.path)
            addFile(file, subject: subject, kind: .note)
        }
        saveMaterialsList()
        noteChangesBySync += 1
        if !removed.isEmpty { Task { await rebuildIndex() } }
    }

    /// A name in the Notes folder that is not taken: "Heaps.md", then "Heaps 2.md". `own` is the file
    /// that is getting the name, if it has one already.
    private static func freeNotesFile(named baseName: String, extension fileExtension: String, own: String? = nil) -> URL {
        var candidate = notesDirectory.appendingPathComponent("\(baseName).\(fileExtension)")
        var counter = 2
        while FileManager.default.fileExists(atPath: candidate.path), own.map({ ThambiFiles.isSameFile(candidate.path, $0) }) != true {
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
        (try? Data(contentsOf: URL(fileURLWithPath: material.sourcePath))).map { String(decoding: $0, as: UTF8.self) } ?? ""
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
    /// `dropsWeakOnes` for passages that go to the AI with a question, except in Restricted mode.
    func sources(for question: String, subject: String? = nil, limit: Int = 6, dropsWeakOnes: Bool = false) async -> (sources: [StudySource], isRelevant: Bool) {
        let index = searchIndex
        guard !index.isEmpty else { return ([], false) }
        let allowed: Set<UUID>? = subject.map { chosen in Set(materials.filter { $0.subject == chosen }.map(\.id)) }
        let materialsByID = Dictionary(uniqueKeysWithValues: materials.map { ($0.id, $0) })
        return await Task.detached(priority: .userInitiated) {
            let questionMeaning = StudyMeaning.vectors(for: [question]).first ?? []
            let found = StudyLibrary.search(question, questionMeaning: questionMeaning, in: index, allowedMaterials: allowed, limit: limit)
            let matches = dropsWeakOnes ? StudyLibrary.withoutWeakMatches(found) : found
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
