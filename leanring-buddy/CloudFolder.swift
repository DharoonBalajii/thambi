//
//  CloudFolder.swift
//  leanring-buddy
//
//  Whether a cloud service copies the folder Thambi keeps its data in (CloudFolder.cs on Windows).
//  The usual folder, in Library, is not copied by anyone, so "What leaves this Mac" says something
//  only when the folder has been moved or linked into one that is. Only paths are looked at here,
//  so it can be tested on its own.
//

import Foundation

nonisolated enum CloudFolder {
    nonisolated struct Place: Equatable, Sendable {
        /// The service's name, as the student knows it.
        let service: String
        let folder: String
    }

    /// The service that copies what is in `path`, or nil. Both must be whole paths with links
    /// already followed. Folder names are compared whole ("OneDrive" is not "OneDrive notes") and
    /// without regard to capitals, as the disk does.
    static func service(copying path: String, places: [Place]) -> String? {
        let parts = folders(in: path)
        return places.first { place in
            let outer = folders(in: place.folder)
            return !outer.isEmpty && parts.starts(with: outer)
        }?.service
    }

    private static func folders(in path: String) -> [String] {
        path.split(separator: "/", omittingEmptySubsequences: true).map { $0.lowercased() }
    }

    /// The same for a Mac's own folders. `isKeptInICloud` is what macOS says about the folder
    /// itself: Desktop and Documents are in iCloud Drive only when the student chose that.
    static func service(copying path: String, home: String, isKeptInICloud: Bool) -> String? {
        var places = [Place(service: "iCloud Drive", folder: home + "/Library/Mobile Documents")]
        if isKeptInICloud { places += ["Desktop", "Documents"].map { Place(service: "iCloud Drive", folder: home + "/" + $0) } }
        // Other services keep one folder for each account in here ("OneDrive-Personal").
        let shared = folders(in: home + "/Library/CloudStorage")
        let parts = folders(in: path)
        if parts.count > shared.count, parts.starts(with: shared) {
            places.append(Place(service: serviceName(account: parts[shared.count]), folder: "/" + shared.joined(separator: "/")))
        }
        // Before macOS had one place for them, each service made its own folder at home.
        places += ["OneDrive", "Dropbox", "Google Drive"].map { Place(service: $0, folder: home + "/" + $0) }
        return service(copying: path, places: places)
    }

    /// The rest of the folder's name can be an email address, so it is never shown.
    private static func serviceName(account folder: String) -> String {
        switch folder.prefix(while: { $0 != "-" }) {
        case "onedrive": return "OneDrive"
        case "googledrive": return "Google Drive"
        case "dropbox": return "Dropbox"
        case "box": return "Box"
        default: return "a cloud service"
        }
    }

    static func warning(service: String) -> String {
        "Thambi's data folder is inside a folder that \(service) copies, so your notes and materials go there too. Move it out of that folder if you don't want that."
    }
}
