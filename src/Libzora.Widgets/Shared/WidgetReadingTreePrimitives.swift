import SwiftUI

// MARK: - Botanical Primitives

extension KkReadingTreeCanvas {

    func drawLeaf(in context: inout GraphicsContext, origin: CGPoint, angle: CGFloat,
                  length: CGFloat, width: CGFloat, fill: Color, vein: Color?) {
        let tip = CGPoint(x: origin.x + cos(angle) * length, y: origin.y + sin(angle) * length)
        let mid = CGPoint(x: (origin.x + tip.x) * 0.5, y: (origin.y + tip.y) * 0.5)
        let perp = angle + .pi / 2
        let c1 = CGPoint(x: mid.x + cos(perp) * width, y: mid.y + sin(perp) * width)
        let c2 = CGPoint(x: mid.x - cos(perp) * width, y: mid.y - sin(perp) * width)

        var path = Path()
        path.move(to: origin)
        path.addQuadCurve(to: tip, control: c1)
        path.addQuadCurve(to: origin, control: c2)
        path.closeSubpath()

        context.fill(path, with: .color(fill))
        if let vein {
            var midrib = Path()
            midrib.move(to: origin)
            midrib.addLine(to: CGPoint(x: origin.x + cos(angle) * length * 0.78,
                                       y: origin.y + sin(angle) * length * 0.78))
            context.stroke(midrib, with: .color(vein), style: StrokeStyle(lineWidth: 0.7, lineCap: .round))
        }
    }

    /// Closed/half-opening pink bud cupped by green sepals at the tip of a twiglet.
    func drawFlowerBud(
        in context: inout GraphicsContext,
        at center: CGPoint,
        angle: CGFloat,
        radius: CGFloat,
        maturity: Double,
        palette: TreePalette
    ) {
        let dir = sin(angle) > 0.25 ? -.pi * 0.38 : angle
        let ux = cos(dir)
        let uy = sin(dir)
        let px = -uy
        let py = ux

        // Tiny stem.
        let base = CGPoint(x: center.x - ux * radius * 0.65, y: center.y - uy * radius * 0.65)
        let stalkStart = CGPoint(x: base.x - ux * radius * 0.55, y: base.y - uy * radius * 0.55)
        var stem = Path()
        stem.move(to: stalkStart)
        stem.addLine(to: base)
        context.stroke(stem, with: .color(palette.leafDark), style: StrokeStyle(lineWidth: 0.85, lineCap: .round))

        // Swelling teardrop bud.
        let spread = CGFloat(0.58 + maturity * 0.16)
        let tip = CGPoint(x: base.x + ux * radius * 1.45, y: base.y + uy * radius * 1.45)
        let midX = base.x + ux * radius * 0.65
        let midY = base.y + uy * radius * 0.65
        let spreadPx = px * radius * spread
        let spreadPy = py * radius * spread
        let budCtrl1 = CGPoint(x: midX + spreadPx, y: midY + spreadPy)
        let budCtrl2 = CGPoint(x: midX - spreadPx, y: midY - spreadPy)
        var bud = Path()
        bud.move(to: base)
        bud.addQuadCurve(to: tip, control: budCtrl1)
        bud.addQuadCurve(to: base, control: budCtrl2)
        bud.closeSubpath()
        context.fill(bud, with: .color(palette.budTip))

        // Cupping green sepal leaves around the base of the bud.
        let sepalTipForwardX = base.x + ux * radius * 0.62
        let sepalTipForwardY = base.y + uy * radius * 0.62
        let sepalCtrlForwardX = base.x + ux * radius * 0.25
        let sepalCtrlForwardY = base.y + uy * radius * 0.25
        let sepalMid = CGPoint(x: base.x + ux * radius * 0.35, y: base.y + uy * radius * 0.35)
        for side in [-1.0 as CGFloat, 1.0 as CGFloat] {
            let sideRadius = side * radius
            let sepalTip = CGPoint(
                x: sepalTipForwardX + px * sideRadius * 0.46,
                y: sepalTipForwardY + py * sideRadius * 0.46)
            let sepalCtrl = CGPoint(
                x: sepalCtrlForwardX + px * sideRadius * 0.42,
                y: sepalCtrlForwardY + py * sideRadius * 0.42)
            var sepal = Path()
            sepal.move(to: base)
            sepal.addQuadCurve(to: sepalTip, control: sepalCtrl)
            sepal.addLine(to: sepalMid)
            sepal.closeSubpath()
            context.fill(sepal, with: .color(palette.leafDark))
        }
    }

    /// 5-petal blossom with sunlit tint and dotted golden stamens.
    func drawBlossom(
        in context: inout GraphicsContext,
        at center: CGPoint,
        radius: CGFloat,
        rotation: CGFloat,
        palette: TreePalette,
        outline: Color? = nil
    ) {
        for geometry in KkTreeBotanicalGeometry.blossomPetals(center: center, radius: radius, rotation: rotation) {
            var petal = Path()
            petal.move(to: geometry.base)
            petal.addQuadCurve(to: geometry.tip, control: geometry.control1)
            petal.addQuadCurve(to: geometry.base, control: geometry.control2)
            petal.closeSubpath()
            context.fill(petal, with: .color(palette.blossom))
            if let outline {
                context.stroke(petal, with: .color(outline), lineWidth: radius * 0.13)
            }
        }

        let coreR = radius * 0.34
        let coreRect = CGRect(x: center.x - coreR, y: center.y - coreR, width: coreR * 2, height: coreR * 2)
        context.fill(Path(ellipseIn: coreRect), with: .color(palette.blossomCore))

        // Delicate stamen dots encircling the golden heart.
        let stamenR = max(0.45, radius * 0.10)
        for idx in 0..<5 {
            let theta = rotation + CGFloat(idx) * ((.pi * 2) / 5) + 0.3
            let sx = center.x + cos(theta) * (radius * 0.44)
            let sy = center.y + sin(theta) * (radius * 0.44)
            context.fill(
                Path(ellipseIn: CGRect(x: sx - stamenR, y: sy - stamenR, width: stamenR * 2, height: stamenR * 2)),
                with: .color(palette.blossomStamen))
        }
    }

    /// Small tender green young fruit right after petal fall, with persistent calyx and optional falling petal.
    func drawYoungFruit(
        in context: inout GraphicsContext,
        at center: CGPoint,
        radius: CGFloat,
        hasDriftingPetal: Bool,
        palette: TreePalette
    ) {
        // Curved twiglet stem from branch above.
        var stem = Path()
        stem.move(to: CGPoint(x: center.x, y: center.y - radius * 0.72))
        stem.addQuadCurve(
            to: CGPoint(x: center.x + radius * 0.18, y: center.y - radius * 1.45),
            control: CGPoint(x: center.x - radius * 0.10, y: center.y - radius * 1.10))
        context.stroke(stem, with: .color(palette.trunk.opacity(0.75)),
                       style: StrokeStyle(lineWidth: 0.8, lineCap: .round))

        let bodyRect = CGRect(
            x: center.x - radius * 0.94,
            y: center.y - radius,
            width: radius * 1.88,
            height: radius * 2.02)
        context.fill(
            Path(ellipseIn: bodyRect),
            with: .radialGradient(
                Gradient(colors: [palette.youngFruitLight, palette.youngFruit]),
                center: CGPoint(x: center.x + radius * 0.30, y: center.y - radius * 0.30),
                startRadius: 0,
                endRadius: radius * 1.25))
        context.stroke(Path(ellipseIn: bodyRect), with: .color(palette.youngFruitBorder), lineWidth: 0.45)

        // Persistent blossom calyx star at bottom of young fruit.
        let calyxCenter = CGPoint(x: center.x, y: center.y + radius * 0.92)
        for dx in [-0.36 as CGFloat, 0.0, 0.36] {
            var tick = Path()
            tick.move(to: calyxCenter)
            tick.addLine(to: CGPoint(x: calyxCenter.x + radius * dx, y: calyxCenter.y + radius * 0.28))
            context.stroke(tick, with: .color(palette.youngFruitBorder), style: StrokeStyle(lineWidth: 0.6, lineCap: .round))
        }

        // Tiny drifting pink petal beside newly set green fruit.
        if hasDriftingPetal {
            let petalPos = CGPoint(x: center.x + radius * 1.25, y: center.y + radius * 0.95)
            drawLeaf(
                in: &context,
                origin: petalPos,
                angle: 0.95,
                length: radius * 0.85,
                width: radius * 0.42,
                fill: palette.blossom.opacity(0.88),
                vein: nil)
        }
    }

    /// Ripening fruit transitioning in a sunlit gradient from chartreuse/amber to coral blush.
    func drawRipeningFruit(
        in context: inout GraphicsContext,
        at center: CGPoint,
        radius: CGFloat,
        maturity: Double,
        palette: TreePalette
    ) {
        var stem = Path()
        let stemTop = CGPoint(x: center.x + radius * 0.20, y: center.y - radius * 1.42)
        stem.move(to: CGPoint(x: center.x, y: center.y - radius * 0.76))
        stem.addQuadCurve(
            to: stemTop,
            control: CGPoint(x: center.x - radius * 0.08, y: center.y - radius * 1.15))
        context.stroke(stem, with: .color(palette.trunk.opacity(0.75)),
                       style: StrokeStyle(lineWidth: 0.85, lineCap: .round))

        let w = radius * 2.04
        let h = radius * 1.94
        let bodyRect = CGRect(x: center.x - w * 0.5, y: center.y - h * 0.5, width: w, height: h)
        let warmColor = maturity > 0.5 ? palette.ripeningBlush : palette.ripeningAmber

        context.fill(
            Path(ellipseIn: bodyRect),
            with: .linearGradient(
                Gradient(colors: [warmColor, palette.ripeningBase]),
                startPoint: CGPoint(x: bodyRect.maxX, y: bodyRect.minY),
                endPoint: CGPoint(x: bodyRect.minX, y: bodyRect.maxY)))
        context.stroke(Path(ellipseIn: bodyRect), with: .color(palette.ripeningBorder), lineWidth: 0.5)

        let glintR = radius * 0.25
        let glintRect = CGRect(
            x: center.x + radius * 0.16,
            y: center.y - radius * 0.50,
            width: glintR * 2,
            height: glintR * 2)
        context.fill(Path(ellipseIn: glintRect), with: .color(palette.fruitHighlight))
    }

    /// Full ripe (or prized heirloom) fruit with woody stem, tiny stem leaf, sunlit volume & bottom calyx.
    func drawRipeFruit(
        in context: inout GraphicsContext,
        at center: CGPoint,
        radius: CGFloat,
        heirloom: Bool,
        palette: TreePalette
    ) {
        let stemTop = CGPoint(x: center.x + radius * 0.22, y: center.y - radius * 1.42)
        var stem = Path()
        stem.move(to: CGPoint(x: center.x, y: center.y - radius * 0.76))
        stem.addQuadCurve(
            to: stemTop,
            control: CGPoint(x: center.x - radius * 0.06, y: center.y - radius * 1.15))
        context.stroke(stem, with: .color(palette.trunk.opacity(0.80)),
                       style: StrokeStyle(lineWidth: 0.9, lineCap: .round))

        // Tiny crisp stem leaf sprouting beside the stalk.
        drawLeaf(
            in: &context,
            origin: CGPoint(x: center.x + radius * 0.08, y: center.y - radius * 1.12),
            angle: -0.52,
            length: radius * 0.92,
            width: radius * 0.36,
            fill: palette.leafMid,
            vein: nil)

        // Subtle organic slightly wider-than-tall fruit silhouette.
        let w = radius * 2.08
        let h = radius * 1.94
        let bodyRect = CGRect(x: center.x - w * 0.5, y: center.y - h * 0.5, width: w, height: h)
        let sunColor = heirloom ? palette.heirloomSun : palette.fruitSun
        let deepColor = heirloom ? palette.heirloomDeep : palette.fruit

        context.fill(
            Path(ellipseIn: bodyRect),
            with: .radialGradient(
                Gradient(colors: [sunColor, deepColor]),
                center: CGPoint(x: center.x + radius * 0.28, y: center.y - radius * 0.28),
                startRadius: 0,
                endRadius: radius * 1.28))
        context.stroke(
            Path(ellipseIn: bodyRect),
            with: .color(heirloom ? palette.heirloomBorder : palette.fruitBorder),
            lineWidth: 0.5)

        // Specular highlight toward upper-right sun + tiny calyx dimple at base.
        let glintR = radius * 0.27
        let glintRect = CGRect(
            x: center.x + radius * 0.16,
            y: center.y - radius * 0.52,
            width: glintR * 2,
            height: glintR * 2)
        context.fill(Path(ellipseIn: glintRect), with: .color(palette.fruitHighlight))

        let calyxR = max(0.55, radius * 0.13)
        let calyxRect = CGRect(x: center.x - calyxR, y: center.y + radius * 0.80, width: calyxR * 2, height: calyxR)
        context.fill(Path(ellipseIn: calyxRect), with: .color(palette.fruitBorder.opacity(0.75)))
    }

}
