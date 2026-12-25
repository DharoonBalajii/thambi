//  Draws the twelve pictures the fifty questions are about (Tests/fixtures/answers): slides, code
//  editors, a form, graphs, tables, a page of notes and a circuit, as a screenshot of a student's
//  screen shows them, 1152 pixels wide. The script knows where it put everything, so places.json has
//  the exact rectangle of each thing Thambi may be asked to point at: x, y, width, height from the
//  top left. All text is made up here.
//
//  Only needed again when a picture changes:
//      swift scripts/answer-quality/draw-pictures.swift Tests/fixtures/answers
//  The letters can come out a little differently on another version of macOS. The pictures and
//  places.json are always written together, so they still agree.

import AppKit

let folder = CommandLine.arguments.count > 1 ? CommandLine.arguments[1] : "Tests/fixtures/answers"

func grey(_ white: CGFloat) -> NSColor { NSColor(white: white, alpha: 1) }
func rgb(_ hex: Int) -> NSColor { NSColor(srgbRed: CGFloat(hex >> 16 & 255) / 255, green: CGFloat(hex >> 8 & 255) / 255, blue: CGFloat(hex & 255) / 255, alpha: 1) }
let ink = grey(0.1), quiet = grey(0.42), blue = rgb(0x1F5FBF), red = rgb(0xC0392B), green = rgb(0x2E7D32)

final class Picture {
    static var all: [String: [String: [Int]]] = [:]
    let name: String, width = 1152, height = 720
    private let bitmap: NSBitmapImageRep
    private var places: [String: [Int]] = [:]

    init(_ name: String, background: NSColor = .white, _ draw: (Picture) -> Void) {
        self.name = name
        bitmap = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: width, pixelsHigh: height, bitsPerSample: 8, samplesPerPixel: 4,
                                  hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
        let context = NSGraphicsContext(bitmapImageRep: bitmap)!
        // Everything below counts from the top left, as Thambi does.
        context.cgContext.translateBy(x: 0, y: CGFloat(height))
        context.cgContext.scaleBy(x: 1, y: -1)
        NSGraphicsContext.current = NSGraphicsContext(cgContext: context.cgContext, flipped: true)
        fill(0, 0, 1152, 720, background)
        draw(self)
        NSGraphicsContext.current?.flushGraphics()
        try! bitmap.representation(using: .jpeg, properties: [.compressionFactor: 0.8])!.write(to: URL(fileURLWithPath: "\(folder)/\(name).jpg"))
        Picture.all[name] = places
    }

    func place(_ name: String, _ rect: CGRect) {
        precondition(places[name] == nil && rect.minX >= 0 && rect.minY >= 0 && rect.maxX <= 1152 && rect.maxY <= 720, "\(self.name): \(name)")
        places[name] = [Int(rect.minX.rounded(.down)), Int(rect.minY.rounded(.down)), Int(rect.width.rounded(.up)), Int(rect.height.rounded(.up))]
    }

    func fill(_ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat, _ color: NSColor, radius: CGFloat = 0) {
        color.setFill()
        NSBezierPath(roundedRect: CGRect(x: x, y: y, width: w, height: h), xRadius: radius, yRadius: radius).fill()
    }

    @discardableResult
    func box(_ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat, _ color: NSColor = grey(0.6), fill: NSColor? = nil, radius: CGFloat = 6, line: CGFloat = 1.5, place: String? = nil) -> CGRect {
        let rect = CGRect(x: x, y: y, width: w, height: h)
        if let fill { self.fill(x, y, w, h, fill, radius: radius) }
        color.setStroke()
        let path = NSBezierPath(roundedRect: rect, xRadius: radius, yRadius: radius)
        path.lineWidth = line
        path.stroke()
        if let place { self.place(place, rect) }
        return rect
    }

    func line(_ points: [(CGFloat, CGFloat)], _ color: NSColor = ink, width: CGFloat = 2, dashed: Bool = false) {
        let path = NSBezierPath()
        path.move(to: CGPoint(x: points[0].0, y: points[0].1))
        for point in points.dropFirst() { path.line(to: CGPoint(x: point.0, y: point.1)) }
        path.lineWidth = width
        path.lineJoinStyle = .round
        if dashed { path.setLineDash([6, 5], count: 2, phase: 0) }
        color.setStroke()
        path.stroke()
    }

    func arrow(_ from: (CGFloat, CGFloat), _ to: (CGFloat, CGFloat), _ color: NSColor = ink, width: CGFloat = 2.5) {
        line([from, to], color, width: width)
        let angle = atan2(to.1 - from.1, to.0 - from.0)
        for turn in [CGFloat.pi * 0.85, -CGFloat.pi * 0.85] {
            line([to, (to.0 + 14 * cos(angle + turn), to.1 + 14 * sin(angle + turn))], color, width: width)
        }
    }

    enum Align { case left, centre, right }

    /// `x` is the left edge, the middle or the right edge. Returns where the letters are.
    @discardableResult
    func text(_ words: String, _ x: CGFloat, _ y: CGFloat, _ size: CGFloat = 20, _ color: NSColor = ink, bold: Bool = false, mono: Bool = false,
              font: String? = nil, align: Align = .left, place: String? = nil) -> CGRect {
        let face = font.flatMap { NSFont(name: $0, size: size) }
            ?? (mono ? .monospacedSystemFont(ofSize: size, weight: bold ? .semibold : .regular) : .systemFont(ofSize: size, weight: bold ? .semibold : .regular))
        let string = NSAttributedString(string: words, attributes: [.font: face, .foregroundColor: color])
        let measured = string.size()
        let left = align == .left ? x : align == .centre ? x - measured.width / 2 : x - measured.width
        let rect = CGRect(x: left, y: y, width: measured.width, height: measured.height)
        string.draw(at: rect.origin)
        precondition(rect.maxX <= 1152 && rect.maxY <= 720, "\(name): \"\(words)\" does not fit")
        if let place { self.place(place, rect) }
        return rect
    }

    /// A Mac window around the whole picture, with its title.
    func window(_ title: String, dark: Bool = false) {
        fill(0, 0, 1152, 34, dark ? grey(0.2) : grey(0.93))
        for (index, color) in [0xFF5F57, 0xFEBC2E, 0x28C840].enumerated() {
            rgb(color).setFill()
            NSBezierPath(ovalIn: CGRect(x: 14 + CGFloat(index) * 20, y: 11, width: 12, height: 12)).fill()
        }
        text(title, 576, 8, 14, dark ? grey(0.8) : quiet, align: .centre)
    }

    /// Rows of a table with ruled lines. Returns the rectangle of each cell.
    @discardableResult
    func table(_ x: CGFloat, _ y: CGFloat, columns: [CGFloat], row height: CGFloat, size: CGFloat, _ rows: [[String]]) -> [[CGRect]] {
        let total = columns.reduce(0, +)
        fill(x, y, total, height, rgb(0xE8EEF8))
        var cells: [[CGRect]] = []
        for (r, row) in rows.enumerated() {
            let top = y + CGFloat(r) * height
            var left = x
            cells.append(row.enumerated().map { c, words in
                let cell = CGRect(x: left, y: top, width: columns[c], height: height)
                text(words, left + 12, top + (height - size * 1.2) / 2, size, bold: r == 0)
                left += columns[c]
                return cell
            })
            line([(x, top), (x + total, top)], grey(0.7), width: 1)
        }
        let bottom = y + CGFloat(rows.count) * height
        line([(x, bottom), (x + total, bottom)], grey(0.7), width: 1)
        var edge = x
        for width in [0] + columns {
            edge += width
            line([(edge, y), (edge, bottom)], grey(0.7), width: 1)
        }
        return cells
    }
}

// 1. A slide: the three-way handshake.
_ = Picture("slide-handshake") { p in
    p.fill(0, 0, 1152, 96, rgb(0x16325C))
    p.text("How TCP opens a connection", 48, 26, 36, .white, bold: true, place: "title")
    p.box(110, 140, 190, 60, blue, fill: rgb(0xEAF1FC), place: "client")
    p.text("Client", 205, 156, 24, bold: true, align: .centre)
    p.box(850, 140, 190, 60, blue, fill: rgb(0xEAF1FC), place: "server")
    p.text("Server", 945, 156, 24, bold: true, align: .centre)
    p.line([(205, 200), (205, 560)], grey(0.55), dashed: true)
    p.line([(945, 200), (945, 560)], grey(0.55), dashed: true)
    p.arrow((210, 250), (938, 300), blue)
    p.text("1.  SYN, seq = 100", 575, 226, 24, bold: true, align: .centre, place: "syn")
    p.arrow((940, 350), (212, 400), green)
    p.text("2.  SYN-ACK, seq = 300, ack = 101", 575, 326, 24, bold: true, align: .centre, place: "syn-ack")
    p.arrow((210, 450), (938, 500), red)
    p.text("3.  ACK, ack = 301", 575, 426, 24, bold: true, align: .centre, place: "ack")
    p.fill(48, 590, 1056, 74, rgb(0xFFF6DC), radius: 6)
    p.text("Both sides now know each other's first sequence number. Data can flow.", 72, 612, 24, place: "note")
    p.text("Unit 4, slide 12", 1104, 684, 15, quiet, align: .right)
}

// 2. A slide: the layers of the OSI model.
_ = Picture("slide-layers") { p in
    p.text("The seven layers of the OSI model", 48, 30, 36, rgb(0x16325C), bold: true, place: "title")
    let layers = [("7", "Application", "HTTP, SMTP, DNS", "data"), ("6", "Presentation", "encoding, encryption", "data"), ("5", "Session", "opens and closes dialogues", "data"),
                  ("4", "Transport", "TCP, UDP: ports", "segment"), ("3", "Network", "IP, routers", "packet"), ("2", "Data link", "Ethernet, switches: MAC address", "frame"),
                  ("1", "Physical", "cables, radio, voltages", "bits")]
    for (text, x) in [("Layer", 120.0), ("What works here", 420.0), ("Unit of data", 900.0)] { p.text(text, x, 98, 18, quiet, bold: true) }
    for (index, layer) in layers.enumerated() {
        let y = 130 + CGFloat(index) * 76
        p.box(48, y, 1056, 66, rgb(0x9DB4D6), fill: index == 3 ? rgb(0xFFE9B8) : rgb(0xEFF4FB), place: "layer-\(layer.0)")
        p.text(layer.0, 76, y + 17, 26, blue, bold: true)
        p.text(layer.1, 120, y + 17, 26, bold: true)
        p.text(layer.2, 420, y + 20, 22)
        p.text(layer.3, 900, y + 20, 22, quiet)
    }
    p.text("The coloured layer comes in the exam every year.", 48, 678, 18, quiet)
}

/// A dark code editor with files on the left. Returns the y of each line of code.
func editor(_ p: Picture, title: String, files: [String], open: String, code: [String], first: Int = 1) {
    p.window(title, dark: true)
    p.fill(0, 34, 210, 686, grey(0.16))
    p.text("Files", 18, 48, 14, grey(0.6), bold: true)
    for (index, file) in files.enumerated() {
        let y = 76 + CGFloat(index) * 30
        if file == open { p.fill(8, y - 4, 194, 28, grey(0.28), radius: 4) }
        p.text(file, 20, y, 15, grey(0.88), place: "file-\(file)")
    }
    p.fill(210, 34, 942, 40, grey(0.13))
    p.text(open, 232, 44, 15, .white)
    p.box(1040, 40, 92, 28, green, fill: green, radius: 5, place: "run")
    p.text("Run", 1086, 45, 15, .white, bold: true, align: .centre)
    for (index, words) in code.enumerated() {
        let y = 92 + CGFloat(index) * 30
        p.text("\(index + first)", 246, y, 18, grey(0.45), mono: true, align: .right)
        let rect = p.text(words, 270, y, 18, words.trimmingCharacters(in: .whitespaces).hasPrefix("#") || words.contains("//") ? rgb(0x7FB37F) : grey(0.92), mono: true)
        guard !words.isEmpty else { continue }
        let indent = CGFloat(words.prefix { $0 == " " }.count) * rect.width / CGFloat(words.count)
        p.place("line-\(index + first)", CGRect(x: rect.minX + indent, y: rect.minY, width: rect.width - indent, height: rect.height))
    }
}

// 3. A code editor: a loop that goes one step too far.
_ = Picture("code-average", background: grey(0.1)) { p in
    editor(p, title: "marks", files: ["average.py", "marks.csv", "report.py"], open: "average.py", code: [
        "# Average of the marks in a list", "def average(marks):", "    total = 0", "    for i in range(len(marks) + 1):", "        total += marks[i]",
        "    return total / len(marks)", "", "marks = [72, 58, 41, 85]", "print(average(marks))",
    ])
    p.fill(210, 470, 942, 250, grey(0.06))
    p.text("Output", 232, 482, 15, grey(0.6), bold: true)
    p.text("Traceback (most recent call last):", 232, 514, 17, grey(0.8), mono: true)
    p.text("  File \"average.py\", line 9, in <module>", 232, 542, 17, grey(0.8), mono: true)
    p.text("  File \"average.py\", line 5, in average", 232, 570, 17, grey(0.8), mono: true)
    p.text("IndexError: list index out of range", 232, 602, 17, rgb(0xFF7B72), bold: true, mono: true, place: "error")
}

// 4. A code editor: a recursive function that never ends.
_ = Picture("code-factorial", background: grey(0.1)) { p in
    editor(p, title: "recursion", files: ["factorial.c", "Makefile", "notes.txt"], open: "factorial.c", code: [
        "#include <stdio.h>", "", "long factorial(int n) {", "    return n * factorial(n - 1);", "}", "", "int main(void) {", "    printf(\"%ld\\n\", factorial(5));",
        "    return 0;", "}",
    ])
    p.fill(210, 500, 942, 220, grey(0.06))
    p.text("Output", 232, 512, 15, grey(0.6), bold: true)
    p.text("$ make && ./factorial", 232, 544, 17, grey(0.8), mono: true)
    p.text("Segmentation fault: 11", 232, 576, 17, rgb(0xFF7B72), bold: true, mono: true, place: "error")
}

// 5. A form with one field filled in wrongly.
_ = Picture("form-exam", background: grey(0.97)) { p in
    p.window("Examination registration")
    p.text("Semester examination registration", 80, 62, 30, bold: true, place: "title")
    p.text("Last date: 14 January. Fee: 850 rupees. A late fee of 200 rupees is added after that.", 80, 106, 18, quiet, place: "dates")
    func field(_ label: String, _ value: String, _ y: CGFloat, _ name: String, color: NSColor = grey(0.65)) {
        p.text(label, 80, y + 9, 18)
        p.box(320, y, 480, 42, color, fill: .white, place: name)
        p.text(value, 336, y + 10, 18)
    }
    field("Name", "Meena R", 154, "name")
    field("Register number", "73291", 214, "register-number", color: red)
    p.text("Enter all 12 digits of your register number.", 320, 262, 16, red, place: "problem")
    field("Department", "Electronics and Communication", 300, "department")
    p.text("▾", 772, 306, 20, quiet)
    field("Semester", "5", 360, "semester")
    p.text("Photo", 80, 429, 18)
    p.box(320, 420, 170, 42, blue, fill: .white, place: "choose-photo")
    p.text("Choose a file", 405, 430, 18, blue, align: .centre)
    p.text("JPEG, at most 200 KB", 508, 430, 17, quiet, place: "photo-limit")
    p.box(320, 486, 24, 24, grey(0.5), fill: .white, radius: 4, place: "tick-box")
    p.text("I have checked that my details are right", 356, 487, 18)
    p.box(320, 550, 200, 48, grey(0.8), fill: grey(0.86), place: "submit")
    p.text("Register", 420, 562, 20, grey(0.55), bold: true, align: .centre)
    p.box(540, 550, 140, 48, grey(0.65), fill: .white, place: "cancel")
    p.text("Cancel", 610, 562, 20, align: .centre)
    p.text("Register can be pressed once every field is right.", 320, 612, 16, quiet)
}

/// The two axes of a graph with marks, and what turns values into places.
func axes(_ p: Picture, x: CGFloat, y: CGFloat, w: CGFloat, h: CGFloat, xMax: CGFloat, yMax: CGFloat, xStep: CGFloat, yStep: CGFloat) -> (CGFloat, CGFloat) -> (CGFloat, CGFloat) {
    let at: (CGFloat, CGFloat) -> (CGFloat, CGFloat) = { (x + $0 / xMax * w, y + h - $1 / yMax * h) }
    for value in stride(from: 0, through: xMax, by: xStep) where xStep < xMax {
        p.line([at(value, 0), at(value, yMax)], grey(0.88), width: 1)
        p.text("\(Int(value))", at(value, 0).0, y + h + 8, 17, align: .centre)
    }
    for value in stride(from: 0, through: yMax, by: yStep) {
        p.line([at(0, value), at(xMax, value)], grey(0.88), width: 1)
        p.text("\(Int(value))", x - 12, at(0, value).1 - 11, 17, align: .right)
    }
    p.line([(x, y), (x, y + h), (x + w, y + h)], ink, width: 2)
    return at
}

// 6. A graph: velocity against time.
_ = Picture("graph-velocity") { p in
    p.text("Velocity of a bus between two stops", 90, 24, 30, bold: true, place: "title")
    let at = axes(p, x: 110, y: 100, w: 940, h: 520, xMax: 16, yMax: 25, xStep: 2, yStep: 5)
    let points = [at(0, 0), at(4, 20), at(10, 20), at(14, 0)]
    p.line(points, blue, width: 4)
    for (name, a, b) in [("speeding-up", 0, 1), ("steady", 1, 2), ("braking", 2, 3)] {
        let (from, to) = (points[a], points[b])
        p.place(name, CGRect(x: min(from.0, to.0), y: min(from.1, to.1) - 14, width: abs(to.0 - from.0), height: abs(to.1 - from.1) + 28))
    }
    for (label, point, dx, dy) in [("A", points[1], -26.0, -32.0), ("B", points[2], 10.0, -32.0), ("C", points[3], 8.0, -32.0)] { p.text(label, point.0 + dx, point.1 + dy, 22, blue, bold: true) }
    p.text("time in seconds", 580, 662, 20, align: .centre, place: "x-axis")
    p.text("velocity in m/s", 110, 68, 20, place: "y-axis")
}

// 7. A bar chart of marks.
_ = Picture("graph-marks") { p in
    p.text("Class average in each unit test (out of 100)", 90, 24, 30, bold: true, place: "title")
    let at = axes(p, x: 110, y: 90, w: 940, h: 530, xMax: 1, yMax: 100, xStep: 2, yStep: 20)
    for (index, mark) in [72, 58, 41, 85, 66].enumerated() {
        let left = 140 + CGFloat(index) * 164, top = at(0, CGFloat(mark)).1
        p.fill(left, top, 112, 620 - top, rgb(0x5B8DD6))
        p.place("unit-\(index + 1)", CGRect(x: left, y: top, width: 112, height: 620 - top))
        p.text("\(mark)", left + 56, top - 30, 22, bold: true, align: .centre)
        p.text("Unit \(index + 1)", left + 56, 632, 20, align: .centre)
    }
    p.line([at(0, 50), at(1, 50)], red, width: 2, dashed: true)
    p.text("pass mark 50", 1046, at(0, 50).1 - 28, 17, red, align: .right, place: "pass-line")
}

// 8. A database table that is not yet in second normal form.
_ = Picture("table-enrolment") { p in
    p.window("college.db")
    p.text("Table: enrolment", 60, 58, 28, bold: true, place: "title")
    p.text("Primary key: student_id and course_id together", 60, 98, 19, quiet, place: "key")
    let cells = p.table(60, 140, columns: [160, 160, 230, 270, 160], row: 50, size: 19, [
        ["student_id", "course_id", "student_name", "course_title", "grade"], ["101", "CS3", "Arun", "Operating Systems", "A"], ["101", "CS5", "Arun", "Computer Networks", "B"],
        ["102", "CS3", "Divya", "Operating Systems", "S"], ["103", "CS5", "Farhan", "Computer Networks", "A"], ["103", "CS7", "Farhan", "Compiler Design", "NULL"],
    ])
    p.place("student-name-column", cells[0][2].union(cells[5][2]))
    p.place("course-title-column", cells[0][3].union(cells[5][3]))
    p.place("grade-column", cells[0][4].union(cells[5][4]))
    p.place("null", cells[5][4])
    p.place("divya", cells[3][0].union(cells[3][4]))
    p.box(60, 490, 980, 130, grey(0.7), fill: grey(0.96), place: "query")
    p.text("SELECT course_title, COUNT(*)", 80, 506, 19, mono: true)
    p.text("FROM enrolment", 80, 536, 19, mono: true)
    p.text("GROUP BY course_title;", 80, 566, 19, mono: true)
    p.text("Not run yet", 60, 636, 17, quiet)
}

// 9. An examination timetable.
_ = Picture("table-timetable") { p in
    p.text("Examination timetable, semester 5", 60, 30, 32, bold: true, place: "title")
    let cells = p.table(60, 100, columns: [170, 380, 260, 200], row: 62, size: 21, [
        ["Date", "Subject", "Time", "Hall"], ["6 April", "Computer Networks", "10:00 to 13:00", "B 204"], ["8 April", "Database Systems", "14:00 to 17:00", "A 101"],
        ["11 April", "Theory of Computation", "10:00 to 13:00", "B 204"], ["15 April", "Microprocessors", "10:00 to 13:00", "C 310"], ["17 April", "Professional Ethics", "14:00 to 15:30", "A 101"],
    ])
    for (row, name) in [(1, "networks"), (2, "databases"), (3, "computation"), (4, "microprocessors"), (5, "ethics")] {
        p.place(name, cells[row][0].union(cells[row][3]))
    }
    p.text("Bring your hall ticket and college ID. No one is let in 30 minutes after the start.", 60, 506, 21, place: "rule")
    p.text("Calculators are allowed only in Microprocessors.", 60, 546, 21, place: "calculators")
}

// 10. A page of notes, with one formula wrong.
_ = Picture("notes-ohm", background: rgb(0xFFFDF4)) { p in
    for index in 0..<15 { p.line([(0, 94 + CGFloat(index) * 42), (1152, 94 + CGFloat(index) * 42)], rgb(0xC9D9EE), width: 1) }
    p.line([(110, 0), (110, 720)], rgb(0xE9A3A3), width: 1.5)
    func note(_ words: String, _ row: Int, _ size: CGFloat = 26, _ color: NSColor = rgb(0x1B2A63), _ place: String? = nil) {
        p.text(words, 136, 58 + CGFloat(row) * 42, size, color, font: "Noteworthy-Light", place: place)
    }
    note("Ohm's law and power", 0, 30, rgb(0x1B2A63), "title")
    note("Current is proportional to voltage while the temperature is constant.", 1, 26, rgb(0x1B2A63), "statement")
    note("V = I R", 2, 28, red, "ohms-law")
    note("Unit of resistance: ohm", 3)
    note("Power   P = V / I", 5, 28, red, "power")
    note("Unit of power: watt", 6)
    note("Example: a 12 V battery and a 4 ohm resistor", 8, 26, rgb(0x1B2A63), "example")
    note("I = 12 / 4 = 3 A", 9, 26, rgb(0x1B2A63), "example-current")
    note("Not ohmic: diode, filament lamp", 11, 26, rgb(0x1B2A63), "not-ohmic")
    note("Ask sir: why does a lamp's resistance change?", 13, 26, rgb(0x7A4B00), "question")
}

// 11. A circuit: two resistors side by side.
_ = Picture("diagram-circuit") { p in
    p.text("Find the total resistance and the current from the battery", 60, 30, 28, bold: true, place: "title")
    p.line([(240, 330), (240, 160), (880, 160), (880, 260)], width: 3)
    p.line([(240, 390), (240, 580), (880, 580), (880, 440)], width: 3)
    p.line([(560, 160), (560, 260)], width: 3)
    p.line([(560, 440), (560, 580)], width: 3)
    p.line([(190, 340), (290, 340)], width: 4)
    p.line([(214, 378), (266, 378)], width: 8)
    p.text("+", 170, 300, 28, bold: true)
    p.text("9 V", 120, 342, 28, bold: true)
    p.place("battery", CGRect(x: 118, y: 300, width: 176, height: 90))
    for (x, name, value, place) in [(560.0, "R1", "3 ohm", "r1"), (880.0, "R2", "6 ohm", "r2")] {
        let body = p.box(x - 26, 260, 52, 180, ink, fill: .white, radius: 2, line: 3)
        let words = p.text(name, x + 42, 310, 28, bold: true).union(p.text(value, x + 42, 350, 26))
        p.place(place, body.union(words))
    }
    p.arrow((380, 160), (440, 160), red, width: 4)
    p.text("I", 402, 116, 28, red, bold: true, place: "current")
    p.text("Problem 7. Draw the circuit again before you start.", 60, 650, 19, quiet)
}

// 12. A settings window with switches.
_ = Picture("window-settings", background: grey(0.98)) { p in
    p.window("Settings")
    p.fill(0, 34, 250, 686, grey(0.92))
    for (index, name) in ["Wi-Fi", "Bluetooth", "Sound", "Display", "Battery", "Privacy"].enumerated() {
        let y = 60 + CGFloat(index) * 50
        if index == 0 { p.fill(12, y, 226, 42, rgb(0x2F6FDE), radius: 7) }
        p.text(name, 36, y + 9, 19, index == 0 ? .white : ink)
        p.place(name.lowercased(), CGRect(x: 12, y: y, width: 226, height: 42))
    }
    func toggle(_ x: CGFloat, _ y: CGFloat, on: Bool, _ name: String) {
        p.fill(x, y, 60, 32, on ? rgb(0x34A853) : grey(0.78), radius: 16)
        NSColor.white.setFill()
        NSBezierPath(ovalIn: CGRect(x: on ? x + 30 : x + 2, y: y + 2, width: 28, height: 28)).fill()
        p.place(name, CGRect(x: x, y: y, width: 60, height: 32))
    }
    p.text("Wi-Fi", 300, 64, 28, bold: true)
    toggle(1030, 66, on: true, "wifi-switch")
    p.text("Connected to Hostel-2F. The signal is weak.", 300, 106, 18, quiet, place: "status")
    p.text("Networks", 300, 160, 19, quiet, bold: true)
    for (index, network) in [("Hostel-2F", "weak"), ("Library", "strong"), ("Lab-3", "strong, needs a password"), ("Canteen", "medium")].enumerated() {
        let y = 194 + CGFloat(index) * 60
        p.box(300, y, 790, 52, grey(0.8), fill: .white, place: "network-\(network.0.lowercased())")
        p.text(network.0, 324, y + 14, 20)
        p.text(network.1, 1066, y + 15, 18, quiet, align: .right)
    }
    p.text("Ask before joining a network", 300, 470, 20)
    toggle(1030, 466, on: false, "ask-switch")
    p.text("Use less data", 300, 530, 20)
    p.text("Stops updates and large downloads while you are on this network.", 300, 558, 16, quiet)
    toggle(1030, 530, on: false, "less-data-switch")
    p.box(300, 620, 210, 44, grey(0.7), fill: .white, place: "forget")
    p.text("Forget this network", 405, 631, 18, align: .centre)
}

let json = try! JSONSerialization.data(withJSONObject: Picture.all, options: [.sortedKeys, .withoutEscapingSlashes])
// One rectangle a line: a moved one shows as one line in a change.
let readable = String(decoding: json, as: UTF8.self)
    .replacingOccurrences(of: "],\"", with: "],\n    \"").replacingOccurrences(of: "},\"", with: "},\n  \"").replacingOccurrences(of: ":{", with: ": {\n    ")
    .replacingOccurrences(of: "{\"", with: "{\n  \"").replacingOccurrences(of: "}}", with: "}\n}\n")
try! Data(readable.utf8).write(to: URL(fileURLWithPath: "\(folder)/places.json"))
print("\(Picture.all.count) pictures, \(Picture.all.values.map(\.count).reduce(0, +)) places in \(folder)")
