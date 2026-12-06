//
//  ThambiModelsMore.swift
//  leanring-buddy
//
//  More ready-made 3D models, built the same way as those in ThambiModels.swift: in code, from
//  spheres, tubes and boxes, so nothing is borrowed or downloaded. A simple pendulum, a
//  transverse wave, a pair of gears, a bar magnet and its field, the parts of a flower, and the
//  lungs. Teaching schematics, simplified on purpose.
//

import AppKit
import SceneKit
import SwiftUI

extension ThambiModels {

    static func moreModel(_ id: String, isMoving: Bool) -> Built? {
        switch id {
        case "pendulum": return pendulum(isMoving: isMoving)
        case "transverse-wave": return transverseWave(isMoving: isMoving)
        case "gears": return gears(isMoving: isMoving)
        case "bar-magnet": return barMagnet()
        case "flower": return flower()
        case "lungs": return lungs(isMoving: isMoving)
        default: return nil
        }
    }

    private static func arrowHead(at position: SCNVector3, pointing angles: SCNVector3, color: NSColor, size: Double = 0.06) -> SCNNode {
        let head = SCNCone(topRadius: 0, bottomRadius: CGFloat(size), height: CGFloat(size * 2.4))
        head.materials = [DrawingSceneBuilder.material(color)]
        let node = SCNNode(geometry: head)
        node.position = position
        node.eulerAngles = angles
        return node
    }

    // MARK: - Pendulum

    /// A bob on a string from a stand. Moving, it swings; the faint lines mark how far it goes.
    private static func pendulum(isMoving: Bool) -> Built {
        let root = SCNNode()
        var built = Built(root: root, isAnimated: isMoving)
        func anchor(_ name: String, _ x: Double, _ y: Double, _ z: Double) {
            built.anchors[name] = PartAnchor(node: root, offset: point(x, y, z))
        }
        let pivotY = 1.5, length = 2.2, swing = 0.42

        root.addChildNode(roundedBox(at: point(-1.3, -1.25, 0), size: point(1.3, 0.12, 0.9), chamfer: 0.03, color: grey))
        root.addChildNode(DrawingSceneBuilder.stick(from: point(-1.3, -1.2, 0), to: point(-1.3, pivotY + 0.1, 0), radius: 0.045, color: grey))
        root.addChildNode(DrawingSceneBuilder.stick(from: point(-1.3, pivotY + 0.1, 0), to: point(0.15, pivotY + 0.1, 0), radius: 0.04, color: grey))
        anchor("support stand", -1.75, 0.2, 0)
        root.addChildNode(ball(at: point(0, pivotY, 0), radius: 0.07, color: white))
        anchor("pivot", 0.0, pivotY + 0.32, 0)

        // The straight-down line it swings about, and the two furthest points.
        let rest = DrawingSceneBuilder.stick(from: point(0, pivotY, 0), to: point(0, pivotY - length - 0.3, 0), radius: 0.008, color: NSColor(DS.Colors.borderStrong))
        root.addChildNode(rest)
        anchor("equilibrium position", -0.05, pivotY - length - 0.5, 0)
        var arc: [SCNVector3] = []
        for step in 0...16 {
            let angle = -swing + Double(step) / 16 * swing * 2
            arc.append(point(sin(angle) * (length + 0.32), pivotY - cos(angle) * (length + 0.32), 0))
        }
        root.addChildNode(tube(through: arc, radius: 0.01, color: teal))
        for side in [-1.0, 1.0] {
            root.addChildNode(DrawingSceneBuilder.stick(from: point(0, pivotY, 0), to: point(sin(swing * side) * length, pivotY - cos(swing * side) * length, 0), radius: 0.006, color: NSColor(DS.Colors.borderStrong)))
        }
        anchor("amplitude", sin(swing) * (length + 0.32) + 0.55, pivotY - cos(swing) * (length + 0.32) + 0.05, 0)

        // The string and bob hang from the pivot and swing about it.
        let arm = SCNNode()
        arm.position = point(0, pivotY, 0)
        arm.addChildNode(DrawingSceneBuilder.stick(from: point(0, 0, 0), to: point(0, -length, 0), radius: 0.012, color: white))
        let bob = ball(at: point(0, -length, 0), radius: 0.22, color: amber)
        arm.addChildNode(bob)
        root.addChildNode(arm)
        built.anchors["string"] = PartAnchor(node: arm, offset: point(0.16, -length * 0.45, 0))
        built.anchors["bob"] = PartAnchor(node: bob, offset: point(0.34, 0, 0))

        guard isMoving else {
            arm.eulerAngles = point(0, 0, swing * 0.7)
            return built
        }
        // About 3 seconds for one full swing: T = 2π√(L/g) for a 2.2 m string.
        let out = SCNAction.rotateTo(x: 0, y: 0, z: CGFloat(swing), duration: 1.5, usesShortestUnitArc: false)
        out.timingMode = .easeInEaseOut
        let back = SCNAction.rotateTo(x: 0, y: 0, z: CGFloat(-swing), duration: 1.5, usesShortestUnitArc: false)
        back.timingMode = .easeInEaseOut
        arm.eulerAngles = point(0, 0, -swing)
        arm.runAction(.repeatForever(.sequence([out, back])))
        return built
    }

    // MARK: - Transverse wave

    private static let waveLength = 2.4
    private static let waveAmplitude = 0.5
    private static let wavePeriod = 2.4

    /// Height of the wave at `x` after `time` seconds; it travels to the right.
    nonisolated static func waveHeight(x: Double, time: Double) -> Double {
        waveAmplitude * sin(2 * Double.pi * (x / waveLength - time / wavePeriod))
    }

    /// Moves a bead up and down only, in step with the wave. Built outside the main actor
    /// because SceneKit runs it on its own render thread.
    nonisolated private static func bobbing(x: Double) -> SCNAction {
        .repeatForever(.customAction(duration: wavePeriod) { node, elapsed in
            node.position.y = CGFloat(waveHeight(x: x, time: Double(elapsed)))
        })
    }

    /// Slides a marker one wavelength to the right per period, then back: the shape repeats, so
    /// the jump cannot be seen. Labels on it stay on the same crest or trough.
    nonisolated private static func riding(from x: Double) -> SCNAction {
        .repeatForever(.customAction(duration: wavePeriod) { node, elapsed in
            node.position.x = CGFloat(x + waveLength * Double(elapsed) / wavePeriod)
        })
    }

    /// A row of beads on a string. Moving, the wave runs to the right while each bead only goes
    /// up and down, which is what makes it transverse.
    private static func transverseWave(isMoving: Bool) -> Built {
        let root = SCNNode()
        var built = Built(root: root, isAnimated: isMoving)
        func anchor(_ name: String, _ x: Double, _ y: Double, _ z: Double) {
            built.anchors[name] = PartAnchor(node: root, offset: point(x, y, z))
        }

        root.addChildNode(DrawingSceneBuilder.stick(from: point(-3.1, 0, 0), to: point(3.1, 0, 0), radius: 0.008, color: NSColor(DS.Colors.borderStrong)))
        anchor("rest position", -3.0, -0.28, 0)

        let count = 41
        for index in 0..<count {
            let x = -3.0 + 6.0 * Double(index) / Double(count - 1)
            // One bead in amber, to follow with the eye.
            let isMarked = index == 34
            let bead = ball(at: point(x, waveHeight(x: x, time: 0), 0), radius: isMarked ? 0.1 : 0.065, color: isMarked ? amber : blue)
            root.addChildNode(bead)
            if isMarked { built.anchors["particle"] = PartAnchor(node: bead, offset: point(0.15, 0.32, 0.1)) }
            if isMoving { bead.runAction(bobbing(x: x)) }
        }

        // Crest at x = λ/4 - λ and trough at 3λ/4 - λ, both carried along with the wave.
        let crestX = waveLength / 4 - waveLength, troughX = waveLength * 3 / 4 - waveLength
        let crest = SCNNode()
        crest.position = point(crestX, 0, 0)
        crest.addChildNode(DrawingSceneBuilder.stick(from: point(0, waveAmplitude + 0.28, 0), to: point(waveLength, waveAmplitude + 0.28, 0), radius: 0.01, color: teal))
        for end in [0.0, waveLength] {
            crest.addChildNode(DrawingSceneBuilder.stick(from: point(end, waveAmplitude + 0.18, 0), to: point(end, waveAmplitude + 0.38, 0), radius: 0.01, color: teal))
        }
        root.addChildNode(crest)
        built.anchors["crest"] = PartAnchor(node: crest, offset: point(0, waveAmplitude + 0.15, 0.1))
        built.anchors["wavelength"] = PartAnchor(node: crest, offset: point(waveLength / 2, waveAmplitude + 0.48, 0))

        let trough = SCNNode()
        trough.position = point(troughX, 0, 0)
        trough.addChildNode(DrawingSceneBuilder.stick(from: point(0.22, 0, 0), to: point(0.22, -waveAmplitude, 0), radius: 0.01, color: teal))
        root.addChildNode(trough)
        built.anchors["trough"] = PartAnchor(node: trough, offset: point(0, -waveAmplitude - 0.2, 0.1))
        built.anchors["amplitude"] = PartAnchor(node: crest, offset: point(0.62, waveAmplitude / 2, 0))

        root.addChildNode(DrawingSceneBuilder.stick(from: point(-1.0, -1.15, 0), to: point(0.9, -1.15, 0), radius: 0.015, color: white))
        root.addChildNode(arrowHead(at: point(0.98, -1.15, 0), pointing: point(0, 0, -Double.pi / 2), color: white))
        anchor("direction of travel", -0.05, -1.4, 0)

        if isMoving {
            crest.runAction(riding(from: crestX))
            trough.runAction(riding(from: troughX))
        }
        return built
    }

    // MARK: - Gears

    private static func gear(radius: Double, teeth: Int, color: NSColor, phase: Double) -> SCNNode {
        let node = SCNNode()
        let disc = SCNCylinder(radius: CGFloat(radius), height: 0.2)
        disc.radialSegmentCount = 48
        disc.materials = [DrawingSceneBuilder.material(color)]
        let discNode = SCNNode(geometry: disc)
        discNode.eulerAngles = point(Double.pi / 2, 0, 0)
        node.addChildNode(discNode)
        for index in 0..<teeth {
            let angle = phase + Double(index) / Double(teeth) * 2 * Double.pi
            let tooth = roundedBox(at: point(cos(angle) * (radius + 0.08), sin(angle) * (radius + 0.08), 0), size: point(0.2, 0.15, 0.2), chamfer: 0.02, color: color)
            tooth.eulerAngles = point(0, 0, angle)
            node.addChildNode(tooth)
        }
        // A spoke, so the turning can be seen.
        node.addChildNode(roundedBox(at: point(radius * 0.45, 0, 0.11), size: point(radius * 0.8, 0.08, 0.03), chamfer: 0.01, color: white))
        return node
    }

    /// A big driver gear turning a small one. The small one has half the teeth, so it turns twice
    /// as fast and the other way.
    private static func gears(isMoving: Bool) -> Built {
        let root = SCNNode()
        var built = Built(root: root, isAnimated: isMoving)
        func anchor(_ name: String, _ x: Double, _ y: Double, _ z: Double) {
            built.anchors[name] = PartAnchor(node: root, offset: point(x, y, z))
        }
        let bigRadius = 1.0, smallRadius = 0.5, bigTeeth = 16, smallTeeth = 8
        let bigCenter = point(-0.75, 0, 0)
        let smallCenter = point(-0.75 + bigRadius + smallRadius + 0.16, 0, 0)

        let driver = gear(radius: bigRadius, teeth: bigTeeth, color: amber, phase: 0)
        driver.position = bigCenter
        // The small gear's gap faces the big gear's tooth where they meet.
        let driven = gear(radius: smallRadius, teeth: smallTeeth, color: blue, phase: Double.pi + Double.pi / Double(smallTeeth))
        driven.position = smallCenter
        root.addChildNode(driver)
        root.addChildNode(driven)
        built.anchors["driver gear"] = PartAnchor(node: root, offset: point(-0.75, -bigRadius - 0.35, 0.1))
        built.anchors["driven gear"] = PartAnchor(node: root, offset: point(Double(smallCenter.x), -smallRadius - 0.35, 0.1))
        anchor("teeth", -0.75 + cos(0.9) * (bigRadius + 0.2), sin(0.9) * (bigRadius + 0.2) + 0.1, 0.1)

        for center in [bigCenter, smallCenter] {
            root.addChildNode(DrawingSceneBuilder.stick(from: point(Double(center.x), 0, -0.5), to: point(Double(center.x), 0, 0.35), radius: 0.07, color: grey))
        }
        anchor("axles", Double(smallCenter.x) + 0.15, 0.12, 0.45)

        guard isMoving else {
            return built
        }
        let turn = 6.0
        driver.runAction(.repeatForever(.rotateBy(x: 0, y: 0, z: CGFloat.pi * 2, duration: turn)))
        driven.runAction(.repeatForever(.rotateBy(x: 0, y: 0, z: -CGFloat.pi * 2 * CGFloat(bigTeeth) / CGFloat(smallTeeth), duration: turn)))
        return built
    }

    // MARK: - Bar magnet

    /// A bar magnet with its field lines in two planes. The lines leave the north pole and curve
    /// round to the south pole; arrows show which way.
    private static func barMagnet() -> Built {
        let root = SCNNode()
        var built = Built(root: root)
        func anchor(_ name: String, _ x: Double, _ y: Double, _ z: Double) {
            built.anchors[name] = PartAnchor(node: root, offset: point(x, y, z))
        }
        let halfLength = 0.9
        root.addChildNode(roundedBox(at: point(halfLength / 2, 0, 0), size: point(halfLength, 0.4, 0.4), chamfer: 0.03, color: red))
        root.addChildNode(roundedBox(at: point(-halfLength / 2, 0, 0), size: point(halfLength, 0.4, 0.4), chamfer: 0.03, color: blue))
        anchor("north pole", halfLength + 0.35, -0.38, 0.3)
        anchor("south pole", -halfLength - 0.35, -0.38, 0.3)

        // Field lines of a dipole: r = C sin²θ, θ measured from the magnet's length.
        let lines = SCNNode()
        for size in [1.5, 2.3, 3.3] {
            let startAngle = asin(min(1, sqrt(halfLength / size)))
            for side in [1.0, -1.0] {
                var points: [SCNVector3] = [point(halfLength, 0.08 * side, 0)]
                for step in 0...28 {
                    let theta = startAngle + Double(step) / 28 * (Double.pi - 2 * startAngle)
                    let r = size * sin(theta) * sin(theta)
                    points.append(point(r * cos(theta), side * r * sin(theta), 0))
                }
                points.append(point(-halfLength, 0.08 * side, 0))
                lines.addChildNode(tube(through: points, radius: 0.012, color: teal))
                // At the top of each loop the field runs from north to south, that is to the left.
                lines.addChildNode(arrowHead(at: point(0, side * size, 0), pointing: point(0, 0, Double.pi / 2), color: teal))
            }
        }
        // The same lines turned a quarter round the magnet, so the field reads as 3D.
        let turned = lines.clone()
        turned.eulerAngles = point(Double.pi / 2, 0, 0)
        root.addChildNode(lines)
        root.addChildNode(turned)
        anchor("magnetic field lines", 0.0, 2.3 + 0.25, 0)

        // Straight out of the north end and straight into the south end.
        root.addChildNode(DrawingSceneBuilder.stick(from: point(halfLength, 0, 0), to: point(2.3, 0, 0), radius: 0.012, color: teal))
        root.addChildNode(arrowHead(at: point(2.38, 0, 0), pointing: point(0, 0, -Double.pi / 2), color: teal))
        root.addChildNode(DrawingSceneBuilder.stick(from: point(-2.4, 0, 0), to: point(-halfLength, 0, 0), radius: 0.012, color: teal))
        root.addChildNode(arrowHead(at: point(-halfLength - 0.12, 0, 0), pointing: point(0, 0, -Double.pi / 2), color: teal))
        anchor("field direction", 1.9, 0.22, 0)

        // A compass above the magnet points along the field, its north end to the left.
        let compass = SCNNode()
        compass.position = point(0, 1.0, 0.6)
        let dial = SCNCylinder(radius: 0.2, height: 0.04)
        dial.materials = [DrawingSceneBuilder.material(white)]
        let dialNode = SCNNode(geometry: dial)
        dialNode.eulerAngles = point(Double.pi / 2, 0, 0)
        compass.addChildNode(dialNode)
        compass.addChildNode(capsule(at: point(-0.08, 0, 0.04), radius: 0.025, length: 0.18, angles: point(0, 0, Double.pi / 2), color: red))
        compass.addChildNode(capsule(at: point(0.08, 0, 0.04), radius: 0.025, length: 0.18, angles: point(0, 0, Double.pi / 2), color: blue))
        root.addChildNode(compass)
        anchor("compass", 0.0, 1.32, 0.6)
        return built
    }

    // MARK: - Flower

    /// A flower with the near petals see-through, so the stamens and pistil inside can be named.
    private static func flower() -> Built {
        let root = SCNNode()
        var built = Built(root: root)
        func anchor(_ name: String, _ x: Double, _ y: Double, _ z: Double) {
            built.anchors[name] = PartAnchor(node: root, offset: point(x, y, z))
        }
        let pink = NSColor(red: 0.93, green: 0.45, blue: 0.62, alpha: 1)

        root.addChildNode(tube(through: [point(0, -2.2, 0), point(0.05, -1.4, 0), point(0, -0.55, 0)], radius: 0.07, color: green))
        root.addChildNode(ellipsoid(at: point(0.45, -1.45, 0), radii: point(0.42, 0.08, 0.17), color: green))
        anchor("stem", 0.18, -1.9, 0)
        root.addChildNode(ellipsoid(at: point(0, -0.5, 0), radii: point(0.26, 0.14, 0.26), color: green))
        anchor("receptacle", -0.7, -0.68, 0)

        for index in 0..<5 {
            let angle = Double(index) / 5 * 2 * Double.pi + 0.3
            let sepal = ellipsoid(at: point(cos(angle) * 0.38, -0.5, sin(angle) * 0.38), radii: point(0.3, 0.05, 0.12), color: green)
            sepal.eulerAngles = point(0, -angle, -0.35)
            root.addChildNode(sepal)
        }
        anchor("sepals", 0.85, -0.62, 0)

        for index in 0..<6 {
            let angle = Double(index) / 6 * 2 * Double.pi
            let petal = ellipsoid(at: point(cos(angle) * 0.72, 0.0, sin(angle) * 0.72), radii: point(0.62, 0.06, 0.3), color: pink, opacity: 0.45)
            petal.eulerAngles = point(0, -angle, 0.55)
            root.addChildNode(petal)
        }
        anchor("petals", -1.45, 0.45, 0)

        // The pistil: ovary with ovules, style, stigma.
        root.addChildNode(ellipsoid(at: point(0, -0.18, 0), radii: point(0.2, 0.26, 0.2), color: green, opacity: 0.5))
        for (x, y) in [(-0.07, -0.25), (0.07, -0.22), (0, -0.1), (-0.05, -0.05)] {
            root.addChildNode(ball(at: point(x, y, 0), radius: 0.045, color: white))
        }
        anchor("ovary", 0.62, -0.3, 0.25)
        anchor("ovules", -0.62, -0.1, 0.3)
        root.addChildNode(DrawingSceneBuilder.stick(from: point(0, 0.06, 0), to: point(0, 0.85, 0), radius: 0.035, color: green))
        anchor("style", -0.42, 0.5, 0.15)
        root.addChildNode(ellipsoid(at: point(0, 0.9, 0), radii: point(0.11, 0.06, 0.11), color: amber))
        anchor("stigma", 0.0, 1.1, 0)
        anchor("pistil", -0.55, 1.05, 0)

        // Stamens: a filament with an anther on top, in a ring round the pistil.
        for index in 0..<6 {
            let angle = Double(index) / 6 * 2 * Double.pi + 0.5
            let top = point(cos(angle) * 0.42, 0.62, sin(angle) * 0.42)
            root.addChildNode(DrawingSceneBuilder.stick(from: point(cos(angle) * 0.18, -0.25, sin(angle) * 0.18), to: top, radius: 0.015, color: white))
            root.addChildNode(ellipsoid(at: top, radii: point(0.06, 0.1, 0.06), color: amber))
        }
        anchor("stamen", 0.95, 0.62, 0.2)
        anchor("anther", 0.6, 1.0, -0.3)
        anchor("filament", 0.85, 0.22, 0.4)
        return built
    }

    // MARK: - Lungs

    /// The airways and lungs from the front, as if facing the person: their right lung is on the
    /// left of the picture. Moving, they breathe: the diaphragm drops and the lungs fill.
    private static func lungs(isMoving: Bool) -> Built {
        let root = SCNNode()
        var built = Built(root: root, isAnimated: isMoving)
        func anchor(_ name: String, _ x: Double, _ y: Double, _ z: Double) {
            built.anchors[name] = PartAnchor(node: root, offset: point(x, y, z))
        }
        let pink = NSColor(red: 0.9, green: 0.5, blue: 0.55, alpha: 1)

        let rightLung = ellipsoid(at: point(-0.85, -0.2, 0), radii: point(0.7, 1.25, 0.55), color: pink, opacity: 0.35)
        let leftLung = ellipsoid(at: point(0.85, -0.25, 0), radii: point(0.62, 1.18, 0.55), color: pink, opacity: 0.35)
        root.addChildNode(rightLung)
        root.addChildNode(leftLung)
        built.anchors["right lung"] = PartAnchor(node: rightLung, offset: point(-0.3, 1.0, 0))
        built.anchors["left lung"] = PartAnchor(node: leftLung, offset: point(0.3, 0.95, 0))

        // Trachea with its rings, splitting into the two bronchi.
        root.addChildNode(DrawingSceneBuilder.stick(from: point(0, 2.0, 0), to: point(0, 0.75, 0), radius: 0.11, color: white))
        for step in 0..<6 {
            let ringNode = ring(radius: 0.12, thickness: 0.018, color: grey)
            ringNode.position = point(0, 1.85 - Double(step) * 0.2, 0)
            root.addChildNode(ringNode)
        }
        anchor("trachea", 0.32, 1.65, 0)
        for side in [-1.0, 1.0] {
            root.addChildNode(tube(through: [point(0, 0.75, 0), point(side * 0.35, 0.5, 0), point(side * 0.7, 0.2, 0)], radius: 0.075, color: white))
            // Bronchioles: two more branchings in each lung.
            for (dx, dy) in [(0.25, 0.25), (0.3, -0.35), (-0.05, -0.55)] {
                let mid = point(side * (0.7 + dx * 0.6), 0.2 + dy * 0.8, 0)
                root.addChildNode(tube(through: [point(side * 0.7, 0.2, 0), mid], radius: 0.035, color: white))
                for fork in [-0.18, 0.18] {
                    let end = point(Double(mid.x) + side * 0.22 + fork * 0.5, Double(mid.y) - 0.25 + fork, 0)
                    root.addChildNode(DrawingSceneBuilder.stick(from: mid, to: end, radius: 0.018, color: white))
                }
            }
        }
        anchor("bronchi", 0.5, 0.68, 0.2)
        anchor("bronchioles", 1.3, -0.45, 0.25)

        // A bunch of air sacs at the end of one bronchiole, drawn large.
        let sacs = SCNNode()
        for (x, y, z) in [(0.0, 0.0, 0.0), (0.12, 0.05, 0.05), (-0.1, 0.08, -0.04), (0.04, -0.1, 0.06), (-0.06, -0.08, 0.08), (0.1, -0.06, -0.08)] {
            sacs.addChildNode(ball(at: point(x, y, z), radius: 0.075, color: red))
        }
        sacs.position = point(-1.22, -0.56, 0.08)
        root.addChildNode(sacs)
        anchor("alveoli", -1.3, -0.85, 0.2)

        // The diaphragm: a shallow dome under both lungs.
        let diaphragm = SCNNode()
        let sheet = ellipsoid(at: point(0, -1.6, 0), radii: point(1.7, 0.2, 0.6), color: amber, opacity: 0.7)
        diaphragm.addChildNode(sheet)
        root.addChildNode(diaphragm)
        built.anchors["diaphragm"] = PartAnchor(node: diaphragm, offset: point(0, -2.05, 0.3))

        guard isMoving else { return built }
        // Breathing in for 2 seconds, out for 2: the diaphragm flattens down and the lungs grow.
        for lungNode in [rightLung, leftLung] {
            let base = lungNode.scale
            let bigger = SCNVector3(base.x * 1.08, base.y * 1.1, base.z * 1.08)
            let sink = SCNAction.move(by: SCNVector3(0, -0.06, 0), duration: 2)
            sink.timingMode = .easeInEaseOut
            let inhale = SCNAction.group([sink, scaleAction(from: base, to: bigger, duration: 2)])
            let exhale = SCNAction.group([sink.reversed(), scaleAction(from: bigger, to: base, duration: 2)])
            lungNode.runAction(.repeatForever(.sequence([inhale, exhale])))
        }
        let down = SCNAction.move(by: SCNVector3(0, -0.18, 0), duration: 2)
        down.timingMode = .easeInEaseOut
        diaphragm.runAction(.repeatForever(.sequence([down, down.reversed()])))
        return built
    }

    /// Scales a node between uneven sizes on each axis (SCNAction.scale only does all three at once).
    nonisolated private static func scaleAction(from: SCNVector3, to target: SCNVector3, duration: Double) -> SCNAction {
        SCNAction.customAction(duration: duration) { node, elapsed in
            let t = min(1, CGFloat(elapsed) / CGFloat(duration))
            let eased = t * t * (3 - 2 * t)
            node.scale = SCNVector3(from.x + (target.x - from.x) * eased, from.y + (target.y - from.y) * eased, from.z + (target.z - from.z) * eased)
        }
    }
}
