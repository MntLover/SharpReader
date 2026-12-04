import SwiftUI

/// Calendar canopy details stay separate from reading-derived flowers and fruit.
extension KkReadingTreeCanvas {
    func drawPhenologyOnTree(
        in context: inout GraphicsContext, skeleton: KkTreeSkeleton,
        unit: CGFloat, sun: KkSunPlacement, palette: TreePalette
    ) {
        guard profile.atmosphere.enabled else { return }
        let phenology = profile.atmosphere.phenology
        let nodes = skeleton.canopyNodes.filter {
            !$0.isDrooping && $0.depth >= 2
                && hypot($0.point.x - sun.center.x, $0.point.y - sun.center.y) > sun.clearanceRadius
        }.sorted { $0.point.x < $1.point.x }
        let count = min(nodes.count, phenology.budCount + phenology.flowerCount)
        if count > 0 {
            for index in 0..<count {
                let slot = min(nodes.count - 1, Int((Double(index) + 0.5) * Double(nodes.count) / Double(count)))
                let node = nodes[slot]
                if index < phenology.budCount {
                    drawFlowerBud(in: &context, at: node.point, angle: node.angle,
                                  radius: unit * 0.020, maturity: 0.45, palette: palette)
                } else {
                    let bloomRadius = unit * (index % 2 == 0 ? 0.026 : 0.022)
                    drawBlossom(in: &context, at: node.point, radius: bloomRadius,
                                rotation: CGFloat(index) * 0.6, palette: palette, outline: palette.budTip.opacity(0.55))
                    // Bloom clusters grow from the same twig, never as detached
                    // flowers on the ground beside the tree.
                    if profile.atmosphere.solarTerm == .springEquinox || profile.atmosphere.solarTerm == .grainRain {
                        let companion = CGPoint(x: node.point.x + unit * 0.020,
                                                y: node.point.y + unit * 0.016)
                        drawBlossom(in: &context, at: companion, radius: bloomRadius * 0.68,
                                    rotation: 0.4 + CGFloat(index), palette: palette,
                                    outline: palette.budTip.opacity(0.45))
                    }
                }
            }
        }
        if phenology.frost > 0 || profile.atmosphere.snowCover > 0 {
            let cover = profile.atmosphere.snowCover
            let step = cover > 0.7 || phenology.frost > 0.6 ? 2 : 4
            for (index, branch) in skeleton.branches.enumerated()
                where index % step == 0 && branch.depth >= 1 && branch.depth <= 3 {
                var rim = Path()
                rim.move(to: CGPoint(x: branch.start.x, y: branch.start.y - unit * 0.005))
                rim.addQuadCurve(
                    to: CGPoint(x: branch.end.x, y: branch.end.y - unit * 0.005),
                    control: CGPoint(x: branch.control.x, y: branch.control.y - unit * 0.005))
                let thickness = unit * CGFloat(0.006 + phenology.frost * 0.008 + cover * 0.014)
                // Subtle edge makes white frost visible on the light paper too.
                context.stroke(rim, with: .color(palette.faintInk.opacity(0.45)),
                               style: StrokeStyle(lineWidth: thickness + unit * 0.005, lineCap: .round))
                context.stroke(rim, with: .color(palette.snowAccent.opacity(0.9)),
                               style: StrokeStyle(lineWidth: thickness, lineCap: .round))
            }
        }
        let dewCount = profile.atmosphere.solarTerm == .whiteDew ? 3
            : (profile.atmosphere.solarTerm == .coldDew ? 5 : 0)
        if dewCount > 0 && !nodes.isEmpty {
            for index in 0..<min(dewCount, nodes.count) {
                let node = nodes[(index * nodes.count / dewCount + nodes.count / 3) % nodes.count]
                drawTermDrop(in: &context, at: CGPoint(x: node.point.x, y: node.point.y + unit * 0.025),
                             radius: unit * 0.014, fill: palette.snowAccent, outline: palette.faintInk)
            }
        }
    }

    func drawSolarTermParticles(
        in context: inout GraphicsContext, term: KkTreeSolarTerm,
        rect: CGRect, groundY: CGFloat, unit: CGFloat, sun: KkSunPlacement, palette: TreePalette
    ) {
        drawSolarTermAtmosphere(in: &context, term: term, style: KkTreeSolarTermScene(term: term),
                                rect: rect, groundY: groundY, unit: unit, sun: sun, palette: palette)
    }

    func drawTermDrop(in context: inout GraphicsContext, at center: CGPoint,
                      radius: CGFloat, fill: Color, outline: Color) {
        var drop = Path()
        drop.move(to: CGPoint(x: center.x, y: center.y - radius * 1.5))
        drop.addQuadCurve(to: CGPoint(x: center.x, y: center.y + radius),
                          control: CGPoint(x: center.x + radius * 1.45, y: center.y + radius * 0.8))
        drop.addQuadCurve(to: CGPoint(x: center.x, y: center.y - radius * 1.5),
                          control: CGPoint(x: center.x - radius * 1.45, y: center.y + radius * 0.8))
        context.fill(drop, with: .color(fill.opacity(0.9)))
        context.stroke(drop, with: .color(outline.opacity(0.8)), lineWidth: max(0.1, radius * 0.18))
    }
}
