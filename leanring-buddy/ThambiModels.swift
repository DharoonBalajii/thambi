//
//  ThambiModels.swift
//  leanring-buddy
//
//  The ready-made 3D models: heart, animal and plant cells, engine cylinder, DNA, atom, solar
//  system, neuron, the Earth's layers, an electric motor, the Earth and Moon, the eye, a
//  transformer and a volcano. More are in ThambiModelsMore.swift.
//
//  Every one is built here, in code, from spheres, tubes and rings. There are no model files in
//  the app, so nothing is borrowed, nothing needs a licence, and nothing is downloaded. They are
//  teaching schematics, simplified on purpose; the heart and the solar system say so in their titles.
//
//  Each model names its parts and where a label for each belongs. The catalogue of names the AI
//  may use lives in ThambiDrawing.modelCatalogue; a test checks the two lists agree.
//

import AppKit
import ModelIO
import SceneKit
import SceneKit.ModelIO
import SwiftUI

@MainActor
enum ThambiModels {

    /// Where a part's label goes: a point in the space of `node` (labels on a moving part follow it).
    struct PartAnchor {
        let node: SCNNode
        let offset: SCNVector3
    }

    struct Built {
        let root: SCNNode
        var anchors: [String: PartAnchor] = [:]
        /// True when the model moves by itself (engine, atom, planets).
        var isAnimated = false
    }

    /// The kinds of 3D file that can be opened. Not .scn: those can carry more than a shape.
    static let fileExtensions = ["usdz", "obj", "stl", "ply"]
    static let maximumFileBytes = 80_000_000

    /// A model from a file, at the size of the ready-made ones. Read on this Mac; nothing is sent.
    static func load(_ url: URL) -> SCNNode? {
        guard fileExtensions.contains(url.pathExtension.lowercased()),
              let size = try? url.resourceValues(forKeys: [.fileSizeKey]).fileSize, size <= maximumFileBytes else { return nil }
        let asset = MDLAsset(url: url)
        asset.loadTextures()
        guard asset.count > 0 else { return nil }
        let content = SCNNode()
        for child in SCNScene(mdlAsset: asset).rootNode.childNodes { content.addChildNode(child) }
        // Lights and cameras in the file would fight with the panel's own.
        content.enumerateHierarchy { node, _ in node.light = nil; node.camera = nil }
        let sphere = content.boundingSphere
        guard sphere.radius > 0, sphere.radius.isFinite else { return nil }
        let scale = 2.2 / CGFloat(sphere.radius)
        content.scale = SCNVector3(scale, scale, scale)
        content.position = SCNVector3(-sphere.center.x * scale, -sphere.center.y * scale, -sphere.center.z * scale)
        // A shape file without colours would be drawn in plain white.
        let plain = DrawingSceneBuilder.material(teal)
        if ["stl", "ply"].contains(url.pathExtension.lowercased()) { content.enumerateHierarchy { node, _ in if node.geometry != nil { node.geometry?.materials = [plain] } } }
        let holder = SCNNode()
        holder.addChildNode(content)
        return holder
    }

    static func build(_ id: String, isMoving: Bool) -> Built? {
        switch id {
        case "heart": return heart()
        case "cell": return cell()
        case "engine": return engine(isMoving: isMoving)
        case "dna": return dna()
        case "atom": return atom(isMoving: isMoving)
        case "solar-system": return solarSystem(isMoving: isMoving)
        case "plant-cell": return plantCell()
        case "neuron": return neuron(isMoving: isMoving)
        case "earth-layers": return earthLayers()
        case "dc-motor": return motor(isMoving: isMoving)
        case "eye": return eye()
        case "transformer": return transformer(isMoving: isMoving)
        case "volcano": return volcano(isMoving: isMoving)
        case "earth-moon": return earthAndMoon(isMoving: isMoving)
        case "pendulum", "transverse-wave", "gears", "bar-magnet", "flower", "lungs": return moreModel(id, isMoving: isMoving)
        default: return nil
        }
    }

    // MARK: - Building blocks

    static let red = DrawingSceneBuilder.color(.red)
    static let blue = DrawingSceneBuilder.color(.blue)
    static let deepBlue = NSColor(DS.Colors.coolDeep)
    static let amber = DrawingSceneBuilder.color(.amber)
    static let green = DrawingSceneBuilder.color(.green)
    static let grey = DrawingSceneBuilder.color(.grey)
    static let white = DrawingSceneBuilder.color(.white)
    static let teal = DrawingSceneBuilder.color(.teal)

    static func point(_ x: Double, _ y: Double, _ z: Double) -> SCNVector3 {
        SCNVector3(CGFloat(x), CGFloat(y), CGFloat(z))
    }

    /// A ball stretched to the given half-sizes.
    static func ellipsoid(at center: SCNVector3, radii: SCNVector3, color: NSColor, opacity: CGFloat = 1) -> SCNNode {
        let sphere = SCNSphere(radius: 1)
        sphere.segmentCount = 40
        let material = DrawingSceneBuilder.material(color)
        if opacity < 1 {
            material.transparency = opacity
            // See-through shells must not hide what is inside them.
            material.writesToDepthBuffer = false
        }
        sphere.materials = [material]
        let node = SCNNode(geometry: sphere)
        node.position = center
        node.scale = radii
        if opacity < 1 { node.renderingOrder = 10 }
        return node
    }

    static func ball(at center: SCNVector3, radius: Double, color: NSColor) -> SCNNode {
        let sphere = SCNSphere(radius: CGFloat(radius))
        sphere.segmentCount = 24
        sphere.materials = [DrawingSceneBuilder.material(color)]
        let node = SCNNode(geometry: sphere)
        node.position = center
        return node
    }

    /// A bendy pipe through the given points.
    static func tube(through points: [SCNVector3], radius: Double, color: NSColor) -> SCNNode {
        let group = SCNNode()
        for index in points.indices {
            group.addChildNode(ball(at: points[index], radius: radius, color: color))
            if index > 0 {
                group.addChildNode(DrawingSceneBuilder.stick(from: points[index - 1], to: points[index], radius: CGFloat(radius), color: color))
            }
        }
        return group
    }

    /// A see-through or solid box with rounded edges.
    static func roundedBox(at center: SCNVector3, size: SCNVector3, chamfer: Double, color: NSColor, opacity: CGFloat = 1) -> SCNNode {
        let box = SCNBox(width: size.x, height: size.y, length: size.z, chamferRadius: CGFloat(chamfer))
        box.chamferSegmentCount = 6
        let material = DrawingSceneBuilder.material(color)
        if opacity < 1 {
            material.transparency = opacity
            material.writesToDepthBuffer = false
        }
        box.materials = [material]
        let node = SCNNode(geometry: box)
        node.position = center
        if opacity < 1 { node.renderingOrder = 10 }
        return node
    }

    static func capsule(at center: SCNVector3, radius: Double, length: Double, angles: SCNVector3, color: NSColor) -> SCNNode {
        let shape = SCNCapsule(capRadius: CGFloat(radius), height: CGFloat(length))
        shape.materials = [DrawingSceneBuilder.material(color)]
        let node = SCNNode(geometry: shape)
        node.position = center
        node.eulerAngles = angles
        return node
    }

    static func ring(radius: Double, thickness: Double, color: NSColor) -> SCNNode {
        let torus = SCNTorus(ringRadius: CGFloat(radius), pipeRadius: CGFloat(thickness))
        torus.ringSegmentCount = 96
        torus.materials = [DrawingSceneBuilder.material(color, isFlat: true)]
        return SCNNode(geometry: torus)
    }

    /// The same "random" numbers every time, so a model looks the same on every Mac and in tests.
    private struct SteadyRandom {
        private var state: UInt64
        init(seed: UInt64) { state = seed }
        mutating func next() -> Double {
            state = state &* 6364136223846793005 &+ 1442695040888963407
            return Double((state >> 33) % 1_000_000) / 1_000_000
        }
        /// A point inside a ball of the given radius.
        mutating func pointInBall(radius: Double) -> SCNVector3 {
            while true {
                let x = next() * 2 - 1, y = next() * 2 - 1, z = next() * 2 - 1
                if x * x + y * y + z * z <= 1 { return ThambiModels.point(x * radius, y * radius, z * radius) }
            }
        }
    }

    // MARK: - Heart

    /// Four chambers and the great vessels, seen from the front. Red carries oxygen-rich blood,
    /// blue oxygen-poor blood, as in a textbook figure.
    private static func heart() -> Built {
        let root = SCNNode()
        var built = Built(root: root)
        func anchor(_ name: String, _ x: Double, _ y: Double, _ z: Double) {
            built.anchors[name] = PartAnchor(node: root, offset: point(x, y, z))
        }

        root.addChildNode(ellipsoid(at: point(0.48, -0.55, 0), radii: point(0.78, 1.05, 0.75), color: red))
        anchor("left ventricle", 1.15, -0.9, 0.5)
        root.addChildNode(ellipsoid(at: point(-0.42, -0.45, 0.22), radii: point(0.72, 0.92, 0.62), color: deepBlue))
        anchor("right ventricle", -1.1, -0.85, 0.6)
        root.addChildNode(ellipsoid(at: point(0.55, 0.72, -0.22), radii: point(0.5, 0.42, 0.45), color: red))
        anchor("left atrium", 1.25, 0.55, 0)
        root.addChildNode(ellipsoid(at: point(-0.68, 0.7, 0), radii: point(0.5, 0.48, 0.45), color: deepBlue))
        anchor("right atrium", -1.4, 0.55, 0.3)

        root.addChildNode(tube(through: [point(0.25, 0.4, 0.1), point(0.2, 1.45, 0.05), point(0.5, 1.9, -0.15), point(0.95, 1.75, -0.38), point(1.08, 1.1, -0.48), point(1.08, 0.3, -0.5)], radius: 0.2, color: red))
        anchor("aorta", 0.6, 2.25, -0.15)
        root.addChildNode(tube(through: [point(-0.25, 0.35, 0.42), point(-0.08, 1.12, 0.36), point(0.55, 1.36, 0.14)], radius: 0.16, color: deepBlue))
        root.addChildNode(tube(through: [point(-0.08, 1.12, 0.36), point(-0.78, 1.42, 0.12)], radius: 0.16, color: deepBlue))
        anchor("pulmonary artery", -0.2, 1.5, 0.75)
        root.addChildNode(tube(through: [point(-0.72, 2.05, -0.05), point(-0.7, 1.05, 0)], radius: 0.16, color: deepBlue))
        root.addChildNode(tube(through: [point(-0.72, -1.7, -0.12), point(-0.7, 0.32, -0.02)], radius: 0.16, color: deepBlue))
        anchor("vena cava", -1.2, 2.1, 0)
        root.addChildNode(tube(through: [point(1.45, 0.98, -0.5), point(0.9, 0.82, -0.32)], radius: 0.09, color: red))
        root.addChildNode(tube(through: [point(1.45, 0.62, -0.5), point(0.9, 0.64, -0.32)], radius: 0.09, color: red))
        anchor("pulmonary veins", 1.75, 0.95, -0.4)
        return built
    }

    // MARK: - Animal cell

    private static func cell() -> Built {
        let root = SCNNode()
        var built = Built(root: root)
        func anchor(_ name: String, _ x: Double, _ y: Double, _ z: Double) {
            built.anchors[name] = PartAnchor(node: root, offset: point(x, y, z))
        }
        var random = SteadyRandom(seed: 7)

        root.addChildNode(ellipsoid(at: point(0, 0, 0), radii: point(2.05, 1.85, 2.0), color: teal, opacity: 0.16))
        anchor("cell membrane", -1.7, 1.55, 0.4)

        let nucleusCenter = point(-0.35, 0.1, 0)
        root.addChildNode(ellipsoid(at: nucleusCenter, radii: point(0.72, 0.7, 0.7), color: blue, opacity: 0.6))
        anchor("nucleus", -1.2, 0.85, 0.5)
        root.addChildNode(ball(at: point(-0.28, 0.18, 0.1), radius: 0.22, color: deepBlue))
        anchor("nucleolus", -0.28, 0.18, 0.5)

        // Endoplasmic reticulum: folded sheets wrapped round the nucleus.
        for (index, radius) in [0.92, 1.04, 1.16].enumerated() {
            let fold = ring(radius: radius, thickness: 0.045, color: teal)
            fold.geometry?.materials = [DrawingSceneBuilder.material(teal)]
            fold.position = nucleusCenter
            fold.scale = point(1, 2.4, 1)
            fold.eulerAngles = point(0.25 * Double(index) - 0.2, 0, 0.18 * Double(index))
            root.addChildNode(fold)
        }
        anchor("endoplasmic reticulum", -1.45, -0.55, 0.6)

        // Mitochondria: short rounded rods.
        for (position, tilt) in [(point(1.15, 0.75, 0.3), 0.6), (point(0.6, -1.05, 0.7), -0.9), (point(-1.1, -1.0, -0.4), 0.3), (point(0.2, 1.2, -0.8), 1.2), (point(1.2, -0.2, -0.9), -0.4)] {
            let capsule = SCNCapsule(capRadius: 0.14, height: 0.6)
            capsule.materials = [DrawingSceneBuilder.material(amber)]
            let node = SCNNode(geometry: capsule)
            node.position = position
            node.eulerAngles = point(tilt, tilt * 0.7, 1.1 - tilt)
            root.addChildNode(node)
        }
        anchor("mitochondria", 1.5, 1.0, 0.35)

        // Golgi apparatus: a stack of curved, flattened sacs.
        for index in 0..<5 {
            let width = 0.5 - 0.05 * Double(index)
            root.addChildNode(ellipsoid(at: point(1.0, -0.62 - 0.11 * Double(index), 0.15), radii: point(width, 0.04, 0.26), color: green))
        }
        anchor("golgi apparatus", 1.55, -1.25, 0.3)

        for _ in 0..<34 {
            let position = random.pointInBall(radius: 1.6)
            // Keep them out of the nucleus.
            let dx = Double(position.x) + 0.35, dy = Double(position.y) - 0.1, dz = Double(position.z)
            guard dx * dx + dy * dy + dz * dz > 0.85 else { continue }
            root.addChildNode(ball(at: position, radius: 0.04, color: white))
        }
        anchor("ribosomes", -0.7, -1.5, 1.0)

        for position in [point(0.1, -1.3, -0.2), point(-0.9, 1.1, 0.5), point(0.9, 0.2, 1.1), point(-0.2, -0.6, -1.3)] {
            root.addChildNode(ball(at: position, radius: 0.13, color: red))
        }
        anchor("lysosomes", 0.1, -1.6, -0.2)

        let firstCentriole = DrawingSceneBuilder.stick(from: point(0.45, 1.0, 0.4), to: point(0.78, 1.0, 0.4), radius: 0.06, color: grey)
        let secondCentriole = DrawingSceneBuilder.stick(from: point(0.62, 0.8, 0.52), to: point(0.62, 1.12, 0.52), radius: 0.06, color: grey)
        root.addChildNode(firstCentriole)
        root.addChildNode(secondCentriole)
        anchor("centrioles", 0.75, 1.62, 0.5)
        return built
    }

    // MARK: - Engine

    /// One cylinder of a four-stroke engine, running: intake, compression, power, exhaust.
    private static func engine(isMoving: Bool) -> Built {
        let root = SCNNode()
        var built = Built(root: root, isAnimated: isMoving)

        let crankCenterY = -1.6
        let crankRadius = 0.5
        let rodLength = 1.6
        func pinHeight(atAngle angle: Double) -> Double {
            crankCenterY + crankRadius * cos(angle) + (rodLength * rodLength - crankRadius * crankRadius * sin(angle) * sin(angle)).squareRoot()
        }

        // Cylinder wall, see-through so the piston shows.
        let wall = SCNTube(innerRadius: 0.63, outerRadius: 0.72, height: 1.9)
        let wallMaterial = DrawingSceneBuilder.material(grey)
        wallMaterial.transparency = 0.28
        wallMaterial.writesToDepthBuffer = false
        wall.materials = [wallMaterial]
        let wallNode = SCNNode(geometry: wall)
        wallNode.position = point(0, 0.45, 0)
        wallNode.renderingOrder = 10
        root.addChildNode(wallNode)
        let head = SCNCylinder(radius: 0.72, height: 0.1)
        head.materials = [DrawingSceneBuilder.material(grey)]
        let headNode = SCNNode(geometry: head)
        headNode.position = point(0, 1.45, 0)
        root.addChildNode(headNode)
        built.anchors["cylinder"] = PartAnchor(node: root, offset: point(-1.15, 0.6, 0))

        // Piston, with the rod hanging from its pin and always aimed at the crank pin.
        let pistonNode = SCNNode()
        let pistonBody = SCNCylinder(radius: 0.6, height: 0.5)
        pistonBody.materials = [DrawingSceneBuilder.material(white)]
        let pistonBodyNode = SCNNode(geometry: pistonBody)
        pistonBodyNode.position = point(0, 0.12, 0)
        pistonNode.addChildNode(pistonBodyNode)
        root.addChildNode(pistonNode)
        built.anchors["piston"] = PartAnchor(node: pistonNode, offset: point(1.15, 0.2, 0))

        let crankNode = SCNNode()
        crankNode.position = point(0, crankCenterY, 0)
        let web = SCNCylinder(radius: 0.62, height: 0.14)
        web.materials = [DrawingSceneBuilder.material(amber)]
        let webNode = SCNNode(geometry: web)
        webNode.eulerAngles = point(Double.pi / 2, 0, 0)
        webNode.position = point(0, 0, -0.2)
        crankNode.addChildNode(webNode)
        let shaft = DrawingSceneBuilder.stick(from: point(0, 0, -0.9), to: point(0, 0, -0.2), radius: 0.12, color: amber)
        crankNode.addChildNode(shaft)
        let crankPin = ball(at: point(0, crankRadius, 0), radius: 0.11, color: amber)
        crankNode.addChildNode(crankPin)
        root.addChildNode(crankNode)
        built.anchors["crankshaft"] = PartAnchor(node: root, offset: point(1.1, crankCenterY - 0.3, 0))

        let rodNode = SCNNode()
        let rod = SCNCylinder(radius: 0.07, height: CGFloat(rodLength))
        rod.materials = [DrawingSceneBuilder.material(teal)]
        let rodBodyNode = SCNNode(geometry: rod)
        rodBodyNode.position = point(0, -rodLength / 2, 0)
        rodNode.addChildNode(rodBodyNode)
        let aim = SCNLookAtConstraint(target: crankPin)
        aim.localFront = point(0, -1, 0)
        aim.isGimbalLockEnabled = false
        rodNode.constraints = [aim]
        pistonNode.addChildNode(rodNode)
        built.anchors["connecting rod"] = PartAnchor(node: root, offset: point(-1.0, -0.75, 0))

        // Valves and spark plug in the head.
        func valve(x: Double, color: NSColor) -> SCNNode {
            let node = SCNNode()
            node.addChildNode(DrawingSceneBuilder.stick(from: point(0, 0, 0), to: point(0, 0.5, 0), radius: 0.04, color: color))
            let disc = SCNCylinder(radius: 0.17, height: 0.05)
            disc.materials = [DrawingSceneBuilder.material(color)]
            node.addChildNode(SCNNode(geometry: disc))
            node.position = point(x, 1.36, 0)
            return node
        }
        let intakeValve = valve(x: -0.32, color: blue)
        let exhaustValve = valve(x: 0.32, color: red)
        root.addChildNode(intakeValve)
        root.addChildNode(exhaustValve)
        built.anchors["intake valve"] = PartAnchor(node: root, offset: point(-0.75, 2.1, 0))
        built.anchors["exhaust valve"] = PartAnchor(node: root, offset: point(0.75, 2.1, 0))
        root.addChildNode(DrawingSceneBuilder.stick(from: point(0, 1.42, 0), to: point(0, 1.85, 0), radius: 0.06, color: white))
        let spark = ball(at: point(0, 1.3, 0), radius: 0.1, color: amber)
        spark.geometry?.materials = [DrawingSceneBuilder.material(amber, isFlat: true)]
        spark.opacity = 0
        root.addChildNode(spark)
        built.anchors["spark plug"] = PartAnchor(node: root, offset: point(0, 2.45, 0))

        guard isMoving else {
            // A still frame: piston part-way down on the intake stroke, intake valve open.
            let angle = Double.pi / 3
            crankNode.eulerAngles = point(0, 0, angle)
            pistonNode.position = point(0, pinHeight(atAngle: angle), 0)
            intakeValve.position = point(-0.32, 1.24, 0)
            return built
        }

        // One full cycle is two turns of the crank: intake, compression, power, exhaust.
        let secondsPerTurn = 2.0
        crankNode.runAction(.repeatForever(.rotateBy(x: 0, y: 0, z: CGFloat.pi * 2, duration: secondsPerTurn)))
        let framesPerTurn = 60
        pistonNode.position = point(0, pinHeight(atAngle: 0), 0)
        let pistonFrames = (1...framesPerTurn).map { frame -> SCNAction in
            let angle = Double.pi * 2 * Double(frame) / Double(framesPerTurn)
            return .move(to: point(0, pinHeight(atAngle: angle), 0), duration: secondsPerTurn / Double(framesPerTurn))
        }
        pistonNode.runAction(.repeatForever(.sequence(pistonFrames)))

        let strokeSeconds = secondsPerTurn / 2
        func opening(startingAtStroke stroke: Double) -> SCNAction {
            .repeatForever(.sequence([
                .wait(duration: strokeSeconds * stroke),
                .moveBy(x: 0, y: -0.13, z: 0, duration: 0.12),
                .wait(duration: strokeSeconds - 0.24),
                .moveBy(x: 0, y: 0.13, z: 0, duration: 0.12),
                .wait(duration: strokeSeconds * (3 - stroke))
            ]))
        }
        intakeValve.runAction(opening(startingAtStroke: 0))
        exhaustValve.runAction(opening(startingAtStroke: 3))
        spark.runAction(.repeatForever(.sequence([
            .wait(duration: strokeSeconds * 2 - 0.05),
            .fadeIn(duration: 0.04),
            .fadeOut(duration: 0.22),
            .wait(duration: strokeSeconds * 2 - 0.21)
        ])))
        return built
    }

    // MARK: - DNA

    private static func dna() -> Built {
        let root = SCNNode()
        var built = Built(root: root)
        let pairCount = 22
        let rise = 0.24
        let radius = 0.85
        let twist = Double.pi * 2 / 10.5
        var random = SteadyRandom(seed: 11)
        var previousFirst: SCNVector3?
        var previousSecond: SCNVector3?
        var adenineThymineAnchor: SCNVector3?
        var guanineCytosineAnchor: SCNVector3?

        for index in 0..<pairCount {
            let angle = Double(index) * twist
            let y = (Double(index) - Double(pairCount - 1) / 2) * rise
            let first = point(radius * cos(angle), y, radius * sin(angle))
            // The second strand sits a little less than half a turn round, which makes the two grooves.
            let second = point(radius * cos(angle + 2.4), y, radius * sin(angle + 2.4))
            root.addChildNode(ball(at: first, radius: 0.1, color: blue))
            root.addChildNode(ball(at: second, radius: 0.1, color: teal))
            if let previousFirst { root.addChildNode(DrawingSceneBuilder.stick(from: previousFirst, to: first, radius: 0.06, color: blue)) }
            if let previousSecond { root.addChildNode(DrawingSceneBuilder.stick(from: previousSecond, to: second, radius: 0.06, color: teal)) }
            previousFirst = first
            previousSecond = second

            // Each rung is two bases meeting in the middle: A with T, G with C.
            let middle = point((Double(first.x) + Double(second.x)) / 2, y, (Double(first.z) + Double(second.z)) / 2)
            let isAdenineThymine = random.next() < 0.5
            let isFlipped = random.next() < 0.5
            let colors: (NSColor, NSColor) = isAdenineThymine ? (amber, red) : (green, white)
            root.addChildNode(DrawingSceneBuilder.stick(from: first, to: middle, radius: 0.045, color: isFlipped ? colors.1 : colors.0))
            root.addChildNode(DrawingSceneBuilder.stick(from: middle, to: second, radius: 0.045, color: isFlipped ? colors.0 : colors.1))
            if isAdenineThymine, adenineThymineAnchor == nil, index > 3 { adenineThymineAnchor = middle }
            if !isAdenineThymine, guanineCytosineAnchor == nil, index > 12 { guanineCytosineAnchor = middle }
        }
        let top = (Double(pairCount - 1) / 2) * rise
        built.anchors["sugar-phosphate backbone"] = PartAnchor(node: root, offset: point(1.35, top * 0.6, 0))
        built.anchors["base pairs"] = PartAnchor(node: root, offset: point(-1.45, 0, 0))
        built.anchors["adenine-thymine pair"] = PartAnchor(node: root, offset: point(1.5, Double(adenineThymineAnchor?.y ?? -1), 0.2))
        built.anchors["guanine-cytosine pair"] = PartAnchor(node: root, offset: point(-1.5, Double(guanineCytosineAnchor?.y ?? 1), 0.2))
        return built
    }

    // MARK: - Atom

    /// Carbon in the Bohr picture: six protons and six neutrons, two electrons then four.
    private static func atom(isMoving: Bool) -> Built {
        let root = SCNNode()
        var built = Built(root: root, isAnimated: isMoving)
        var random = SteadyRandom(seed: 3)
        for index in 0..<12 {
            let position = random.pointInBall(radius: 0.26)
            root.addChildNode(ball(at: position, radius: 0.13, color: index % 2 == 0 ? red : grey))
        }
        built.anchors["nucleus"] = PartAnchor(node: root, offset: point(0, 0.5, 0))
        built.anchors["protons"] = PartAnchor(node: root, offset: point(-0.62, -0.1, 0.2))
        built.anchors["neutrons"] = PartAnchor(node: root, offset: point(0.66, -0.12, 0.2))

        var firstElectron: SCNNode?
        for (shellIndex, shell) in [(radius: 1.1, electrons: 2, seconds: 5.0, tilt: 0.18), (radius: 1.95, electrons: 4, seconds: 9.0, tilt: -0.12)].enumerated() {
            let shellNode = SCNNode()
            shellNode.eulerAngles = point(shell.tilt, 0, shell.tilt * 0.6)
            shellNode.addChildNode(ring(radius: shell.radius, thickness: 0.012, color: grey))
            let spinner = SCNNode()
            for electronIndex in 0..<shell.electrons {
                let angle = Double.pi * 2 * Double(electronIndex) / Double(shell.electrons) + Double(shellIndex) * 0.6
                let electron = ball(at: point(shell.radius * cos(angle), 0, shell.radius * sin(angle)), radius: 0.085, color: blue)
                spinner.addChildNode(electron)
                if firstElectron == nil { firstElectron = electron }
            }
            if isMoving {
                spinner.runAction(.repeatForever(.rotateBy(x: 0, y: CGFloat.pi * 2, z: 0, duration: shell.seconds)))
            }
            shellNode.addChildNode(spinner)
            root.addChildNode(shellNode)
        }
        if let firstElectron {
            built.anchors["electrons"] = PartAnchor(node: firstElectron, offset: point(0, 0.2, 0))
        }
        built.anchors["electron shells"] = PartAnchor(node: root, offset: point(0, 0.42, -2.0))
        return built
    }

    // MARK: - Solar system

    /// The sun and eight planets in order. Sizes and distances are squeezed to fit: at true scale
    /// the planets would be invisible specks.
    private static func solarSystem(isMoving: Bool) -> Built {
        let root = SCNNode()
        var built = Built(root: root, isAnimated: isMoving)
        let sun = ball(at: point(0, 0, 0), radius: 0.5, color: amber)
        sun.geometry?.materials = [DrawingSceneBuilder.material(amber, isFlat: true)]
        root.addChildNode(sun)
        built.anchors["sun"] = PartAnchor(node: root, offset: point(0, 0.62, 0))

        let planets: [(name: String, radius: Double, distance: Double, color: NSColor, seconds: Double)] = [
            ("mercury", 0.055, 0.9, grey, 6), ("venus", 0.1, 1.22, white, 10), ("earth", 0.105, 1.58, blue, 14),
            ("mars", 0.075, 1.95, red, 20), ("jupiter", 0.27, 2.6, amber, 34), ("saturn", 0.22, 3.3, white, 46),
            ("uranus", 0.16, 3.9, teal, 60), ("neptune", 0.155, 4.4, deepBlue, 76)
        ]
        for (index, planet) in planets.enumerated() {
            root.addChildNode(ring(radius: planet.distance, thickness: 0.006, color: NSColor(DS.Colors.borderStrong)))
            let orbit = SCNNode()
            orbit.eulerAngles = point(0, Double(index) * 0.83, 0)
            let body = ball(at: point(planet.distance, 0, 0), radius: planet.radius, color: planet.color)
            if planet.name == "saturn" {
                let rings = ring(radius: planet.radius * 1.75, thickness: 0.03, color: grey)
                rings.scale = point(1, 0.15, 1)
                rings.eulerAngles = point(0.4, 0, 0)
                body.addChildNode(rings)
            }
            orbit.addChildNode(body)
            if isMoving {
                orbit.runAction(.repeatForever(.rotateBy(x: 0, y: CGFloat.pi * 2, z: 0, duration: planet.seconds)))
            }
            root.addChildNode(orbit)
            built.anchors[planet.name] = PartAnchor(node: body, offset: point(0, planet.radius + 0.1, 0))
        }
        return built
    }

    // MARK: - Plant cell

    /// A box-shaped cell inside a stiff wall, with a large central vacuole and chloroplasts.
    private static func plantCell() -> Built {
        let root = SCNNode()
        var built = Built(root: root)
        func anchor(_ name: String, _ x: Double, _ y: Double, _ z: Double) {
            built.anchors[name] = PartAnchor(node: root, offset: point(x, y, z))
        }

        root.addChildNode(roundedBox(at: point(0, 0, 0), size: point(3.7, 2.7, 2.3), chamfer: 0.32, color: green, opacity: 0.2))
        anchor("cell wall", -1.95, 1.5, 0.9)
        root.addChildNode(roundedBox(at: point(0, 0, 0), size: point(3.45, 2.45, 2.05), chamfer: 0.3, color: teal, opacity: 0.12))
        anchor("cell membrane", -1.5, -1.4, 0.95)

        root.addChildNode(ellipsoid(at: point(0.25, -0.05, 0), radii: point(1.0, 0.72, 0.62), color: blue, opacity: 0.38))
        anchor("vacuole", 0.35, -0.05, 0.75)

        let nucleusCenter = point(-1.12, 0.52, 0.2)
        root.addChildNode(ellipsoid(at: nucleusCenter, radii: point(0.4, 0.38, 0.38), color: deepBlue, opacity: 0.75))
        root.addChildNode(ball(at: point(-1.08, 0.56, 0.32), radius: 0.13, color: blue))
        anchor("nucleus", -1.15, 1.0, 0.45)

        // Chloroplasts: flattened green discs with a darker stack (granum) inside.
        for (position, tilt) in [(point(1.3, 0.85, 0.4), 0.4), (point(1.32, -0.82, -0.3), -0.5), (point(-0.4, -0.95, 0.5), 0.2),
                                 (point(-1.3, -0.62, -0.4), -0.3), (point(0.5, 0.92, -0.5), 0.6), (point(-0.35, 0.95, 0.62), -0.2)] {
            let chloroplast = ellipsoid(at: position, radii: point(0.28, 0.11, 0.17), color: green)
            chloroplast.eulerAngles = point(tilt, tilt * 1.3, tilt * 0.5)
            root.addChildNode(chloroplast)
        }
        anchor("chloroplasts", 1.5, 1.1, 0.45)

        for (position, tilt) in [(point(-1.3, -0.1, 0.62), 0.9), (point(1.3, 0.05, 0.68), -0.7), (point(0.95, -0.98, 0.5), 1.4)] {
            root.addChildNode(capsule(at: position, radius: 0.1, length: 0.46, angles: point(tilt, 0.3, 1.1 - tilt), color: amber))
        }
        anchor("mitochondria", 1.45, -0.25, 0.85)
        return built
    }

    // MARK: - Neuron

    /// A nerve cell: dendrites into the cell body, the axon wrapped in myelin, the terminals.
    /// Moving, a signal jumps from gap to gap down the axon, as it does in a myelinated nerve.
    private static func neuron(isMoving: Bool) -> Built {
        let root = SCNNode()
        var built = Built(root: root, isAnimated: isMoving)
        func anchor(_ name: String, _ x: Double, _ y: Double, _ z: Double) {
            built.anchors[name] = PartAnchor(node: root, offset: point(x, y, z))
        }
        let bodyCenter = (x: -2.2, y: 0.0)

        root.addChildNode(ellipsoid(at: point(bodyCenter.x, bodyCenter.y, 0), radii: point(0.55, 0.5, 0.5), color: teal, opacity: 0.55))
        anchor("cell body", -2.2, -0.78, 0.4)
        root.addChildNode(ball(at: point(bodyCenter.x, bodyCenter.y, 0), radius: 0.2, color: deepBlue))
        anchor("nucleus", -2.2, 0.0, 0.55)

        // Dendrites: branching twigs reaching out from the cell body.
        for (angle, lean) in [(2.05, 0.3), (2.7, -0.25), (3.3, 0.2), (3.95, -0.3), (4.5, 0.25)] {
            let direction = (x: cos(angle), y: sin(angle))
            let start = point(bodyCenter.x + 0.45 * direction.x, bodyCenter.y + 0.42 * direction.y, 0)
            let middle = point(bodyCenter.x + 1.0 * direction.x, bodyCenter.y + 0.95 * direction.y, lean)
            root.addChildNode(tube(through: [start, middle], radius: 0.05, color: teal))
            for fork in [-0.5, 0.5] {
                let forkAngle = angle + fork
                let end = point(Double(middle.x) + 0.45 * cos(forkAngle), Double(middle.y) + 0.45 * sin(forkAngle), lean * 1.6)
                root.addChildNode(tube(through: [middle, end], radius: 0.03, color: teal))
            }
        }
        anchor("dendrites", -3.25, 1.0, 0.3)

        root.addChildNode(tube(through: [point(-1.66, 0, 0), point(2.4, 0, 0)], radius: 0.07, color: teal))
        anchor("axon", 1.65, -0.38, 0.1)

        // Myelin sheath in segments; the bare gaps between them are the nodes of Ranvier.
        let segmentCenters = [-1.1, -0.3, 0.5, 1.3]
        for x in segmentCenters {
            root.addChildNode(capsule(at: point(x, 0, 0), radius: 0.16, length: 0.7, angles: point(0, 0, Double.pi / 2), color: white))
        }
        anchor("myelin sheath", -0.9, 0.55, 0.1)
        anchor("nodes of ranvier", 0.1, -0.42, 0.15)

        let terminalEnds = [point(2.95, 0.48, 0.12), point(3.08, 0, -0.1), point(2.92, -0.48, 0.15)]
        for end in terminalEnds {
            root.addChildNode(tube(through: [point(2.4, 0, 0), end], radius: 0.035, color: teal))
            root.addChildNode(ball(at: end, radius: 0.1, color: amber))
        }
        anchor("axon terminals", 3.15, 0.75, 0.1)

        // The signal: a small glowing bead.
        let impulse = ball(at: point(0, 0, 0), radius: 0.11, color: amber)
        impulse.geometry?.materials = [DrawingSceneBuilder.material(amber, isFlat: true)]
        root.addChildNode(impulse)
        built.anchors["nerve impulse"] = PartAnchor(node: impulse, offset: point(0, 0.28, 0))
        let stops = [-1.66, -0.7, 0.1, 0.9, 1.7, 2.4]
        guard isMoving else {
            impulse.position = point(0.1, 0, 0)
            return built
        }
        impulse.position = point(stops[0], 0, 0)
        impulse.opacity = 0
        var hops: [SCNAction] = [.fadeIn(duration: 0.1)]
        for x in stops.dropFirst() {
            hops.append(.move(to: point(x, 0, 0), duration: 0.14))
            hops.append(.wait(duration: 0.22))
        }
        hops.append(.group([.move(to: terminalEnds[1], duration: 0.2), .fadeOut(duration: 0.3)]))
        hops.append(.wait(duration: 0.9))
        hops.append(.move(to: point(stops[0], 0, 0), duration: 0))
        impulse.runAction(.repeatForever(.sequence(hops)))
        return built
    }

    // MARK: - The Earth's layers

    /// The Earth cut through the middle: crust, mantle, outer and inner core. The crust is drawn
    /// far thicker than it is (at true scale it would be thinner than a line).
    private static func earthLayers() -> Built {
        let root = SCNNode()
        var built = Built(root: root)
        func anchor(_ name: String, _ x: Double, _ y: Double, _ z: Double) {
            built.anchors[name] = PartAnchor(node: root, offset: point(x, y, z))
        }
        let layers: [(name: String, outer: Double, inner: Double, color: NSColor, shellOpacity: CGFloat)] = [
            ("crust", 2.0, 1.84, green, 0.14), ("mantle", 1.84, 1.1, red, 0.16),
            ("outer core", 1.1, 0.42, amber, 0.24), ("inner core", 0.42, 0, white, 1)
        ]
        // The cut face: flat rings, one per layer.
        for layer in layers {
            let face: SCNGeometry = layer.inner > 0
                ? SCNTube(innerRadius: CGFloat(layer.inner), outerRadius: CGFloat(layer.outer), height: 0.04)
                : SCNCylinder(radius: CGFloat(layer.outer), height: 0.04)
            face.materials = [DrawingSceneBuilder.material(layer.color)]
            let node = SCNNode(geometry: face)
            node.eulerAngles = point(Double.pi / 2, 0, 0)
            root.addChildNode(node)
        }
        // Each layer as a faint shell around the cut, so the picture still reads from the side.
        for layer in layers {
            root.addChildNode(ellipsoid(at: point(0, 0, 0), radii: point(layer.outer, layer.outer, layer.outer), color: layer.color, opacity: layer.shellOpacity))
        }
        anchor("crust", 0.0, 2.22, 0.1)
        anchor("mantle", 1.15, 0.95, 0.1)
        anchor("outer core", 0.55, -0.55, 0.1)
        anchor("inner core", 0.0, 0.0, 0.1)
        return built
    }

    // MARK: - Electric motor

    /// A simple DC motor: a coil on an axle between two magnets, with a split-ring commutator
    /// and brushes. Moving, the coil turns.
    private static func motor(isMoving: Bool) -> Built {
        let root = SCNNode()
        var built = Built(root: root, isAnimated: isMoving)
        func anchor(_ name: String, _ x: Double, _ y: Double, _ z: Double) {
            built.anchors[name] = PartAnchor(node: root, offset: point(x, y, z))
        }

        root.addChildNode(roundedBox(at: point(-1.55, 0, 0), size: point(0.6, 1.5, 1.3), chamfer: 0.05, color: red))
        anchor("north pole", -1.55, 0.98, 0.3)
        root.addChildNode(roundedBox(at: point(1.55, 0, 0), size: point(0.6, 1.5, 1.3), chamfer: 0.05, color: blue))
        anchor("south pole", 1.55, 0.98, 0.3)
        // Field lines run from north to south.
        for (y, z) in [(0.45, 0.35), (-0.45, 0.35), (0.45, -0.35), (-0.45, -0.35)] {
            let line = SCNNode()
            line.addChildNode(DrawingSceneBuilder.stick(from: point(-1.2, y, z), to: point(1.05, y, z), radius: 0.012, color: teal))
            let head = SCNCone(topRadius: 0, bottomRadius: 0.045, height: 0.14)
            head.materials = [DrawingSceneBuilder.material(teal)]
            let headNode = SCNNode(geometry: head)
            headNode.position = point(1.12, y, z)
            headNode.eulerAngles = point(0, 0, -Double.pi / 2)
            line.addChildNode(headNode)
            root.addChildNode(line)
        }
        anchor("magnetic field", 0, -0.78, 0.55)

        // Everything that turns sits on the rotor; the axle runs front to back (z).
        let rotor = SCNNode()
        rotor.addChildNode(DrawingSceneBuilder.stick(from: point(0, 0, -1.7), to: point(0, 0, 1.15), radius: 0.05, color: grey))
        rotor.addChildNode(tube(through: [point(0.2, 0, -1.02), point(0.8, 0, -0.72), point(0.8, 0, 0.72), point(-0.8, 0, 0.72), point(-0.8, 0, -0.72), point(-0.2, 0, -1.02)], radius: 0.05, color: amber))
        for half in [0.0, Double.pi] {
            let segment = SCNTube(innerRadius: 0.1, outerRadius: 0.2, height: 0.28)
            segment.materials = [DrawingSceneBuilder.material(amber)]
            let node = SCNNode(geometry: segment)
            node.position = point(0, 0, -1.12)
            node.eulerAngles = point(Double.pi / 2, half, 0)
            node.scale = point(1, 1, 0.92)
            rotor.addChildNode(node)
        }
        root.addChildNode(rotor)
        built.anchors["coil"] = PartAnchor(node: root, offset: point(0.0, 0.95, 0.75))
        anchor("commutator", 0.0, 0.55, -1.15)
        anchor("axle", 0.0, 0.25, 1.35)

        for x in [-0.3, 0.3] {
            root.addChildNode(roundedBox(at: point(x, 0, -1.12), size: point(0.2, 0.16, 0.2), chamfer: 0.02, color: grey))
            root.addChildNode(DrawingSceneBuilder.stick(from: point(x * 1.3, 0, -1.12), to: point(x * 2.4, -0.9, -1.12), radius: 0.018, color: grey))
        }
        anchor("brushes", -0.75, -0.55, -1.15)

        guard isMoving else {
            rotor.eulerAngles = point(0, 0, 0.5)
            return built
        }
        rotor.runAction(.repeatForever(.rotateBy(x: 0, y: 0, z: CGFloat.pi * 2, duration: 3)))
        return built
    }

    // MARK: - Eye

    /// The eye from the side, cut open: light comes in from the left and meets at the retina.
    private static func eye() -> Built {
        let root = SCNNode()
        var built = Built(root: root)
        func anchor(_ name: String, _ x: Double, _ y: Double, _ z: Double) {
            built.anchors[name] = PartAnchor(node: root, offset: point(x, y, z))
        }
        // The cut face of the three coats, drawn as arcs so the front stays open for the cornea.
        func arc(radius: Double, thickness: Double, color: NSColor) {
            let steps = 46
            var last: SCNVector3?
            for step in 0...steps {
                let angle = (-148.0 + 296.0 * Double(step) / Double(steps)) * Double.pi / 180
                let next = point(radius * cos(angle), radius * sin(angle), 0)
                if let last { root.addChildNode(DrawingSceneBuilder.stick(from: last, to: next, radius: CGFloat(thickness), color: color)) }
                root.addChildNode(ball(at: next, radius: thickness, color: color))
                last = next
            }
        }
        arc(radius: 1.6, thickness: 0.07, color: white)
        arc(radius: 1.46, thickness: 0.045, color: red)
        root.addChildNode(ellipsoid(at: point(0, 0, 0), radii: point(1.55, 1.55, 1.55), color: white, opacity: 0.1))
        anchor("sclera", 0.5, 1.86, 0.1)
        anchor("retina", 1.05, -1.0, 0.35)
        // The cornea bulges out at the front.
        root.addChildNode(ellipsoid(at: point(-1.18, 0, 0), radii: point(0.62, 0.88, 0.88), color: teal, opacity: 0.22))
        anchor("cornea", -1.9, -1.0, 0.2)
        // The iris: a ring with the pupil as its hole.
        let iris = SCNTube(innerRadius: 0.27, outerRadius: 0.8, height: 0.06)
        iris.materials = [DrawingSceneBuilder.material(blue)]
        let irisNode = SCNNode(geometry: iris)
        irisNode.position = point(-1.12, 0, 0)
        irisNode.eulerAngles = point(0, 0, Double.pi / 2)
        root.addChildNode(irisNode)
        anchor("iris", -1.5, 1.05, 0.3)
        anchor("pupil", -1.25, -0.02, 0.75)
        root.addChildNode(ellipsoid(at: point(-0.82, 0, 0), radii: point(0.24, 0.55, 0.55), color: teal, opacity: 0.6))
        anchor("lens", -0.6, 0.82, 0.2)
        anchor("vitreous humour", 0.35, 0.25, 0.3)
        root.addChildNode(tube(through: [point(1.5, -0.28, 0), point(1.9, -0.42, 0), point(2.5, -0.58, 0)], radius: 0.17, color: amber))
        anchor("optic nerve", 2.35, -0.95, 0.2)
        // Light bends at the cornea and lens and crosses to a point on the retina, upside down.
        for y in [0.42, 0, -0.42] {
            root.addChildNode(tube(through: [point(-3.2, y, 0.05), point(-1.62, y * 0.75, 0.05), point(-0.82, y * 0.55, 0.05), point(1.42, 0.05, 0.05)], radius: 0.016, color: amber))
        }
        anchor("light rays", -2.8, 0.72, 0.1)
        return built
    }

    // MARK: - Transformer

    /// A square iron core with many turns on one side and half as many on the other.
    private static func transformer(isMoving: Bool) -> Built {
        let root = SCNNode()
        var built = Built(root: root, isAnimated: isMoving)
        func anchor(_ name: String, _ x: Double, _ y: Double, _ z: Double) {
            built.anchors[name] = PartAnchor(node: root, offset: point(x, y, z))
        }
        for (center, size) in [(point(-1.1, 0, 0), point(0.45, 2.4, 0.5)), (point(1.1, 0, 0), point(0.45, 2.4, 0.5)),
                               (point(0, 1.2, 0), point(2.65, 0.45, 0.5)), (point(0, -1.2, 0), point(2.65, 0.45, 0.5))] {
            root.addChildNode(roundedBox(at: center, size: size, chamfer: 0.04, color: grey))
        }
        anchor("iron core", 0, 1.72, 0.3)
        func coil(x: Double, turns: Int, color: NSColor) {
            for turn in 0..<turns {
                let loop = ring(radius: 0.44, thickness: 0.055, color: color)
                loop.geometry?.materials = [DrawingSceneBuilder.material(color)]
                loop.position = point(x, -0.75 + 1.5 * Double(turn) / Double(max(1, turns - 1)), 0)
                root.addChildNode(loop)
            }
        }
        coil(x: -1.1, turns: 12, color: amber)
        coil(x: 1.1, turns: 6, color: teal)
        anchor("primary coil", -1.1, 0.0, 0.75)
        anchor("secondary coil", 1.1, 0.0, 0.75)
        for y in [-0.75, 0.75] {
            root.addChildNode(tube(through: [point(-1.52, y, 0), point(-2.5, y, 0)], radius: 0.03, color: amber))
            root.addChildNode(tube(through: [point(1.52, y, 0), point(2.5, y, 0)], radius: 0.03, color: teal))
        }
        let supply = ring(radius: 0.4, thickness: 0.03, color: amber)
        supply.eulerAngles = point(Double.pi / 2, 0, 0)
        supply.position = point(-2.5, 0, 0)
        root.addChildNode(supply)
        for y in [-0.75, 0.75] { root.addChildNode(tube(through: [point(-2.5, y, 0), point(-2.5, y > 0 ? 0.4 : -0.4, 0)], radius: 0.03, color: amber)) }
        anchor("alternating supply", -2.5, 1.0, 0.2)
        root.addChildNode(roundedBox(at: point(2.5, 0, 0), size: point(0.28, 0.9, 0.28), chamfer: 0.04, color: teal))
        for y in [-0.75, 0.75] { root.addChildNode(tube(through: [point(2.5, y, 0), point(2.5, y > 0 ? 0.45 : -0.45, 0)], radius: 0.03, color: teal)) }
        anchor("load", 2.5, 1.0, 0.2)
        // The flux runs round the core and reverses with the current.
        let path = [point(-1.1, -1.2, 0.3), point(-1.1, 1.2, 0.3), point(1.1, 1.2, 0.3), point(1.1, -1.2, 0.3)]
        for index in path.indices { root.addChildNode(DrawingSceneBuilder.stick(from: path[index], to: path[(index + 1) % 4], radius: 0.02, color: blue)) }
        anchor("magnetic flux", 0, -1.72, 0.35)
        let bead = ball(at: path[0], radius: 0.09, color: blue)
        bead.geometry?.materials = [DrawingSceneBuilder.material(blue, isFlat: true)]
        root.addChildNode(bead)
        if isMoving {
            let once = SCNAction.sequence((path.dropFirst() + [path[0]]).map { .move(to: $0, duration: 0.8) })
            let back = SCNAction.sequence((path.dropFirst().reversed() + [path[0]]).map { .move(to: $0, duration: 0.8) })
            bead.runAction(.repeatForever(.sequence([once, back])))
        }
        return built
    }

    // MARK: - Volcano

    /// A stratovolcano with its front half cut away: magma chamber, vents and layers.
    private static func volcano(isMoving: Bool) -> Built {
        let root = SCNNode()
        var built = Built(root: root, isAnimated: isMoving)
        func anchor(_ name: String, _ x: Double, _ y: Double, _ z: Double) {
            built.anchors[name] = PartAnchor(node: root, offset: point(x, y, z))
        }
        // The layers: cones inside cones, see-through, so the inside shows.
        for (bottom, height, color, opacity) in [(2.2, 2.0, grey, 0.34), (1.75, 1.75, red, 0.3), (1.3, 1.5, grey, 0.3)] as [(Double, Double, NSColor, CGFloat)] {
            let cone = SCNCone(topRadius: 0.28, bottomRadius: CGFloat(bottom), height: CGFloat(height))
            cone.radialSegmentCount = 48
            let material = DrawingSceneBuilder.material(color)
            material.transparency = opacity
            material.writesToDepthBuffer = false
            cone.materials = [material]
            let node = SCNNode(geometry: cone)
            node.position = point(0, height / 2 - 0.6, 0)
            node.renderingOrder = 10
            root.addChildNode(node)
        }
        anchor("ash and lava layers", -1.75, 0.35, 0.5)
        anchor("crater", 0.62, 1.6, 0.1)
        root.addChildNode(ellipsoid(at: point(0, -1.5, 0), radii: point(1.15, 0.5, 0.8), color: red))
        anchor("magma chamber", 0, -2.25, 0.3)
        root.addChildNode(tube(through: [point(0, -1.2, 0), point(0.05, -0.3, 0), point(0, 0.6, 0), point(0, 1.42, 0)], radius: 0.13, color: amber))
        anchor("main vent", -0.55, -0.45, 0.5)
        root.addChildNode(tube(through: [point(0.04, 0.1, 0), point(0.6, 0.35, 0.1), point(1.12, 0.55, 0.15)], radius: 0.07, color: amber))
        anchor("side vent", 1.75, 0.72, 0.3)
        root.addChildNode(tube(through: [point(-0.22, 1.4, 0.15), point(-0.75, 0.8, 0.55), point(-1.2, 0.2, 0.8), point(-1.65, -0.35, 1.05)], radius: 0.1, color: red))
        anchor("lava flow", -2.1, -0.4, 1.2)
        let ground = SCNCylinder(radius: 2.7, height: 0.06)
        let groundMaterial = DrawingSceneBuilder.material(green)
        groundMaterial.transparency = 0.35
        groundMaterial.writesToDepthBuffer = false
        ground.materials = [groundMaterial]
        let groundNode = SCNNode(geometry: ground)
        groundNode.position = point(0, -0.63, 0)
        root.addChildNode(groundNode)
        // The cloud: grey puffs above the crater, rising when the picture may move.
        let cloud = SCNNode()
        for (x, y, z, size) in [(0.0, 1.75, 0.0, 0.26), (-0.28, 2.05, 0.1, 0.34), (0.3, 2.15, -0.1, 0.38), (0.0, 2.45, 0.1, 0.46), (-0.4, 2.6, -0.1, 0.34), (0.42, 2.65, 0.1, 0.36)] {
            cloud.addChildNode(ball(at: point(x, y, z), radius: size, color: grey))
        }
        root.addChildNode(cloud)
        anchor("ash cloud", 1.1, 2.5, 0.1)
        if isMoving {
            let rise = SCNAction.moveBy(x: 0, y: 0.18, z: 0, duration: 2)
            rise.timingMode = .easeInEaseOut
            cloud.runAction(.repeatForever(.sequence([rise, rise.reversed()])))
        }
        return built
    }

    // MARK: - Earth and Moon

    /// Sunlight from one side, the Earth turning on its tilted axis, the Moon going round it.
    /// The half of the Moon facing the Sun is lit, which is what makes its phases.
    private static func earthAndMoon(isMoving: Bool) -> Built {
        let root = SCNNode()
        var built = Built(root: root, isAnimated: isMoving)

        let sun = ball(at: point(-3.2, 0, 0), radius: 0.5, color: amber)
        sun.geometry?.materials = [DrawingSceneBuilder.material(amber, isFlat: true)]
        root.addChildNode(sun)
        built.anchors["sun"] = PartAnchor(node: root, offset: point(-3.2, 0.68, 0))
        for y in [0.42, 0, -0.42] {
            let ray = SCNNode()
            ray.addChildNode(DrawingSceneBuilder.stick(from: point(-2.55, y, 0), to: point(-1.95, y, 0), radius: 0.015, color: amber))
            let head = SCNCone(topRadius: 0, bottomRadius: 0.05, height: 0.14)
            head.materials = [DrawingSceneBuilder.material(amber)]
            let headNode = SCNNode(geometry: head)
            headNode.position = point(-1.88, y, 0)
            headNode.eulerAngles = point(0, 0, -Double.pi / 2)
            ray.addChildNode(headNode)
            root.addChildNode(ray)
        }
        built.anchors["sunlight"] = PartAnchor(node: root, offset: point(-2.25, 0.62, 0))
        // Light from the Sun's side, so the far halves of the Earth and Moon are darker.
        let sunlight = SCNLight()
        sunlight.type = .directional
        sunlight.intensity = 900
        let sunlightNode = SCNNode()
        sunlightNode.light = sunlight
        sunlightNode.eulerAngles = point(0, -Double.pi / 2, 0)
        root.addChildNode(sunlightNode)

        // The Earth leans 23.4° and turns about that lean.
        let tilt = SCNNode()
        tilt.eulerAngles = point(0, 0, -23.4 * Double.pi / 180)
        let earth = ball(at: point(0, 0, 0), radius: 0.45, color: blue)
        let land = ellipsoid(at: point(0.22, 0.18, 0.3), radii: point(0.2, 0.16, 0.13), color: green)
        earth.addChildNode(land)
        tilt.addChildNode(earth)
        tilt.addChildNode(DrawingSceneBuilder.stick(from: point(0, -0.68, 0), to: point(0, 0.68, 0), radius: 0.015, color: white))
        root.addChildNode(tilt)
        built.anchors["earth"] = PartAnchor(node: root, offset: point(0.0, -0.66, 0.3))
        built.anchors["earth's axis"] = PartAnchor(node: tilt, offset: point(0, 0.86, 0))

        root.addChildNode(ring(radius: 1.55, thickness: 0.006, color: NSColor(DS.Colors.borderStrong)))
        built.anchors["moon's orbit"] = PartAnchor(node: root, offset: point(0.2, 0.12, -1.75))
        let orbit = SCNNode()
        let moon = ball(at: point(1.55, 0, 0), radius: 0.13, color: white)
        orbit.addChildNode(moon)
        root.addChildNode(orbit)
        built.anchors["moon"] = PartAnchor(node: moon, offset: point(0, 0.25, 0))

        guard isMoving else {
            orbit.eulerAngles = point(0, 0.9, 0)
            return built
        }
        earth.runAction(.repeatForever(.rotateBy(x: 0, y: CGFloat.pi * 2, z: 0, duration: 4)))
        orbit.runAction(.repeatForever(.rotateBy(x: 0, y: CGFloat.pi * 2, z: 0, duration: 20)))
        return built
    }
}
