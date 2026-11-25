//
//  ThambiMolecules.swift
//  leanring-buddy
//
//  Molecules and crystal lattices worked out on the Mac. The AI sends only a name ("molecule: CH4",
//  "lattice: fcc"), which costs a few tokens, and the shape is always right: angles come from the
//  measured geometry below, not from the model.
//
//  Pure Foundation, no UI, so it can be unit-tested on its own.
//

import Foundation

nonisolated enum ThambiMolecules {

    struct Atom: Equatable, Sendable {
        var symbol: String
        var x: Double, y: Double, z: Double
    }

    struct Bond: Equatable, Sendable {
        var first: Int, second: Int
        /// 1, 2 or 3. Benzene's shared bonds are drawn single with its ring.
        var order = 1
    }

    struct Molecule: Equatable, Sendable {
        var id: String
        var title: String
        var atoms: [Atom]
        var bonds: [Bond]
    }

    // MARK: Geometry

    private static func onSphere(_ length: Double, polar: Double, around: Double) -> (Double, Double, Double) {
        let p = polar * .pi / 180, a = around * .pi / 180
        return (length * sin(p) * cos(a), length * cos(p), length * sin(p) * sin(a))
    }

    /// A centre with the same atom `count` times around it, at the given directions.
    private static func around(_ center: String, _ outer: String, length: Double, directions: [(polar: Double, around: Double)], order: Int = 1) -> (atoms: [Atom], bonds: [Bond]) {
        var atoms = [Atom(symbol: center, x: 0, y: 0, z: 0)]
        var bonds: [Bond] = []
        for direction in directions {
            let place = onSphere(length, polar: direction.polar, around: direction.around)
            atoms.append(Atom(symbol: outer, x: place.0, y: place.1, z: place.2))
            bonds.append(Bond(first: 0, second: atoms.count - 1, order: order))
        }
        return (atoms, bonds)
    }

    private static func bent(_ center: String, _ outer: String, length: Double, angle: Double, order: Int = 1) -> (atoms: [Atom], bonds: [Bond]) {
        around(center, outer, length: length, directions: [(180 - angle / 2, 0), (180 - angle / 2, 180)], order: order)
    }

    /// Three legs at `angle` to each other (ammonia); 120 is flat.
    private static func pyramid(_ center: String, _ outer: String, length: Double, angle: Double) -> (atoms: [Atom], bonds: [Bond]) {
        // The tilt from the axis that gives that angle between neighbours 120° apart.
        let tilt = asin(min(1, (2.0 * (1 - cos(angle * .pi / 180)) / 3).squareRoot())) * 180 / .pi
        return around(center, outer, length: length, directions: [(180 - tilt, 90), (180 - tilt, 210), (180 - tilt, 330)])
    }

    private static let tetrahedron: [(polar: Double, around: Double)] = [(0, 0), (109.4712, 90), (109.4712, 210), (109.4712, 330)]

    private static func ring(_ symbol: String, count: Int, radius: Double, y: Double = 0) -> [Atom] {
        (0..<count).map { index in
            let angle = Double(index) * 2 * .pi / Double(count)
            return Atom(symbol: symbol, x: radius * cos(angle), y: y, z: radius * sin(angle))
        }
    }

    // MARK: Molecules (lengths in ångström)

    static let molecules: [Molecule] = {
        func make(_ id: String, _ title: String, _ shape: (atoms: [Atom], bonds: [Bond])) -> Molecule {
            Molecule(id: id, title: title, atoms: shape.atoms, bonds: shape.bonds)
        }
        func line(_ symbols: [String], _ places: [Double], _ orders: [Int]) -> (atoms: [Atom], bonds: [Bond]) {
            (zip(symbols, places).map { Atom(symbol: $0, x: $1, y: 0, z: 0) }, orders.enumerated().map { Bond(first: $0.offset, second: $0.offset + 1, order: $0.element) })
        }
        // Ethene: flat, H–C–H 117°.
        let hy = 1.09 * sin(58.5 * Double.pi / 180), hx = 0.67 + 1.09 * cos(58.5 * Double.pi / 180)
        let ethene: (atoms: [Atom], bonds: [Bond]) = (
            [Atom(symbol: "C", x: -0.67, y: 0, z: 0), Atom(symbol: "C", x: 0.67, y: 0, z: 0),
             Atom(symbol: "H", x: -hx, y: 0, z: hy), Atom(symbol: "H", x: -hx, y: 0, z: -hy), Atom(symbol: "H", x: hx, y: 0, z: hy), Atom(symbol: "H", x: hx, y: 0, z: -hy)],
            [Bond(first: 0, second: 1, order: 2), Bond(first: 0, second: 2), Bond(first: 0, second: 3), Bond(first: 1, second: 4), Bond(first: 1, second: 5)])
        // Ethane, staggered.
        var ethane: (atoms: [Atom], bonds: [Bond]) = ([Atom(symbol: "C", x: -0.77, y: 0, z: 0), Atom(symbol: "C", x: 0.77, y: 0, z: 0)], [Bond(first: 0, second: 1)])
        for (carbon, side, start) in [(0, -1.0, 0.0), (1, 1.0, 60.0)] {
            for step in 0..<3 {
                let angle = (start + Double(step) * 120) * .pi / 180
                let out = 1.09 * cos(70.5 * Double.pi / 180), across = 1.09 * sin(70.5 * Double.pi / 180)
                ethane.atoms.append(Atom(symbol: "H", x: side * (0.77 + out), y: across * cos(angle), z: across * sin(angle)))
                ethane.bonds.append(Bond(first: carbon, second: ethane.atoms.count - 1))
            }
        }
        // Benzene: every carbon bond the same length, shown as one ring.
        var benzene: (atoms: [Atom], bonds: [Bond]) = (ring("C", count: 6, radius: 1.39) + ring("H", count: 6, radius: 2.48), [])
        for index in 0..<6 {
            benzene.bonds.append(Bond(first: index, second: (index + 1) % 6))
            benzene.bonds.append(Bond(first: index, second: index + 6))
        }
        // Methanol and ethanoic acid are left out on purpose: small enough to ask for as shapes.
        return [
            make("h2", "Hydrogen, H₂", line(["H", "H"], [-0.37, 0.37], [1])),
            make("o2", "Oxygen, O₂", line(["O", "O"], [-0.6, 0.6], [2])),
            make("n2", "Nitrogen, N₂", line(["N", "N"], [-0.55, 0.55], [3])),
            make("hcl", "Hydrogen chloride, HCl", line(["H", "Cl"], [-0.64, 0.64], [1])),
            make("co2", "Carbon dioxide, CO₂ (linear, 180°)", line(["O", "C", "O"], [-1.16, 0, 1.16], [2, 2])),
            make("c2h2", "Ethyne, C₂H₂ (linear, 180°)", line(["H", "C", "C", "H"], [-1.66, -0.6, 0.6, 1.66], [1, 3, 1])),
            make("h2o", "Water, H₂O (bent, 104.5°)", bent("O", "H", length: 0.96, angle: 104.5)),
            make("h2s", "Hydrogen sulphide, H₂S (bent, 92°)", bent("S", "H", length: 1.34, angle: 92.1)),
            make("so2", "Sulphur dioxide, SO₂ (bent, 119°)", bent("S", "O", length: 1.43, angle: 119, order: 2)),
            make("o3", "Ozone, O₃ (bent, 117°)", bent("O", "O", length: 1.28, angle: 116.8)),
            make("bf3", "Boron trifluoride, BF₃ (flat, 120°)", around("B", "F", length: 1.31, directions: [(90, 90), (90, 210), (90, 330)])),
            make("so3", "Sulphur trioxide, SO₃ (flat, 120°)", around("S", "O", length: 1.42, directions: [(90, 90), (90, 210), (90, 330)], order: 2)),
            make("nh3", "Ammonia, NH₃ (pyramid, 107°)", pyramid("N", "H", length: 1.01, angle: 106.7)),
            make("ch4", "Methane, CH₄ (tetrahedron, 109.5°)", around("C", "H", length: 1.09, directions: tetrahedron)),
            make("ccl4", "Carbon tetrachloride, CCl₄ (tetrahedron, 109.5°)", around("C", "Cl", length: 1.77, directions: tetrahedron)),
            make("sih4", "Silane, SiH₄ (tetrahedron, 109.5°)", around("Si", "H", length: 1.48, directions: tetrahedron)),
            make("pcl5", "Phosphorus pentachloride, PCl₅ (trigonal bipyramid)", around("P", "Cl", length: 2.06, directions: [(0, 0), (180, 0), (90, 90), (90, 210), (90, 330)])),
            make("sf6", "Sulphur hexafluoride, SF₆ (octahedron, 90°)", around("S", "F", length: 1.56, directions: [(0, 0), (180, 0), (90, 0), (90, 90), (90, 180), (90, 270)])),
            make("c2h4", "Ethene, C₂H₄ (flat)", ethene),
            make("c2h6", "Ethane, C₂H₆ (staggered)", ethane),
            make("c6h6", "Benzene, C₆H₆ (flat ring, shared electrons)", benzene)
        ]
    }()

    private static let aliases: [String: String] = [
        "water": "h2o", "methane": "ch4", "ammonia": "nh3", "carbon dioxide": "co2", "ethane": "c2h6", "ethene": "c2h4", "ethylene": "c2h4",
        "ethyne": "c2h2", "acetylene": "c2h2", "benzene": "c6h6", "ozone": "o3", "oxygen": "o2", "nitrogen": "n2", "hydrogen": "h2",
        "boron trifluoride": "bf3", "sulphur dioxide": "so2", "sulfur dioxide": "so2", "sulphur hexafluoride": "sf6", "sulfur hexafluoride": "sf6",
        "hydrogen chloride": "hcl", "carbon tetrachloride": "ccl4", "silane": "sih4", "phosphorus pentachloride": "pcl5", "hydrogen sulphide": "h2s", "hydrogen sulfide": "h2s"
    ]

    static func molecule(named name: String) -> Molecule? {
        let wanted = plain(name)
        let id = aliases[wanted] ?? wanted.replacingOccurrences(of: " ", with: "")
        return molecules.first { $0.id == id }
    }

    private static func plain(_ name: String) -> String {
        var text = name.lowercased().trimmingCharacters(in: CharacterSet(charactersIn: " \"'."))
        for (index, digit) in "₀₁₂₃₄₅₆₇₈₉".enumerated() { text = text.replacingOccurrences(of: String(digit), with: "\(index)") }
        return text.replacingOccurrences(of: #"\s+(molecule|crystal|lattice|structure|unit cell)$"#, with: "", options: .regularExpression)
    }

    // MARK: Lattices (one unit cell, edge 2)

    struct Lattice: Equatable, Sendable {
        var id: String
        var title: String
        var atoms: [Atom]
        var bonds: [Bond]
        /// Draw the cube around it.
        var showsCell = true
    }

    private static let corners: [(Double, Double, Double)] = [-1.0, 1].flatMap { x in [-1.0, 1].flatMap { y in [-1.0, 1].map { z in (x, y, z) } } }
    private static let faces: [(Double, Double, Double)] = [(1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1)]

    private static func atoms(_ symbol: String, _ places: [(Double, Double, Double)]) -> [Atom] { places.map { Atom(symbol: symbol, x: $0.0, y: $0.1, z: $0.2) } }

    /// Sticks between every pair at the shortest distance, wanted between these two kinds.
    private static func nearest(_ atoms: [Atom], _ first: String? = nil, _ second: String? = nil) -> [Bond] {
        func distance(_ a: Atom, _ b: Atom) -> Double { ((a.x - b.x) * (a.x - b.x) + (a.y - b.y) * (a.y - b.y) + (a.z - b.z) * (a.z - b.z)).squareRoot() }
        var pairs: [(Int, Int, Double)] = []
        for i in atoms.indices { for j in atoms.indices where j > i {
            if let first, let second, Set([atoms[i].symbol, atoms[j].symbol]) != Set([first, second]) { continue }
            pairs.append((i, j, distance(atoms[i], atoms[j])))
        } }
        guard let shortest = pairs.map(\.2).min() else { return [] }
        return pairs.filter { $0.2 < shortest * 1.02 }.map { Bond(first: $0.0, second: $0.1) }
    }

    static let lattices: [Lattice] = {
        let fcc = atoms("Cu", corners + faces)
        let inner = [(-0.5, -0.5, -0.5), (0.5, 0.5, -0.5), (0.5, -0.5, 0.5), (-0.5, 0.5, 0.5)]
        let diamond = atoms("C", corners + faces + inner)
        let grid: [(Double, Double, Double)] = [-1.0, 0, 1].flatMap { x in [-1.0, 0, 1].flatMap { y in [-1.0, 0, 1].map { z in (x, y, z) } } }
        let salt = grid.map { place -> Atom in
            let isSodium = Int(place.0 + place.1 + place.2 + 30) % 2 == 1
            return Atom(symbol: isSodium ? "Na" : "Cl", x: place.0, y: place.1, z: place.2)
        }
        let caesium = atoms("Cl", corners) + atoms("Cs", [(0, 0, 0)])
        // Hexagonal close packing: two hexagons with three atoms between.
        let hexagon = ring("Mg", count: 6, radius: 1)
        let height = 0.8165
        let hcp = hexagon.map { Atom(symbol: "Mg", x: $0.x, y: -height, z: $0.z) } + [Atom(symbol: "Mg", x: 0, y: -height, z: 0)]
            + hexagon.map { Atom(symbol: "Mg", x: $0.x, y: height, z: $0.z) } + [Atom(symbol: "Mg", x: 0, y: height, z: 0)]
            + (0..<3).map { index in
                let angle = (30 + Double(index) * 120) * Double.pi / 180
                return Atom(symbol: "Mg", x: 0.57735 * cos(angle), y: 0, z: 0.57735 * sin(angle))
            }
        let iron = atoms("Fe", corners + [(0, 0, 0)])
        return [
            Lattice(id: "sc", title: "Simple cubic unit cell", atoms: atoms("Po", corners), bonds: []),
            Lattice(id: "bcc", title: "Body-centred cubic unit cell", atoms: iron, bonds: nearest(iron)),
            Lattice(id: "fcc", title: "Face-centred cubic unit cell", atoms: fcc, bonds: []),
            Lattice(id: "hcp", title: "Hexagonal close packing", atoms: hcp, bonds: nearest(hcp), showsCell: false),
            Lattice(id: "diamond", title: "Diamond unit cell", atoms: diamond, bonds: nearest(diamond)),
            Lattice(id: "nacl", title: "Sodium chloride (rock salt)", atoms: salt, bonds: nearest(salt, "Na", "Cl"), showsCell: false),
            Lattice(id: "cscl", title: "Caesium chloride", atoms: caesium, bonds: nearest(caesium, "Cs", "Cl"))
        ]
    }()

    private static let latticeAliases: [String: String] = [
        "simple cubic": "sc", "primitive": "sc", "body-centred cubic": "bcc", "body-centered cubic": "bcc", "body centred cubic": "bcc", "body centered cubic": "bcc",
        "face-centred cubic": "fcc", "face-centered cubic": "fcc", "face centred cubic": "fcc", "face centered cubic": "fcc", "ccp": "fcc",
        "hexagonal": "hcp", "hexagonal close packed": "hcp", "hexagonal close packing": "hcp", "salt": "nacl", "rock salt": "nacl", "rock-salt": "nacl",
        "sodium chloride": "nacl", "caesium chloride": "cscl", "cesium chloride": "cscl"
    ]

    static func lattice(named name: String) -> Lattice? {
        let wanted = plain(name)
        return lattices.first { $0.id == (latticeAliases[wanted] ?? wanted) }
    }

    // MARK: As shapes

    private static func color(_ symbol: String) -> ThambiDrawing.SceneColor {
        switch symbol {
        case "H": return .white
        case "O", "Br", "Cs": return .red
        case "N", "Na": return .blue
        case "Cl", "F": return .green
        case "S", "P", "Cu": return .amber
        case "B", "Si", "Mg", "Po": return .teal
        default: return .grey
        }
    }

    private static func radius(_ symbol: String) -> Double {
        switch symbol {
        case "H": return 0.22
        case "C", "N", "O", "F", "B": return 0.32
        default: return 0.4
        }
    }

    /// The shapes of a molecule, scaled to fill a picture. The first atom of each element is named.
    static func items(for molecule: Molecule) -> [ThambiDrawing.SceneItem] {
        let reach = molecule.atoms.map { ($0.x * $0.x + $0.y * $0.y + $0.z * $0.z).squareRoot() }.max() ?? 1
        let scale = min(1.9, max(0.9, 2.2 / max(reach, 0.1)))
        func place(_ atom: Atom) -> ThambiDrawing.Vector3 { .init(x: atom.x * scale, y: atom.y * scale, z: atom.z * scale) }
        var items: [ThambiDrawing.SceneItem] = []
        for bond in molecule.bonds {
            let from = place(molecule.atoms[bond.first]), to = place(molecule.atoms[bond.second])
            for shift in shifts(from, to, order: bond.order) {
                items.append(.stick(from: .init(x: from.x + shift.x, y: from.y + shift.y, z: from.z + shift.z),
                                    to: .init(x: to.x + shift.x, y: to.y + shift.y, z: to.z + shift.z), radius: bond.order == 1 ? 0.07 : 0.05, color: .grey, label: ""))
            }
        }
        var named = Set<String>()
        for atom in molecule.atoms {
            items.append(.sphere(center: place(atom), radius: radius(atom.symbol), color: color(atom.symbol), label: named.insert(atom.symbol).inserted ? atom.symbol : ""))
        }
        if molecule.id == "c6h6" { items.append(.ring(center: .zero, radius: 0.85 * scale, color: .amber, label: "")) }
        return items
    }

    /// Side steps for the sticks of a double or triple bond.
    private static func shifts(_ from: ThambiDrawing.Vector3, _ to: ThambiDrawing.Vector3, order: Int) -> [ThambiDrawing.Vector3] {
        guard order > 1 else { return [.zero] }
        let d = (x: to.x - from.x, y: to.y - from.y, z: to.z - from.z)
        // Any direction across the bond.
        let up: (x: Double, y: Double, z: Double) = abs(d.y) > abs(d.x) + abs(d.z) ? (1, 0, 0) : (0, 1, 0)
        var across = (x: d.y * up.z - d.z * up.y, y: d.z * up.x - d.x * up.z, z: d.x * up.y - d.y * up.x)
        let length = max((across.x * across.x + across.y * across.y + across.z * across.z).squareRoot(), 0.0001)
        across = (across.x / length, across.y / length, across.z / length)
        return (order == 2 ? [-0.09, 0.09] : [-0.13, 0, 0.13]).map { .init(x: across.x * $0, y: across.y * $0, z: across.z * $0) }
    }

    static func items(for lattice: Lattice) -> [ThambiDrawing.SceneItem] {
        let scale = 1.5
        func place(_ atom: Atom) -> ThambiDrawing.Vector3 { .init(x: atom.x * scale, y: atom.y * scale, z: atom.z * scale) }
        var items: [ThambiDrawing.SceneItem] = []
        if lattice.showsCell {
            for (index, a) in corners.enumerated() { for b in corners.dropFirst(index + 1) where (a.0 == b.0 ? 0 : 1) + (a.1 == b.1 ? 0 : 1) + (a.2 == b.2 ? 0 : 1) == 1 {
                items.append(.stick(from: .init(x: a.0 * scale, y: a.1 * scale, z: a.2 * scale), to: .init(x: b.0 * scale, y: b.1 * scale, z: b.2 * scale), radius: 0.02, color: .grey, label: ""))
            } }
        }
        for bond in lattice.bonds {
            items.append(.stick(from: place(lattice.atoms[bond.first]), to: place(lattice.atoms[bond.second]), radius: 0.035, color: .white, label: ""))
        }
        let hasOneKind = Set(lattice.atoms.map(\.symbol)).count == 1
        // The last of each kind sits at the front corner, where its name can be read.
        let lastOfKind = Dictionary(lattice.atoms.enumerated().map { ($0.element.symbol, $0.offset) }, uniquingKeysWith: max)
        for (index, atom) in lattice.atoms.enumerated() {
            // One kind of atom stands for any metal, so it is not named.
            let label = !hasOneKind && lastOfKind[atom.symbol] == index ? atom.symbol : ""
            items.append(.sphere(center: place(atom), radius: ["Cl": 0.36, "Na": 0.24, "Cs": 0.4][atom.symbol] ?? 0.28, color: color(atom.symbol), label: label))
        }
        return items
    }
}
