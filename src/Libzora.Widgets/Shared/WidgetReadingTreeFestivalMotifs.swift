import SwiftUI

/// Large, legible silhouettes in the canonical 134x129 illustration space.
extension KkReadingTreeCanvas {
    func festivalCord(in context: inout GraphicsContext, from start: CGPoint, to end: CGPoint, palette: TreePalette) {
        var path = Path()
        path.move(to: start)
        path.addLine(to: end)
        context.stroke(path, with: .color(palette.trunk.opacity(0.55)), style: StrokeStyle(lineWidth: 0.85, lineCap: .round))
    }

    func festivalStar(in context: inout GraphicsContext, center: CGPoint, radius: CGFloat, points: Int, fill: Color) {
        var path = Path()
        for index in 0..<(points * 2) {
            let angle = -.pi / 2 + CGFloat(index) * .pi / CGFloat(points)
            let distance = radius * (index % 2 == 0 ? 1 : 0.42)
            let point = CGPoint(x: center.x + cos(angle) * distance, y: center.y + sin(angle) * distance)
            if index == 0 { path.move(to: point) } else { path.addLine(to: point) }
        }
        path.closeSubpath()
        context.fill(path, with: .color(fill))
    }

    func festivalFirework(in context: inout GraphicsContext, center: CGPoint, radius: CGFloat, palette: TreePalette) {
        for index in 0..<10 {
            let angle = CGFloat(index) * .pi / 5
            let inner = CGPoint(x: center.x + cos(angle) * radius * 0.35, y: center.y + sin(angle) * radius * 0.35)
            let outer = CGPoint(x: center.x + cos(angle) * radius, y: center.y + sin(angle) * radius)
            var ray = Path()
            ray.move(to: inner)
            ray.addLine(to: outer)
            context.stroke(ray, with: .color(index % 2 == 0 ? palette.festiveGold : palette.festiveRed),
                           style: StrokeStyle(lineWidth: 1.3, lineCap: .round))
        }
        context.fill(Path(ellipseIn: CGRect(x: center.x - 1.5, y: center.y - 1.5, width: 3, height: 3)),
                     with: .color(palette.festiveGold))
    }

    func festivalRibbon(in context: inout GraphicsContext, from start: CGPoint, to end: CGPoint, palette: TreePalette) {
        var ribbon = Path()
        ribbon.move(to: start)
        ribbon.addCurve(to: end, control1: CGPoint(x: start.x - 6, y: start.y + 4),
                        control2: CGPoint(x: end.x + 5, y: end.y - 5))
        context.stroke(ribbon, with: .color(palette.festiveRed), style: StrokeStyle(lineWidth: 2, lineCap: .round))
    }

    func festivalLantern(in context: inout GraphicsContext, top: CGPoint, width: CGFloat, height: CGFloat,
                         tassel: CGFloat, round: Bool = false, palette: TreePalette) {
        festivalCord(in: &context, from: CGPoint(x: top.x, y: top.y - 4), to: top, palette: palette)
        let rect = CGRect(x: top.x - width / 2, y: top.y, width: width, height: height)
        let body = round ? Path(ellipseIn: rect) : Path(roundedRect: rect, cornerRadius: width * 0.42)
        context.fill(body, with: .color(palette.festiveRed))
        context.stroke(body, with: .color(palette.trunk.opacity(0.6)), lineWidth: 0.7)
        var ribs = Path()
        for side in [CGFloat(-1), 1] {
            ribs.move(to: CGPoint(x: top.x + side * width * 0.14, y: top.y + 1))
            ribs.addQuadCurve(to: CGPoint(x: top.x + side * width * 0.14, y: rect.maxY - 1),
                              control: CGPoint(x: top.x + side * width * 0.38, y: rect.midY))
        }
        context.stroke(ribs, with: .color(palette.festiveGold.opacity(0.8)), lineWidth: 0.65)
        for y in [top.y - 1, rect.maxY - 1] {
            context.fill(Path(CGRect(x: top.x - width * 0.26, y: y, width: width * 0.52, height: 2)),
                         with: .color(palette.festiveGold))
        }
        for side in [CGFloat(-1), 0, 1] {
            var thread = Path()
            thread.move(to: CGPoint(x: top.x, y: rect.maxY + 1))
            thread.addLine(to: CGPoint(x: top.x + side * 1.3, y: rect.maxY + tassel))
            context.stroke(thread, with: .color(palette.festiveGold), lineWidth: 0.8)
        }
    }

    func festivalHeart(in context: inout GraphicsContext, center: CGPoint, radius: CGFloat, palette: TreePalette) {
        var heart = Path()
        heart.move(to: CGPoint(x: center.x, y: center.y + radius))
        heart.addCurve(to: CGPoint(x: center.x, y: center.y - radius * 0.4),
                       control1: CGPoint(x: center.x - radius * 1.8, y: center.y - radius),
                       control2: CGPoint(x: center.x - radius * 0.5, y: center.y - radius * 1.4))
        heart.addCurve(to: CGPoint(x: center.x, y: center.y + radius),
                       control1: CGPoint(x: center.x + radius * 0.5, y: center.y - radius * 1.4),
                       control2: CGPoint(x: center.x + radius * 1.8, y: center.y - radius))
        context.fill(heart, with: .color(palette.festiveRed))
        context.stroke(heart, with: .color(palette.trunk.opacity(0.45)), lineWidth: 0.7)
    }

    func festivalBow(in context: inout GraphicsContext, center: CGPoint, radius: CGFloat, palette: TreePalette) {
        for side in [CGFloat(-1), 1] {
            var loop = Path()
            loop.move(to: center)
            loop.addLine(to: CGPoint(x: center.x + side * radius, y: center.y - radius * 0.5))
            loop.addQuadCurve(to: center, control: CGPoint(x: center.x + side * radius * 1.2, y: center.y + radius * 0.8))
            context.fill(loop, with: .color(palette.festiveRed))
            festivalRibbon(in: &context, from: center,
                           to: CGPoint(x: center.x + side * radius * 0.6, y: center.y + radius * 1.2), palette: palette)
        }
    }

    func festivalPennant(in context: inout GraphicsContext, top: CGPoint, width: CGFloat, height: CGFloat, fill: Color) {
        var flag = Path()
        flag.move(to: CGPoint(x: top.x - width / 2, y: top.y))
        flag.addLine(to: CGPoint(x: top.x + width / 2, y: top.y))
        flag.addLine(to: CGPoint(x: top.x, y: top.y + height))
        flag.closeSubpath()
        context.fill(flag, with: .color(fill))
    }

    func festivalZongzi(in context: inout GraphicsContext, top: CGPoint, width: CGFloat, height: CGFloat, palette: TreePalette) {
        festivalCord(in: &context, from: CGPoint(x: top.x, y: top.y - 6), to: top, palette: palette)
        var parcel = Path()
        parcel.move(to: top)
        parcel.addLine(to: CGPoint(x: top.x - width * 0.5, y: top.y + height * 0.75))
        parcel.addLine(to: CGPoint(x: top.x + width * 0.25, y: top.y + height))
        parcel.addLine(to: CGPoint(x: top.x + width * 0.5, y: top.y + height * 0.65))
        parcel.closeSubpath()
        context.fill(parcel, with: .color(palette.leafDark))
        context.stroke(parcel, with: .color(palette.trunk.opacity(0.7)), lineWidth: 0.8)
        var seam = Path()
        seam.move(to: top)
        seam.addLine(to: CGPoint(x: top.x + width * 0.25, y: top.y + height))
        context.stroke(seam, with: .color(palette.leafLight), lineWidth: 1)
        for ratio in [CGFloat(0.42), 0.65] {
            var binding = Path()
            binding.move(to: CGPoint(x: top.x - width * ratio * 0.65, y: top.y + height * ratio))
            binding.addQuadCurve(to: CGPoint(x: top.x + width * ratio * 0.65, y: top.y + height * ratio),
                                 control: CGPoint(x: top.x, y: top.y + height * ratio + 3))
            context.stroke(binding, with: .color(palette.festiveGold), lineWidth: 1.4)
        }
    }

    func festivalChrysanthemum(in context: inout GraphicsContext, center: CGPoint, radius: CGFloat,
                               petals: Int, palette: TreePalette) {
        for index in 0..<petals {
            let angle = CGFloat(index) * .pi * 2 / CGFloat(petals)
            drawLeaf(in: &context, origin: center, angle: angle, length: radius,
                     width: radius * (petals > 6 ? 0.22 : 0.45), fill: palette.festiveGold, vein: nil)
        }
        context.fill(Path(ellipseIn: CGRect(x: center.x - radius * 0.2, y: center.y - radius * 0.2,
                                           width: radius * 0.4, height: radius * 0.4)), with: .color(palette.fruitBorder))
    }

    func festivalSapling(in context: inout GraphicsContext, base: CGPoint, palette: TreePalette) {
        var stem = Path()
        stem.move(to: base)
        stem.addQuadCurve(to: CGPoint(x: base.x + 1, y: base.y - 26), control: CGPoint(x: base.x - 3, y: base.y - 16))
        context.stroke(stem, with: .color(palette.trunk), style: StrokeStyle(lineWidth: 1.5, lineCap: .round))
        for (index, y) in [CGFloat(10), 17, 23].enumerated() {
            drawLeaf(in: &context, origin: CGPoint(x: base.x, y: base.y - y), angle: index % 2 == 0 ? -2.5 : -0.7,
                     length: 10, width: 4, fill: palette.leafMid, vein: nil)
        }
        var mound = Path()
        mound.move(to: CGPoint(x: base.x - 11, y: base.y))
        mound.addQuadCurve(to: CGPoint(x: base.x + 11, y: base.y), control: CGPoint(x: base.x, y: base.y - 4))
        context.stroke(mound, with: .color(palette.groundLine), lineWidth: 1.1)
    }

    func festivalSpade(in context: inout GraphicsContext, center: CGPoint, palette: TreePalette) {
        let handle = CGRect(x: center.x - 3, y: center.y - 14, width: 6, height: 5)
        context.stroke(Path(roundedRect: handle, cornerRadius: 2), with: .color(palette.trunk), lineWidth: 1.2)
        festivalCord(in: &context, from: CGPoint(x: center.x, y: center.y - 9),
                     to: CGPoint(x: center.x, y: center.y), palette: palette)
        var blade = Path()
        blade.move(to: CGPoint(x: center.x - 4, y: center.y))
        blade.addLine(to: CGPoint(x: center.x + 4, y: center.y))
        blade.addQuadCurve(to: CGPoint(x: center.x - 4, y: center.y), control: CGPoint(x: center.x, y: center.y + 15))
        context.fill(blade, with: .color(palette.trunk.opacity(0.75)))
    }

    func festivalWheat(in context: inout GraphicsContext, base: CGPoint, height: CGFloat, palette: TreePalette) {
        for index in -2...2 {
            let tip = CGPoint(x: base.x + CGFloat(index) * 4, y: base.y - height + CGFloat(abs(index)) * 3)
            var stem = Path()
            stem.move(to: base)
            stem.addLine(to: tip)
            context.stroke(stem, with: .color(palette.festiveGold), lineWidth: 0.9)
            for grain in 0..<4 {
                let origin = CGPoint(x: tip.x - CGFloat(index) * CGFloat(grain) * 0.25, y: tip.y + CGFloat(grain) * 3.2)
                for side in [CGFloat(-1), 1] {
                    drawLeaf(in: &context, origin: origin, angle: -.pi / 2 + side * 0.75,
                             length: 4.5, width: 1.4, fill: palette.festiveGold, vein: nil)
                }
            }
        }
    }

    func festivalMagpie(in context: inout GraphicsContext, center: CGPoint, facingRight: Bool, palette: TreePalette) {
        let side: CGFloat = facingRight ? 1 : -1
        var tail = Path()
        tail.move(to: CGPoint(x: center.x - side * 3, y: center.y))
        tail.addLine(to: CGPoint(x: center.x - side * 10, y: center.y - 4))
        tail.addLine(to: CGPoint(x: center.x - side * 8, y: center.y + 3))
        tail.closeSubpath()
        context.fill(tail, with: .color(palette.trunk))
        context.fill(Path(ellipseIn: CGRect(x: center.x - 5, y: center.y - 5, width: 10, height: 7)), with: .color(palette.trunk))
        context.fill(Path(ellipseIn: CGRect(x: center.x + side * 3 - 3, y: center.y - 8, width: 6, height: 6)), with: .color(palette.trunk))
        context.fill(Path(ellipseIn: CGRect(x: center.x - 3, y: center.y - 3, width: 6, height: 3)), with: .color(palette.paperHighlight))
        var beak = Path()
        beak.move(to: CGPoint(x: center.x + side * 5, y: center.y - 5))
        beak.addLine(to: CGPoint(x: center.x + side * 9, y: center.y - 4))
        beak.addLine(to: CGPoint(x: center.x + side * 5, y: center.y - 3))
        beak.closeSubpath()
        context.fill(beak, with: .color(palette.festiveGold))
    }

    func festivalRabbit(in context: inout GraphicsContext, center: CGPoint, palette: TreePalette) {
        var rabbit = Path()
        rabbit.addEllipse(in: CGRect(x: center.x - 8, y: center.y - 6, width: 15, height: 11))
        rabbit.addEllipse(in: CGRect(x: center.x + 2, y: center.y - 11, width: 8, height: 8))
        rabbit.addEllipse(in: CGRect(x: center.x + 3, y: center.y - 19, width: 3, height: 12))
        rabbit.addEllipse(in: CGRect(x: center.x + 7, y: center.y - 18, width: 3, height: 11))
        context.fill(rabbit, with: .color(palette.snowAccent))
        context.stroke(rabbit, with: .color(palette.trunk.opacity(0.65)), lineWidth: 0.8)
        context.fill(Path(ellipseIn: CGRect(x: center.x + 7, y: center.y - 9, width: 1.4, height: 1.4)), with: .color(palette.trunk))
    }

    func festivalPumpkin(in context: inout GraphicsContext, center: CGPoint, palette: TreePalette) {
        let body = CGRect(x: center.x - 12, y: center.y - 8, width: 24, height: 17)
        context.fill(Path(ellipseIn: body), with: .color(palette.ripeningAmber))
        for offset in [CGFloat(-5), 0, 5] {
            context.stroke(Path(ellipseIn: CGRect(x: center.x + offset - 5, y: center.y - 8, width: 10, height: 17)),
                           with: .color(palette.fruitBorder.opacity(0.5)), lineWidth: 0.7)
        }
        festivalCord(in: &context, from: CGPoint(x: center.x, y: center.y - 8),
                     to: CGPoint(x: center.x + 2, y: center.y - 13), palette: palette)
        for side in [CGFloat(-1), 1] {
            var eye = Path()
            eye.move(to: CGPoint(x: center.x + side * 5, y: center.y - 4))
            eye.addLine(to: CGPoint(x: center.x + side * 8, y: center.y))
            eye.addLine(to: CGPoint(x: center.x + side * 3, y: center.y))
            eye.closeSubpath()
            context.fill(eye, with: .color(palette.trunk))
        }
        var smile = Path()
        smile.move(to: CGPoint(x: center.x - 6, y: center.y + 3))
        smile.addQuadCurve(to: CGPoint(x: center.x + 6, y: center.y + 3), control: CGPoint(x: center.x, y: center.y + 9))
        context.stroke(smile, with: .color(palette.trunk), lineWidth: 1.3)
    }

    func festivalBat(in context: inout GraphicsContext, center: CGPoint, palette: TreePalette) {
        var bat = Path()
        bat.move(to: CGPoint(x: center.x - 12, y: center.y - 5))
        bat.addQuadCurve(to: CGPoint(x: center.x - 2, y: center.y - 2), control: CGPoint(x: center.x - 6, y: center.y - 8))
        bat.addLine(to: CGPoint(x: center.x - 1, y: center.y - 5))
        bat.addLine(to: CGPoint(x: center.x + 1, y: center.y - 2))
        bat.addQuadCurve(to: CGPoint(x: center.x + 12, y: center.y - 5), control: CGPoint(x: center.x + 6, y: center.y - 8))
        bat.addQuadCurve(to: CGPoint(x: center.x, y: center.y + 4), control: CGPoint(x: center.x + 5, y: center.y + 6))
        bat.addQuadCurve(to: CGPoint(x: center.x - 12, y: center.y - 5), control: CGPoint(x: center.x - 5, y: center.y + 6))
        context.fill(bat, with: .color(palette.trunk))
    }

    func festivalBasket(in context: inout GraphicsContext, center: CGPoint, palette: TreePalette) {
        var basket = Path()
        basket.move(to: CGPoint(x: center.x - 17, y: center.y - 3))
        basket.addLine(to: CGPoint(x: center.x + 17, y: center.y - 3))
        basket.addLine(to: CGPoint(x: center.x + 12, y: center.y + 8))
        basket.addLine(to: CGPoint(x: center.x - 12, y: center.y + 8))
        basket.closeSubpath()
        context.fill(basket, with: .color(palette.festiveGold.opacity(0.85)))
        context.stroke(basket, with: .color(palette.trunk.opacity(0.65)), lineWidth: 0.8)
        for offset in [CGFloat(-8), -3, 3, 8] {
            festivalCord(in: &context, from: CGPoint(x: center.x + offset, y: center.y - 2),
                         to: CGPoint(x: center.x + offset, y: center.y + 7), palette: palette)
        }
        for (index, x) in [CGFloat(-10), -3, 4, 11].enumerated() {
            drawRipeFruit(in: &context, at: CGPoint(x: center.x + x, y: center.y - 5), radius: 3.5,
                          heirloom: index % 2 == 0, palette: palette)
        }
    }
}
