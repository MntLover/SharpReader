import UIKit

/// Immutable GPU-backed snapshots. Widget entries can move the outgoing page
/// immediately, then reveal the destination only after its real first frame.
@MainActor
final class NativePageSlideTransition {
    let id = UUID()
    private weak var window: UIWindow?
    private let overlay: UIView
    private let oldPage: UIView
    private let loading = UIActivityIndicatorView(style: .medium)
    private var animator: UIViewPropertyAnimator?
    private var outgoingAnimator: UIViewPropertyAnimator?
    private var continuation: CheckedContinuation<Void, Never>?
    private var outgoingContinuation: CheckedContinuation<Void, Never>?
    private var outgoingStarted = false
    private var outgoingCompleted = false
    private var showingDestination = false
    private var finished = false

    init?(window: UIWindow?, oldPageView: UIView?, paper: UIColor) {
        guard let window, window.bounds.width > 10, window.bounds.height > 10 else { return nil }
        self.window = window
        overlay = UIView(frame: window.bounds)
        overlay.backgroundColor = paper
        overlay.autoresizingMask = [.flexibleWidth, .flexibleHeight]
        overlay.isAccessibilityElement = false
        overlay.accessibilityElementsHidden = true
        overlay.layer.zPosition = 10_001
        loading.hidesWhenStopped = true
        loading.center = CGPoint(x: overlay.bounds.midX, y: overlay.bounds.midY)
        loading.autoresizingMask = [.flexibleLeftMargin, .flexibleRightMargin, .flexibleTopMargin, .flexibleBottomMargin]
        overlay.addSubview(loading)
        let page = oldPageView ?? UIView(frame: overlay.bounds)
        page.frame = overlay.bounds
        page.autoresizingMask = [.flexibleWidth, .flexibleHeight]
        overlay.addSubview(page)
        oldPage = page
        window.addSubview(overlay)
    }

    convenience init?(window: UIWindow?, snapshot: UIImage?, paper: UIColor) {
        let imageView = UIImageView()
        imageView.image = snapshot
        imageView.backgroundColor = paper
        imageView.contentMode = .scaleToFill
        self.init(window: window, oldPageView: imageView, paper: paper)
    }

    /// Starts without awaiting destination data, saves, parsing or typesetting.
    func beginOutgoingSlide(duration: Double) {
        guard !finished, !outgoingStarted else { return }
        outgoingStarted = true
        if !UIView.areAnimationsEnabled { UIView.setAnimationsEnabled(true) }
        let animator = UIViewPropertyAnimator(duration: duration, curve: .easeOut) {
            self.oldPage.transform = CGAffineTransform(translationX: -self.overlay.bounds.width, y: 0)
        }
        outgoingAnimator = animator
        animator.addCompletion { [weak self] _ in self?.completeOutgoing() }
        animator.startAnimation()
        DispatchQueue.main.asyncAfter(deadline: .now() + duration + 0.04) { [weak self] in
            self?.completeOutgoing()
        }
        // This is a loading barrier, not an indefinitely retained hit-test
        // overlay if the scene or backend disappears before a destination.
        DispatchQueue.main.asyncAfter(deadline: .now() + 12) { [weak self] in
            guard let self, !self.showingDestination else { return }
            self.finish()
        }
    }

    private func completeOutgoing() {
        guard !finished, !outgoingCompleted else { return }
        outgoingCompleted = true
        if outgoingAnimator?.state == .active { outgoingAnimator?.stopAnimation(true) }
        outgoingAnimator = nil
        oldPage.transform = CGAffineTransform(translationX: -overlay.bounds.width, y: 0)
        if !showingDestination { loading.startAnimating() }
        let completion = outgoingContinuation
        outgoingContinuation = nil
        completion?.resume()
    }

    private func waitForOutgoing() async {
        guard outgoingStarted, !outgoingCompleted, !finished else { return }
        await withTaskCancellationHandler(operation: {
            await withCheckedContinuation { completion in
                guard !Task.isCancelled, !finished, !outgoingCompleted else { completion.resume(); return }
                outgoingContinuation = completion
            }
        }, onCancel: { Task { @MainActor in self.finish() } })
    }

    func show(_ view: UIView?, snapshot preparedSnapshot: UIView? = nil,
              animation: NativeBookOpenAnimation, duration: Double, reverse: Bool = false) async {
        if outgoingStarted { await waitForOutgoing() }
        guard !Task.isCancelled, !finished, let view, view.bounds.width > 10, view.bounds.height > 10,
              let window, overlay.bounds.size == window.bounds.size else { finish(); return }
        showingDestination = true
        loading.stopAnimating()
        let newPage: UIView
        if let snapshot = preparedSnapshot ?? view.snapshotView(afterScreenUpdates: false) {
            newPage = snapshot
        } else {
            let format = UIGraphicsImageRendererFormat()
            format.scale = min(window.screen.scale, 2)
            let snapshot = UIGraphicsImageRenderer(bounds: view.bounds, format: format).image { _ in
                view.drawHierarchy(in: view.bounds, afterScreenUpdates: false)
            }
            let image = UIImageView(image: snapshot)
            image.contentMode = .scaleToFill
            newPage = image
        }
        newPage.frame = overlay.bounds
        newPage.autoresizingMask = [.flexibleWidth, .flexibleHeight]
        overlay.addSubview(newPage)
        let width = overlay.bounds.width
        let direction: CGFloat = reverse ? -1 : 1
        if animation == .slide { newPage.transform = CGAffineTransform(translationX: direction * width, y: 0) }
        if animation == .fade { newPage.alpha = 0 }
        guard animation.isPageAnimation else { finish(); return }
        await withTaskCancellationHandler(operation: {
            await withCheckedContinuation { continuation in
                guard !Task.isCancelled, !finished else { continuation.resume(); finish(); return }
                self.continuation = continuation
                if !UIView.areAnimationsEnabled { UIView.setAnimationsEnabled(true) }
                let animator = UIViewPropertyAnimator(duration: duration, curve: animation == .slide ? .easeOut : .easeInOut) {
                    newPage.transform = .identity
                    newPage.alpha = 1
                    if animation == .slide && !self.outgoingStarted {
                        self.oldPage.transform = CGAffineTransform(translationX: -direction * width, y: 0)
                    }
                }
                self.animator = animator
                animator.addCompletion { [weak self] _ in self?.finish() }
                animator.startAnimation()
                DispatchQueue.main.asyncAfter(deadline: .now() + duration + 0.08) { [weak self] in self?.finish() }
            }
        }, onCancel: { Task { @MainActor in self.finish() } })
    }

    func finish() {
        guard !finished else { return }
        finished = true
        if animator?.state == .active { animator?.stopAnimation(true) }
        if outgoingAnimator?.state == .active { outgoingAnimator?.stopAnimation(true) }
        animator = nil
        outgoingAnimator = nil
        loading.stopAnimating()
        overlay.removeFromSuperview()
        let completion = continuation
        let outgoing = outgoingContinuation
        continuation = nil
        outgoingContinuation = nil
        completion?.resume()
        outgoing?.resume()
    }
}
