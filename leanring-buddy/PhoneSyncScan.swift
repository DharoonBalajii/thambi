//
//  PhoneSyncScan.swift
//  leanring-buddy
//
//  The pages of one scan from the phone, checked and put together as one PDF. The pages came over the
//  network, so each has to be a complete JPEG of a sensible size before anything opens it for real.
//

import CoreGraphics
import Foundation
import ImageIO

nonisolated enum PhoneSyncScanResult: Equatable, Sendable {
    /// In the library: its pages can go from the server.
    case kept
    /// A page is not a real picture. Its pages are left alone.
    case unreadable
    /// The disk is full, say. It is offered again.
    case notSaved
}

nonisolated enum PhoneSyncScan {
    /// The phone shrinks a page to about two million pixels. A small file can claim to be a picture
    /// that would take gigabytes to open.
    static let sides = 16...10_000
    static let mostPixels = 40_000_000
    /// The longer side of a page in the PDF, in points: that of A4.
    static let pageSide = 842.0

    /// Where the PDF of a scan is kept. The folder is named after the scan, so taking the same scan
    /// twice (Thambi was closed in between) gives one file and not two.
    static func file(for scan: SyncScan, in folder: URL) -> URL {
        folder.appendingPathComponent(scan.id, isDirectory: true).appendingPathComponent(SyncNotes.fileTitle(scan.title) + ".pdf")
    }

    static func write(_ scan: SyncScan, to file: URL) -> PhoneSyncScanResult {
        guard let data = pdf(scan.pages) else { return .unreadable }
        return ThambiFiles.replace(file, with: data) ? .kept : .notSaved
    }

    /// One page for each picture, or nil when there are none or one of them is not a real picture.
    static func pdf(_ pages: [Data]) -> Data? {
        let data = NSMutableData()
        guard !pages.isEmpty, let consumer = CGDataConsumer(data: data),
              let document = CGContext(consumer: consumer, mediaBox: nil, [kCGPDFContextCreator: "Thambi"] as CFDictionary) else { return nil }
        for page in pages {
            // One picture in memory at a time.
            let isDrawn = autoreleasepool { () -> Bool in
                guard let picture = picture(page) else { return false }
                let scale = pageSide / Double(max(picture.width, picture.height))
                var box = CGRect(x: 0, y: 0, width: Double(picture.width) * scale, height: Double(picture.height) * scale)
                document.beginPage(mediaBox: &box)
                document.draw(picture, in: box)
                document.endPage()
                return true
            }
            guard isDrawn else { return nil }
        }
        document.closePDF()
        return data as Data
    }

    /// The picture, upright. Nil unless the data is one whole JPEG.
    static func picture(_ data: Data) -> CGImage? {
        guard let source = CGImageSourceCreateWithData(data as CFData, [kCGImageSourceShouldCache: false] as CFDictionary),
              CGImageSourceGetType(source) as String? == "public.jpeg", CGImageSourceGetCount(source) > 0,
              // The size is read from the start of the file, before the picture is opened.
              let properties = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any],
              let width = properties[kCGImagePropertyPixelWidth] as? Int, let height = properties[kCGImagePropertyPixelHeight] as? Int,
              sides.contains(width), sides.contains(height), width * height <= mostPixels, endsWhole(data) else { return nil }
        // Opened once at a small size: a file that only begins like a JPEG fails here.
        let options: [CFString: Any] = [kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceCreateThumbnailWithTransform: true,
                                        kCGImageSourceShouldCacheImmediately: true]
        func opened(_ side: Int) -> CGImage? {
            CGImageSourceCreateThumbnailAtIndex(source, 0, options.merging([kCGImageSourceThumbnailMaxPixelSize: side]) { $1 } as CFDictionary)
        }
        guard opened(64) != nil else { return nil }
        // Lying on its side: turned upright, which means drawing it anew.
        if let turn = properties[kCGImagePropertyOrientation] as? Int, turn != 1 { return opened(max(width, height)) }
        // As it is: the PDF then holds the phone's own JPEG and not a second, worse copy.
        return CGDataProvider(data: data as CFData).flatMap { CGImage(jpegDataProviderSource: $0, decode: nil, shouldInterpolate: true, intent: .defaultIntent) }
    }

    /// A JPEG that was cut off has no end mark. A few zeros after it are common.
    private static func endsWhole(_ data: Data) -> Bool {
        let end = data.suffix(64).reversed().drop { $0 == 0 }
        return end.starts(with: [0xD9, 0xFF])
    }
}
