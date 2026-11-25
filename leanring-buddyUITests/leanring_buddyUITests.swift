//
//  leanring_buddyUITests.swift
//  leanring-buddyUITests
//
//  Moves through the main window with the keyboard. Not part of the usual test run: macOS asks
//  for permission to control the Mac the first time. Run it from Xcode's Test navigator.
//

import XCTest

final class leanring_buddyUITests: XCTestCase {

    @MainActor
    func testEveryPageOpensFromTheKeyboard() throws {
        continueAfterFailure = false
        let app = XCUIApplication()
        // A library of its own, and no Keychain.
        app.launchArguments = ["-ThambiDebugLibraryDirectory", NSTemporaryDirectory() + "thambi-uitest"]
        app.launch()
        let window = app.windows.firstMatch
        XCTAssertTrue(window.waitForExistence(timeout: 10))
        for (number, title) in ["Today", "Ask", "Library", "Notes", "Practice", "Plan", "Skills", "Friends", "Admin"].enumerated() {
            app.typeKey("\(number + 1)", modifierFlags: .command)
            XCTAssertTrue(window.buttons[title].waitForExistence(timeout: 3), "\(title) is not in the sidebar")
            XCTAssertTrue(window.buttons[title].isSelected, "Command-\(number + 1) did not open \(title)")
        }
    }
}
