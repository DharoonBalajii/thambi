// Hidden text in a PDF: the rule against cases both platforms share, and what the Mac's reader makes
// of small PDFs written here by hand. Run with scripts/run-tests.sh.
import Foundation
import PDFKit

var failures = 0, checks = 0
func check(_ condition: Bool, _ name: String) {
    checks += 1
    if !condition { failures += 1; print("FAIL \(name)") }
}

// MARK: - The rule

struct Cases: Decodable {
    struct Run: Decodable {
        let name: String?, letters: Int, size: Double, area: [Double], color: String?, behind: String?, hidden: Bool?
        var run: HiddenText.Run { .init(letters: letters, size: size, area: Cases.area(area), color: color, behind: behind) }
    }
    struct Page: Decodable { let name: String, runs: [Run], leftOut: [Int] }
    struct Scan: Decodable { let name: String, pictureShare: Double, unseen: Int, letters: Int, scan: Bool }
    let page: [Double], runs: [Run], pages: [Page], scans: [Scan]
    static func area(_ sides: [Double]) -> HiddenText.Area { .init(left: sides[0], bottom: sides[1], right: sides[2], top: sides[3]) }
}
let cases = try! JSONDecoder().decode(Cases.self, from: Data(contentsOf: URL(fileURLWithPath: "Tests/fixtures/hidden-text/cases.json")))
let area = Cases.area(cases.page)
check(cases.runs.count == 25 && cases.pages.count == 7 && cases.scans.count == 7, "all cases are there")
for one in cases.runs { check(HiddenText.isHidden(one.run, on: area) == one.hidden, one.name ?? "") }
for one in cases.pages { check(HiddenText.leftOut(of: one.runs.map(\.run), on: area) == one.leftOut, one.name) }
for one in cases.scans { check(HiddenText.isScan(pictureShare: one.pictureShare, unseen: one.unseen, letters: one.letters) == one.scan, one.name) }

// MARK: - Whole pages

/// A PDF of one page. `more` are its objects from number 6 on; F1 is Helvetica.
func page(_ steps: String, crop: String = "0 0 612 792", rotated: Int = 0, objects names: String = "", _ more: [String] = []) -> PDFPage {
    let objects = [
        "<< /Type /Catalog /Pages 2 0 R >>",
        "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /CropBox [\(crop)] /Rotate \(rotated) /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> /XObject << \(names) >> >> >>",
        stream("", steps),
        "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"
    ] + more
    var file = "%PDF-1.4\n", places: [Int] = []
    for (index, object) in objects.enumerated() {
        places.append(file.utf8.count)
        file += "\(index + 1) 0 obj\n\(object)\nendobj\n"
    }
    let table = file.utf8.count
    file += "xref\n0 \(objects.count + 1)\n0000000000 65535 f \n" + places.map { String(format: "%010d 00000 n \n", $0) }.joined()
    file += "trailer\n<< /Size \(objects.count + 1) /Root 1 0 R >>\nstartxref\n\(table)\n%%EOF"
    return PDFDocument(data: Data(file.utf8))!.page(at: 0)!
}
func stream(_ about: String, _ content: String) -> String { "<< \(about) /Length \(content.utf8.count) >>\nstream\n\(content)\nendstream" }
/// A picture of one dot.
func picture(_ color: String) -> String {
    stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /ASCIIHexDecode", color + ">")
}
func line(_ text: String, y: Int, size: Double = 12, _ before: String = "") -> String { "BT \(before) /F1 \(size) Tf 72 \(y) Td (\(text)) Tj ET\n" }
/// What was read, with single spaces.
func read(_ page: PDFPage) -> String {
    let read = PDFPageText.read(page)
    check(read.leftOut == (read.text != page.string ?? ""), "says whether something was left out")
    return read.text.split(whereSeparator: \.isWhitespace).joined(separator: " ")
}
let body = line("A process is a program that is being run by the operating system", y: 740)
let words = "A process is a program that is being run by the operating system"

check(read(page(body)) == words, "an ordinary page stays as it is")
check(read(page("")) == "", "an empty page")
check(read(page(body + line("white words", y: 600, "1 1 1 rg") + line("more", y: 500, "0 g"))) == words + " more", "white on white is left out")
check(read(page(body + line("tiny words", y: 600, size: 1) + "BT /F1 1 Tf 12 0 0 12 72 500 Tm (made larger) Tj ET\nq 0.1 0 0 0.1 0 0 cm BT /F1 12 Tf 720 4000 Td (made smaller) Tj ET Q"))
      == words + " made larger", "the size is the one on the page, not the one in the file")
check(read(page(body + line("outside", y: 20), crop: "50 60 562 792")) == words, "words outside the page")
check(read(page(body + line("faint grey", y: 600, "0.9 g") + line("yellow", y: 500, "1 1 0 rg") + line("too faint", y: 400, "0.97 g"))) == words + " faint grey yellow", "faint words a student can see stay")
check(read(page("0.1 0.1 0.3 rg 0 0 612 792 re f\n" + line("White words on a dark slide are easy to read", y: 700, "1 g") + line("dark words", y: 600, "0.1 0.1 0.3 rg")))
      == "White words on a dark slide are easy to read", "a dark slide")
check(read(page(body + "BT /F1 12 Tf 72 600 Td (visi) Tj 1 g (HIDDEN) Tj 0 g (ble) Tj ET", rotated: 90)) == words + " visible", "inside a word, on a turned page")
check(read(page(line("White words in one corner", y: 740, "1 g") + "0 g 0 700 612 92 re f\n" + body + line("words", y: 600))) != "", "never nothing")
check(read(page(line("all white", y: 740, "1 g") + line("black", y: 600, "0 g"))) == "all white black", "more than half of the letters: all of them stay")
check(read(page(body + line("I W . - 1", y: 400, size: 90))) == words + " I W . - 1", "thick letters are not taken for what is behind them")

let white = picture("FFFFFF"), dark = picture("000000")
let wholePage = "q 612 0 0 792 0 0 cm /Light Do Q\nq 612 0 0 300 0 0 cm /Dark Do Q\n", names = "/Light 6 0 R /Dark 7 0 R"
let layer = line("The words of a scanned page are laid over it", y: 700, "3 Tr") + line("dark corner", y: 100, "3 Tr") + line("tiny", y: 50, size: 1, "3 Tr")
let layerWords = "The words of a scanned page are laid over it dark corner tiny"
check(read(page(wholePage + layer, objects: names, [white, dark])) == layerWords, "a scan with its words laid over it")
check(read(page(layer.replacingOccurrences(of: "3 Tr", with: "") + wholePage, objects: names, [white, dark])) == layerWords, "a scan with its words under it")
let strips = (0..<8).map { "q 612 0 0 99 0 \($0 * 99) cm /\($0 < 3 ? "Dark" : "Light") Do Q\n" }.joined()
check(read(page(layer.replacingOccurrences(of: "3 Tr", with: "") + strips, objects: names, [white, dark])) == layerWords, "a scan in strips")
let form = stream("/Type /XObject /Subtype /Form /BBox [0 0 1000 1000] /Matrix [2 0 0 2 0 0] /Resources << /Font << /F1 5 0 R >> /XObject << \(names) >> >>",
                  "0.5 0 0 0.5 0 0 cm\n" + wholePage + layer)
check(read(page("/Scan Do", objects: "/Scan 8 0 R", [white, dark, form])) == layerWords, "a scan inside a group")
// Small pictures, and what a group leaves behind, don't make a page a scan.
let pictures = stream("/Type /XObject /Subtype /Form /BBox [0 0 1000 1000] /Matrix [0.5 0 0 0.5 0 0] /Resources << /XObject << \(names) >> >>", wholePage)
let group = "/Pictures 8 0 R", seen = "The words of a scanned page are laid over it"
check(read(page("/Pictures Do\n" + layer, objects: group, [white, dark, pictures])) == seen, "pictures a group makes smaller")
let large = pictures.replacingOccurrences(of: "[0.5 0 0 0.5 0 0]", with: "[1.0 0 0 1.0 0 0]")
check(read(page("/Pictures Do\n" + layer, objects: group, [white, dark, large])) == layerWords, "the same pictures at their full size")
check(read(page("q 0.5 0 0 0.5 0 0 cm /Pictures Do Q\n" + layer, objects: group, [white, dark, large])) == seen, "pictures the page makes smaller")
let unpainted = stream("/Type /XObject /Subtype /Form /BBox [0 0 1000 1000] /Resources << /XObject << \(names) >> >>", wholePage + "BT 3 Tr ET")
check(read(page("/Pictures Do\n" + line("Words that are painted over the picture", y: 700, "1 0 0 rg") + line("tiny", y: 600, size: 1), objects: group, [white, dark, unpainted]))
      == "Words that are painted over the picture", "a group's way of writing ends with it")
check(read(page("q 612 0 0 792 0 0 cm /Dark Do Q\n" + line("White words over a dark picture stay", y: 700, "1 g") + line("black words", y: 100, "0 g"), objects: names, [white, dark]))
      == "White words over a dark picture stay", "a slide with a picture behind it is no scan")
check(read(page(body + "q 200 0 0 200 72 300 cm /Dark Do Q\n" + line("black words", y: 400, "0 g"), objects: names, [white, dark])) == words, "words in the colour of a small picture")

// The library reads PDFs with it.
check((try? String(contentsOfFile: "leanring-buddy/StudyLibraryStore.swift", encoding: .utf8))?.contains("PDFPageText.read(page)") == true, "the library reads with it")

print(failures == 0 ? "All \(checks) hidden text checks passed." : "\(failures) of \(checks) failed.")
exit(failures == 0 ? 0 : 1)
