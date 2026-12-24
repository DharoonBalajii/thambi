//
//  ScreenBrightness.swift
//  leanring-buddy
//
//  How light each part of the screen is: the average grey of small cells of the screenshot that
//  was already taken for the question. `ScreenBusynessMap` makes it from the same picture, so
//  nothing is decoded twice. Marks use it to pick a deeper or a brighter colour, and to notice
//  later that the page under them is another one.
//
//  Core/Pointing/ScreenBrightness.cs is the same file for Windows.
//

import CoreGraphics
import Foundation

nonisolated struct ScreenBrightness: Sendable {
    let screenSize: CGSize
    let columns: Int
    let rows: Int
    /// For every corner of the grid, the sum of all cells above and to the left of it.
    private let sums: [Int]

    /// The size of a fingerprint, in cells.
    static let fingerprintColumns = 16
    static let fingerprintRows = 8

    /// `cells` are average greys from 0 (black) to 255 (white), row by row from the top left.
    init?(cells: [UInt8], columns: Int, rows: Int, screenSize: CGSize) {
        guard columns > 0, rows > 0, cells.count == columns * rows, screenSize.width > 0, screenSize.height > 0 else { return nil }
        self.screenSize = screenSize
        self.columns = columns
        self.rows = rows
        var table = [Int](repeating: 0, count: (columns + 1) * (rows + 1))
        for row in 0..<rows {
            var rowSum = 0
            for column in 0..<columns {
                rowSum += Int(cells[row * columns + column])
                table[(row + 1) * (columns + 1) + column + 1] = table[row * (columns + 1) + column + 1] + rowSum
            }
        }
        sums = table
    }

    /// From an 8-bit grey picture, in cells of `cellSize` pixels. Pixels left over at the right and
    /// bottom are not counted.
    init?(grayscalePixels: [UInt8], width: Int, height: Int, cellSize: Int = 4, screenSize: CGSize) {
        guard width > 0, height > 0, cellSize > 0, grayscalePixels.count >= width * height else { return nil }
        let columns = max(1, width / cellSize), rows = max(1, height / cellSize)
        var cells = [UInt8](repeating: 0, count: columns * rows)
        for row in 0..<rows {
            for column in 0..<columns {
                var sum = 0, count = 0
                for y in (row * cellSize)..<min(height, (row + 1) * cellSize) {
                    for x in (column * cellSize)..<min(width, (column + 1) * cellSize) {
                        sum += Int(grayscalePixels[y * width + x])
                        count += 1
                    }
                }
                cells[row * columns + column] = UInt8((sum + count / 2) / max(1, count))
            }
        }
        self.init(cells: cells, columns: columns, rows: rows, screenSize: screenSize)
    }

    /// The average brightness of an area of the screen, 0 (black) to 1 (white), or nil when the
    /// area is not on the screen. Points, top-left origin.
    func mean(in area: CGRect) -> Double? {
        let left = max(0, area.minX), right = min(screenSize.width, area.maxX)
        let top = max(0, area.minY), bottom = min(screenSize.height, area.maxY)
        guard left <= right, top <= bottom else { return nil }
        let first = (column: cell(left, of: columns, across: screenSize.width), row: cell(top, of: rows, across: screenSize.height))
        let last = (column: max(first.column, cell(right - 0.001, of: columns, across: screenSize.width)),
                    row: max(first.row, cell(bottom - 0.001, of: rows, across: screenSize.height)))
        let stride = columns + 1
        let sum = sums[(last.row + 1) * stride + last.column + 1] - sums[first.row * stride + last.column + 1]
            - sums[(last.row + 1) * stride + first.column] + sums[first.row * stride + first.column]
        return Double(sum) / Double((last.column - first.column + 1) * (last.row - first.row + 1)) / 255
    }

    /// The average brightness under and just around some lines: a small square is looked at every
    /// few points along them. Nil when none of it is on the screen.
    func mean(along lines: [[CGPoint]], reach: Double = 8) -> Double? {
        var total = 0.0, count = 0.0
        func look(at point: CGPoint) {
            guard let here = mean(in: CGRect(x: point.x - reach, y: point.y - reach, width: reach * 2, height: reach * 2)) else { return }
            total += here
            count += 1
        }
        for line in lines {
            guard let start = line.first else { continue }
            look(at: start)
            for (from, to) in zip(line, line.dropFirst()) {
                let steps = max(1, Int((hypot(to.x - from.x, to.y - from.y) / (reach * 2)).rounded(.up)))
                for step in 1...steps {
                    let part = Double(step) / Double(steps)
                    look(at: CGPoint(x: from.x + (to.x - from.x) * part, y: from.y + (to.y - from.y) * part))
                }
            }
        }
        return count > 0 ? total / count : nil
    }

    /// A small grey fingerprint of an area, to compare with the same area later. Empty when the
    /// area is not on the screen. It is far too coarse to read anything from.
    func fingerprint(of area: CGRect) -> [UInt8] {
        let shown = area.intersection(CGRect(origin: .zero, size: screenSize))
        guard !shown.isNull, shown.width > 0, shown.height > 0 else { return [] }
        let width = shown.width / Double(Self.fingerprintColumns), height = shown.height / Double(Self.fingerprintRows)
        return (0..<Self.fingerprintRows * Self.fingerprintColumns).map { index in
            let column = Double(index % Self.fingerprintColumns), row = Double(index / Self.fingerprintColumns)
            let part = CGRect(x: shown.minX + width * column, y: shown.minY + height * row, width: width, height: height)
            return UInt8(((mean(in: part) ?? 0) * 255).rounded())
        }
    }

    private func cell(_ place: Double, of count: Int, across length: Double) -> Int {
        min(count - 1, max(0, Int(place / (length / Double(count)))))
    }
}
