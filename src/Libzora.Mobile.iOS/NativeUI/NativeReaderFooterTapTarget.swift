import SwiftUI
import UIKit

/// A real tap target without merging the existing chapter/position AX labels.
internal struct NativeReaderFooterTapTarget: UIViewRepresentable {
    let action: () -> Void

    func makeUIView(context: Context) -> FooterButton {
        let button = FooterButton(type: .custom)
        button.backgroundColor = .clear
        button.isAccessibilityElement = false
        button.accessibilityElementsHidden = true
        button.addTarget(button, action: #selector(FooterButton.pressed), for: .touchUpInside)
        button.action = action
        return button
    }

    func updateUIView(_ button: FooterButton, context: Context) {
        button.action = action
    }

    internal final class FooterButton: UIButton {
        var action: (() -> Void)?
        @objc func pressed() { action?() }
    }
}
