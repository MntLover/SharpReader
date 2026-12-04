import SwiftUI

/// Quiet atmosphere around the actual tree, never oversized standalone icons.
/// Buds, flowers, dew and frost belong to branch anchors in PhenologyOnTree.
extension KkReadingTreeCanvas {
    func drawSolarTermAtmosphere(
        in context: inout GraphicsContext, term: KkTreeSolarTerm, style: KkTreeSolarTermScene,
        rect: CGRect, groundY: CGFloat, unit: CGFloat, sun: KkSunPlacement, palette: TreePalette
    ) {
        var layer = context
        layer.opacity *= profile.atmosphere.festivals.isEmpty ? 1 : 0.55
        if style.rainCount > 0 {
            for index in 0..<style.rainCount {
                let x = rect.minX + rect.width * (0.15 + CGFloat(index) * 0.08)
                let y = rect.minY + rect.height * (0.12 + CGFloat(index % 2) * 0.05)
                var rain = Path()
                rain.move(to: CGPoint(x: x, y: y))
                rain.addLine(to: CGPoint(x: x - unit * 0.017, y: y + unit * 0.065))
                layer.stroke(rain, with: .color(palette.faintInk.opacity(0.75)),
                             style: StrokeStyle(lineWidth: unit * 0.005, lineCap: .round))
            }
            if term == .rainWater {
                let ellipse = CGRect(x: rect.midX - unit * 0.27, y: groundY + unit * 0.012,
                                     width: unit * 0.16, height: unit * 0.022)
                layer.stroke(Path(ellipseIn: ellipse), with: .color(palette.groundLine.opacity(0.6)), lineWidth: unit * 0.004)
            }
        }
        if style.breezeCount > 0 {
            for index in 0..<style.breezeCount {
                let origin = CGPoint(x: rect.minX + rect.width * 0.14,
                                     y: rect.minY + rect.height * (0.17 + CGFloat(index) * 0.05))
                var breeze = Path()
                breeze.move(to: origin)
                breeze.addQuadCurve(to: CGPoint(x: origin.x + unit * 0.17, y: origin.y - unit * 0.007),
                                    control: CGPoint(x: origin.x + unit * 0.1, y: origin.y + unit * 0.028))
                layer.stroke(breeze, with: .color(palette.faintInk.opacity(0.6)),
                             style: StrokeStyle(lineWidth: unit * 0.005, lineCap: .round))
            }
        }
        if style.grassCount > 0 {
            for index in 0..<style.grassCount {
                let side: CGFloat = index % 2 == 0 ? -1 : 1
                let x = rect.midX + side * unit * (0.20 + CGFloat(index / 2) * 0.036)
                let height = unit * (0.025 + CGFloat(index % 3) * 0.013)
                var grass = Path()
                grass.move(to: CGPoint(x: x, y: groundY))
                grass.addQuadCurve(to: CGPoint(x: x + side * height * 0.3, y: groundY - height),
                                   control: CGPoint(x: x, y: groundY - height * 0.7))
                layer.stroke(grass, with: .color(palette.leafMid.opacity(0.55)),
                             style: StrokeStyle(lineWidth: unit * 0.005, lineCap: .round))
            }
        }
        if style.wheatCount > 0 {
            for index in 0..<style.wheatCount {
                let side: CGFloat = index % 2 == 0 ? -1 : 1
                let x = rect.midX + side * unit * (0.23 + CGFloat(index / 2) * 0.035)
                let height = unit * (term == .grainInEar ? 0.09 : 0.075)
                var stalk = Path()
                stalk.move(to: CGPoint(x: x, y: groundY))
                stalk.addLine(to: CGPoint(x: x + side * unit * 0.015, y: groundY - height))
                layer.stroke(stalk, with: .color(palette.festiveGold.opacity(0.7)), lineWidth: unit * 0.0045)
                for grain in 0..<3 {
                    let point = CGPoint(x: x + side * unit * 0.012, y: groundY - height + CGFloat(grain) * unit * 0.016)
                    for leafSide in [CGFloat(-1), 1] {
                        drawLeaf(in: &layer, origin: point, angle: -.pi / 2 + leafSide * 0.7,
                                 length: unit * 0.02, width: unit * 0.006, fill: palette.festiveGold.opacity(0.8), vein: nil)
                    }
                }
            }
        }
        if style.fallingLeafCount > 0 {
            // Small fallen leaves read as part of the earth line, not a large
            // maple-leaf badge placed beside the tree.
            for index in 0..<style.fallingLeafCount {
                let x = rect.minX + rect.width * (0.23 + CGFloat(index) * 0.17)
                let point = CGPoint(x: x, y: groundY - unit * 0.012)
                drawLeaf(in: &layer, origin: point, angle: CGFloat(index % 2) * 0.4 - 0.15,
                         length: unit * 0.028, width: unit * 0.012,
                         fill: palette.ripeningAmber.opacity(0.65), vein: nil)
            }
        }
        if style.snowCount > 0 {
            var rng = KkSeededGenerator(seed: 0x536E6F7741746D)
            for _ in 0..<style.snowCount {
                let point = CGPoint(x: rect.minX + rect.width * (0.12 + CGFloat(rng.nextUnit()) * 0.72),
                                    y: rect.minY + rect.height * (0.16 + CGFloat(rng.nextUnit()) * 0.58))
                if hypot(point.x - sun.center.x, point.y - sun.center.y) < sun.clearanceRadius { continue }
                let radius = unit * 0.006
                let flake = Path(ellipseIn: CGRect(x: point.x - radius, y: point.y - radius,
                                                 width: radius * 2, height: radius * 2))
                layer.fill(flake, with: .color(palette.snowAccent))
                layer.stroke(flake, with: .color(palette.faintInk.opacity(0.35)), lineWidth: unit * 0.003)
            }
            var snowLine = Path()
            snowLine.move(to: CGPoint(x: rect.minX + rect.width * 0.18, y: groundY))
            snowLine.addQuadCurve(to: CGPoint(x: rect.maxX - rect.width * 0.18, y: groundY),
                                 control: CGPoint(x: rect.midX, y: groundY - unit * 0.012))
            layer.stroke(snowLine, with: .color(palette.snowAccent.opacity(0.9)),
                         style: StrokeStyle(lineWidth: unit * CGFloat(0.004 + profile.atmosphere.snowCover * 0.018), lineCap: .round))
        }
        if style.shadowLength > 0 {
            let shadow = CGRect(x: rect.midX - unit * 0.03, y: groundY + unit * 0.004,
                                width: unit * CGFloat(style.shadowLength), height: unit * 0.013)
            layer.fill(Path(ellipseIn: shadow), with: .color(palette.groundLine.opacity(0.25)))
        }
        if term == .awakeningOfInsects {
            let point = CGPoint(x: rect.minX + rect.width * 0.25, y: rect.minY + rect.height * 0.25)
            for side in [CGFloat(-1), 1] {
                drawLeaf(in: &layer, origin: point, angle: -.pi / 2 + side * 0.75,
                         length: unit * 0.034, width: unit * 0.014, fill: palette.blossom.opacity(0.8), vein: nil)
            }
        }
        if term == .minorHeat {
            for index in 0..<3 {
                let point = CGPoint(x: rect.minX + rect.width * (0.21 + CGFloat(index) * 0.3),
                                    y: groundY - unit * (0.12 + CGFloat(index % 2) * 0.04))
                let radius = unit * 0.007
                layer.fill(Path(ellipseIn: CGRect(x: point.x - radius, y: point.y - radius,
                                                 width: radius * 2, height: radius * 2)),
                           with: .color(palette.blossomStamen.opacity(0.75)))
            }
        }
        if term == .summerSolstice {
            for index in 0..<8 {
                let angle = CGFloat(index) * .pi / 4
                var ray = Path()
                ray.move(to: CGPoint(x: sun.center.x + cos(angle) * sun.coreRadius * 1.6,
                                     y: sun.center.y + sin(angle) * sun.coreRadius * 1.6))
                ray.addLine(to: CGPoint(x: sun.center.x + cos(angle) * sun.coreRadius * 2,
                                       y: sun.center.y + sin(angle) * sun.coreRadius * 2))
                layer.stroke(ray, with: .color(palette.celestialCore.opacity(0.8)),
                             style: StrokeStyle(lineWidth: unit * 0.006, lineCap: .round))
            }
        }
        if term == .winterSolstice {
            layer.fill(Path(KkTreeSkeleton.crescentMoonCGPath(center: sun.center, radius: sun.coreRadius * 1.18)),
                       with: .color(palette.celestialCore))
        }
    }
}
