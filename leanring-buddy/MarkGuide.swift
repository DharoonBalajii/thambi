//
//  MarkGuide.swift
//  leanring-buddy
//
//  Where the buddy goes when he draws a mark, and where the small "Clear" chip stands: he flies to
//  where the line begins, follows it with the tip of his head, and steps aside to a calm spot that
//  covers nothing of the mark. The chip goes close to the newest mark, and never onto one.
//
//  Pure, so it is tested on its own. Places are the screen's points, from its top left.
//

import CoreGraphics
import Foundation

nonisolated enum MarkGuide {
    /// The buddy's head on the overlay. Its sharp corner, at the top left, is the tip of his pen.
    static let buddySize = 22.0
    /// Air between a mark and the buddy resting beside it, or the chip.
    static let air = 10.0
    /// Nothing is placed nearer to the edge of the screen than this.
    static let screenEdge = 8.0

    /// He is quick on his way to a mark: the voice is already talking about it.
    static func flightDuration(distance: Double) -> Double { min(max(distance / 1600, 0.15), 0.55) }

    /// Where the middle of his head is while its tip is on the pen.
    static func holdingPen(at tip: CGPoint) -> CGPoint { CGPoint(x: tip.x + buddySize / 2, y: tip.y + buddySize / 2) }

    /// Where he waits after drawing: close to the end of the line, off everything in `taken`, where
    /// the page is calmest. When there is no such place he goes to the freest corner of the screen.
    static func restingSpot(after end: CGPoint, beside mark: CGRect, taken: [CGRect], on screen: CGSize, layoutMap: ScreenBusynessMap? = nil) -> CGPoint {
        let size = CGSize(width: buddySize, height: buddySize)
        let spots = places(for: size, around: mark, on: screen)
        let free = spots.filter { spot in !taken.contains { $0.insetBy(dx: -air / 2, dy: -air / 2).intersects(spot) } }
        func cost(_ spot: CGRect) -> Double {
            let far = hypot(spot.midX - end.x, spot.midY - end.y)
            return Double(layoutMap?.meanBusyness(in: spot.insetBy(dx: -4, dy: -4)) ?? 0) * 4 + far / 400
        }
        let best = free.min { cost($0) < cost($1) } ?? freestCorner(for: size, taken: taken, on: screen)
        return CGPoint(x: best.midX, y: best.midY)
    }

    /// Where the chip goes: under the newest mark by preference, off every mark in `taken` when that
    /// can be done, and never on the newest one unless that fills the screen.
    static func chipRect(size: CGSize, beside newest: CGRect, taken: [CGRect], on screen: CGSize) -> CGRect {
        let around = places(for: size, around: newest, on: screen).filter { !$0.intersects(newest) }
        return around.first { place in !taken.contains { $0.intersects(place) } }
            ?? around.first
            ?? freestCorner(for: size, taken: taken, on: screen)
    }

    /// Places just outside a region, whole on the screen: below, above, right and left of it, first
    /// at its near end, then its middle, then its far end.
    private static func places(for size: CGSize, around region: CGRect, on screen: CGSize) -> [CGRect] {
        let columns = [region.minX, region.midX - size.width / 2, region.maxX - size.width]
        let rows = [region.minY, region.midY - size.height / 2, region.maxY - size.height]
        var result: [CGRect] = []
        for y in [region.maxY + air, region.minY - air - size.height] { result += columns.map { CGRect(origin: CGPoint(x: $0, y: y), size: size) } }
        for x in [region.maxX + air, region.minX - air - size.width] { result += rows.map { CGRect(origin: CGPoint(x: x, y: $0), size: size) } }
        let inside = CGRect(origin: .zero, size: screen).insetBy(dx: screenEdge, dy: screenEdge)
        // A place that only sticks out along the region is moved along it: a mark at the edge.
        return result.compactMap { place in
            var place = place
            place.origin.x = min(max(place.minX, inside.minX), inside.maxX - size.width)
            place.origin.y = min(max(place.minY, inside.minY), inside.maxY - size.height)
            return place.intersects(region.insetBy(dx: -air / 2, dy: -air / 2)) || !inside.contains(place) ? nil : place
        }
    }

    /// The corner of the screen that covers the least of what is taken, the lower right one first.
    private static func freestCorner(for size: CGSize, taken: [CGRect], on screen: CGSize) -> CGRect {
        let right = screen.width - screenEdge - size.width, bottom = screen.height - screenEdge - size.height
        let corners = [(right, bottom), (screenEdge, bottom), (right, screenEdge), (screenEdge, screenEdge)].map { CGRect(origin: CGPoint(x: $0.0, y: $0.1), size: size) }
        func covered(_ corner: CGRect) -> Double {
            taken.reduce(0) { sum, region in
                let shared = region.intersection(corner)
                return shared.isNull ? sum : sum + shared.width * shared.height
            }
        }
        return corners.min { covered($0) < covered($1) } ?? CGRect(origin: .zero, size: size)
    }
}
