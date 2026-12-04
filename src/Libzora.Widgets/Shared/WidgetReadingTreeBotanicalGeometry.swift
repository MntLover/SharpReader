import CoreGraphics
import Foundation

/// Flower/fruit radii and spacing share the tree viewport's unit. Fixed
/// point-size floors make these accents disproportionately large in Small.
struct KkTreeDrawingMetrics: Equatable {
    let unit: CGFloat

    var blossomRadius: CGFloat { unit * 0.025 }
    var fruitRadius: CGFloat { unit * 0.030 }
    var sproutFruitRadius: CGFloat { unit * 0.028 }
    var accentSpacing: CGFloat { unit * 0.052 }
}

struct KkTreePetalGeometry: Equatable {
    let base: CGPoint
    let tip: CGPoint
    let control1: CGPoint
    let control2: CGPoint
}

/// Pure, translation-invariant botanical paths shared by the Canvas and tests.
enum KkTreeBotanicalGeometry {
    /// Conservative Bezier bounds include both controls, so the entire leaf
    /// stays inside the canvas without a flat clipped edge at a full summer crown.
    static func leafBounds(origin: CGPoint, angle: CGFloat, length: CGFloat, width: CGFloat) -> CGRect {
        let tip = CGPoint(x: origin.x + cos(angle) * length, y: origin.y + sin(angle) * length)
        let midpoint = CGPoint(x: (origin.x + tip.x) * 0.5, y: (origin.y + tip.y) * 0.5)
        let offset = CGVector(dx: -sin(angle) * width, dy: cos(angle) * width)
        let minX = min(min(origin.x, tip.x), midpoint.x - abs(offset.dx))
        let minY = min(min(origin.y, tip.y), midpoint.y - abs(offset.dy))
        let maxX = max(max(origin.x, tip.x), midpoint.x + abs(offset.dx))
        let maxY = max(max(origin.y, tip.y), midpoint.y + abs(offset.dy))
        return CGRect(x: minX, y: minY, width: maxX - minX, height: maxY - minY)
    }

    static func blossomPetals(center: CGPoint, radius: CGFloat, rotation: CGFloat) -> [KkTreePetalGeometry] {
        (0..<5).map { index in
            let angle = rotation + CGFloat(index) * (.pi * 2 / 5)
            let direction = CGVector(dx: cos(angle), dy: sin(angle))
            let base = CGPoint(
                x: center.x + direction.dx * radius * 0.14,
                y: center.y + direction.dy * radius * 0.14)
            let tip = CGPoint(
                x: center.x + direction.dx * radius * 1.15,
                y: center.y + direction.dy * radius * 1.15)
            // Averaging two absolute positions must use 0.5, not 0.55; the
            // latter pulls petals away from their center by 10% of its position.
            let midpoint = CGPoint(x: (base.x + tip.x) * 0.5, y: (base.y + tip.y) * 0.5)
            let halfWidth = radius * 0.54
            let offset = CGVector(dx: -direction.dy * halfWidth, dy: direction.dx * halfWidth)
            return KkTreePetalGeometry(
                base: base,
                tip: tip,
                control1: CGPoint(x: midpoint.x + offset.dx, y: midpoint.y + offset.dy),
                control2: CGPoint(x: midpoint.x - offset.dx, y: midpoint.y - offset.dy))
        }
    }
}
