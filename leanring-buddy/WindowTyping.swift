//
//  WindowTyping.swift
//  leanring-buddy
//
//  Whether a window holds something typed that would be gone with its views: a study plan being
//  filled in, half a message to a friend, an answer in a quiz.
//

import AppKit

@MainActor
enum WindowTyping {
    static func isIn(_ view: NSView?) -> Bool {
        guard let view else { return false }
        if let field = view as? NSTextField, field.isEditable, !field.stringValue.isEmpty { return true }
        if let editor = view as? NSTextView, editor.isEditable, !editor.string.isEmpty { return true }
        return view.subviews.contains(where: isIn)
    }
}
