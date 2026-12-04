import SwiftUI

/// One readable hero motif per holiday, composed in the full canvas rather than
/// scattered as tiny dots on branch tips. The same artwork works for all stages.
extension KkReadingTreeCanvas {
    func drawFestivalScenes(in context: inout GraphicsContext, rect: CGRect, palette: TreePalette) {
        guard profile.atmosphere.enabled else { return }
        for festival in profile.atmosphere.festivals {
            guard let scene = KkTreeFestivalScene.forFestival(festival) else { continue }
            var layer = context
            layer.translateBy(x: rect.minX, y: rect.minY)
            layer.scaleBy(x: rect.width / 134, y: rect.height / 129)
            switch scene.motif {
            case .fireworks:
                festivalFirework(in: &layer, center: CGPoint(x: 29, y: 15), radius: 10, palette: palette)
                festivalFirework(in: &layer, center: CGPoint(x: 65, y: 13), radius: 7, palette: palette)
                festivalRibbon(in: &layer, from: CGPoint(x: 30, y: 27), to: CGPoint(x: 23, y: 39), palette: palette)
            case .pairedLanterns:
                festivalLantern(in: &layer, top: CGPoint(x: 24, y: 40), width: 13, height: 18, tassel: 10, palette: palette)
                festivalLantern(in: &layer, top: CGPoint(x: 105, y: 43), width: 12, height: 17, tassel: 9, palette: palette)
                festivalRibbon(in: &layer, from: CGPoint(x: 17, y: 39), to: CGPoint(x: 11, y: 57), palette: palette)
                festivalRibbon(in: &layer, from: CGPoint(x: 112, y: 43), to: CGPoint(x: 121, y: 60), palette: palette)
            case .heartGarland:
                festivalHeart(in: &layer, center: CGPoint(x: 64, y: 38), radius: 8, palette: palette)
                let hearts: [(CGFloat, CGFloat)] = [(29, 58), (95, 58)]
                for (x, y) in hearts {
                    festivalCord(in: &layer, from: CGPoint(x: x, y: y - 13), to: CGPoint(x: x, y: y - 5), palette: palette)
                    festivalHeart(in: &layer, center: CGPoint(x: x, y: y), radius: 5, palette: palette)
                }
            case .lanternFestoon:
                var rope = Path()
                rope.move(to: CGPoint(x: 19, y: 35))
                rope.addQuadCurve(to: CGPoint(x: 112, y: 35), control: CGPoint(x: 65, y: 50))
                layer.stroke(rope, with: .color(palette.festiveGold), lineWidth: 1)
                for index in 0..<5 {
                    let x = 24 + CGFloat(index) * 20
                    let y: CGFloat = index == 2 ? 43 : (index == 0 || index == 4 ? 37 : 41)
                    festivalLantern(in: &layer, top: CGPoint(x: x, y: y), width: index == 2 ? 11 : 9,
                                    height: index == 2 ? 12 : 10, tassel: 5, round: true, palette: palette)
                }
            case .weepingWillow:
                for (index, x) in [CGFloat(20), 32, 45].enumerated() {
                    let top = CGPoint(x: x, y: 40 + CGFloat(index) * 3)
                    let end = CGPoint(x: x - 2, y: 87 - CGFloat(index) * 5)
                    var shoot = Path()
                    shoot.move(to: top)
                    shoot.addQuadCurve(to: end, control: CGPoint(x: x + 5, y: end.y - 8))
                    layer.stroke(shoot, with: .color(palette.leafDark), lineWidth: 1)
                    for leaf in 0..<5 {
                        drawLeaf(in: &layer, origin: CGPoint(x: x + 1, y: top.y + 8 + CGFloat(leaf) * 7),
                                 angle: 1.8, length: 8, width: 1.5, fill: palette.leafMid, vein: nil)
                    }
                }
                for index in 0..<7 {
                    let x = 13 + CGFloat(index) * 13
                    festivalCord(in: &layer, from: CGPoint(x: x, y: 14 + CGFloat(index % 2) * 8),
                                 to: CGPoint(x: x - 3, y: 25 + CGFloat(index % 2) * 8), palette: palette)
                }
            case .plantedSapling:
                festivalSapling(in: &layer, base: CGPoint(x: 25, y: 112), palette: palette)
                festivalSpade(in: &layer, center: CGPoint(x: 106, y: 102), palette: palette)
            case .wheatSheaf:
                festivalWheat(in: &layer, base: CGPoint(x: 26, y: 112), height: 29, palette: palette)
                festivalBow(in: &layer, center: CGPoint(x: 26, y: 103), radius: 6, palette: palette)
            case .wrappedZongzi:
                festivalZongzi(in: &layer, top: CGPoint(x: 28, y: 45), width: 19, height: 23, palette: palette)
                festivalZongzi(in: &layer, top: CGPoint(x: 102, y: 63), width: 12, height: 15, palette: palette)
            case .starStreamers:
                festivalStar(in: &layer, center: CGPoint(x: 31, y: 22), radius: 12, points: 5, fill: palette.festiveBlue)
                for index in 0..<3 {
                    let y = 13 + CGFloat(index) * 7
                    var stripe = Path()
                    stripe.move(to: CGPoint(x: 46, y: y))
                    stripe.addQuadCurve(to: CGPoint(x: 80, y: y + 2), control: CGPoint(x: 62, y: y - 3))
                    layer.stroke(stripe, with: .color(index == 1 ? palette.snowAccent : palette.festiveRed),
                                 style: StrokeStyle(lineWidth: 3, lineCap: .round))
                }
            case .magpieBridge:
                var bridge = Path()
                bridge.move(to: CGPoint(x: 32, y: 30))
                bridge.addQuadCurve(to: CGPoint(x: 77, y: 30), control: CGPoint(x: 54, y: 8))
                layer.stroke(bridge, with: .color(palette.festiveGold), lineWidth: 1.5)
                festivalMagpie(in: &layer, center: CGPoint(x: 32, y: 29), facingRight: true, palette: palette)
                festivalMagpie(in: &layer, center: CGPoint(x: 77, y: 29), facingRight: false, palette: palette)
                festivalStar(in: &layer, center: CGPoint(x: 52, y: 11), radius: 3, points: 4, fill: palette.festiveGold)
            case .moonAndOsmanthus:
                // The independently drawn full moon is enlarged by drawCelestialBody.
                var branch = Path()
                branch.move(to: CGPoint(x: 89, y: 81))
                branch.addQuadCurve(to: CGPoint(x: 111, y: 53), control: CGPoint(x: 108, y: 76))
                layer.stroke(branch, with: .color(palette.trunk.opacity(0.8)), lineWidth: 1.2)
                for index in 0..<4 {
                    let center = CGPoint(x: 95 + CGFloat(index) * 4, y: 73 - CGFloat(index) * 5)
                    festivalChrysanthemum(in: &layer, center: center, radius: 2.6, petals: 4, palette: palette)
                }
                festivalRabbit(in: &layer, center: CGPoint(x: 101, y: 104), palette: palette)
            case .pennantGarland:
                var rope = Path()
                rope.move(to: CGPoint(x: 21, y: 33))
                rope.addQuadCurve(to: CGPoint(x: 107, y: 51), control: CGPoint(x: 61, y: 32))
                layer.stroke(rope, with: .color(palette.festiveGold), lineWidth: 1.1)
                for index in 0..<5 {
                    let top = CGPoint(x: 25 + CGFloat(index) * 18, y: 34 + CGFloat(index) * 4)
                    festivalPennant(in: &layer, top: top, width: 10, height: 13,
                                    fill: index % 2 == 0 ? palette.festiveRed : palette.festiveGold)
                }
            case .chrysanthemums:
                let flowers: [(CGFloat, CGFloat, CGFloat)] = [(26, 68, 6), (40, 79, 6.5), (24, 86, 5.5)]
                for (x, y, radius) in flowers {
                    festivalCord(in: &layer, from: CGPoint(x: x + 3, y: y + 10), to: CGPoint(x: x, y: y), palette: palette)
                    festivalChrysanthemum(in: &layer, center: CGPoint(x: x, y: y), radius: radius, petals: 12, palette: palette)
                }
            case .pumpkinAndBat:
                festivalPumpkin(in: &layer, center: CGPoint(x: 28, y: 103), palette: palette)
                festivalBat(in: &layer, center: CGPoint(x: 35, y: 24), palette: palette)
            case .harvestBasket:
                festivalBasket(in: &layer, center: CGPoint(x: 30, y: 105), palette: palette)
                festivalWheat(in: &layer, base: CGPoint(x: 107, y: 112), height: 20, palette: palette)
            case .starAndBaubles:
                festivalStar(in: &layer, center: CGPoint(x: 62, y: 31), radius: 8, points: 5, fill: palette.festiveGold)
                var garland = Path()
                garland.move(to: CGPoint(x: 31, y: 47))
                garland.addCurve(to: CGPoint(x: 95, y: 56), control1: CGPoint(x: 43, y: 61), control2: CGPoint(x: 75, y: 49))
                garland.addCurve(to: CGPoint(x: 37, y: 75), control1: CGPoint(x: 90, y: 71), control2: CGPoint(x: 63, y: 73))
                layer.stroke(garland, with: .color(palette.festiveGold), lineWidth: 1.3)
                for (index, point) in [CGPoint(x: 35, y: 51), CGPoint(x: 59, y: 56), CGPoint(x: 90, y: 60),
                                       CGPoint(x: 73, y: 71), CGPoint(x: 41, y: 76)].enumerated() {
                    let radius: CGFloat = index % 2 == 0 ? 4 : 3.5
                    layer.fill(Path(ellipseIn: CGRect(x: point.x - radius, y: point.y - radius,
                                                     width: radius * 2, height: radius * 2)),
                               with: .color(index % 2 == 0 ? palette.festiveRed : palette.festiveBlue))
                }
            }
        }
    }
}
