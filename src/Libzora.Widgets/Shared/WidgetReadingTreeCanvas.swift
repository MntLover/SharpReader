import SwiftUI
import WidgetKit

/// Botanical ink-and-paper tree rendered with SwiftUI Canvas. Growth stages,
/// foliage fullness, flower-to-fruit progression ("花果同枝"), and daily/streak
/// vitality accents are all driven deterministically by `KkReadingTreeProfile`.
struct KkReadingTreeCanvas: View {
    let profile: KkReadingTreeProfile
    @Environment(\.colorScheme) private var scheme
    @Environment(\.widgetRenderingMode) private var renderingMode

    private var isFullColor: Bool { renderingMode == .fullColor }

    var body: some View {
        Canvas { context, size in
            guard size.width > 12, size.height > 12 else { return }
            let palette = TreePalette(scheme: scheme, isFullColor: isFullColor, atmosphere: profile.atmosphere)
            let viewport = KkTreeSkeleton.viewport(in: size)
            let rect = viewport.frame
            let unit = viewport.unit
            let treeUnit = unit * KkTreeSkeleton.treeScale
            let groundY = rect.minY + rect.height * 0.87
            let centerX = rect.midX - rect.width * 0.018
            let sun = KkTreeSkeleton.sunPlacement(in: size)

            drawGround(in: &context, rect: rect, groundY: groundY, palette: palette)

            switch profile.stage {
            case .seed:
                drawSeed(in: &context, centerX: centerX, groundY: groundY, unit: treeUnit, palette: palette)
            case .sprout:
                drawSprout(in: &context, centerX: centerX, groundY: groundY, unit: treeUnit, palette: palette)
            case .seedling, .sapling, .leafy, .lush, .ancient:
                drawTree(in: &context, size: size, unit: treeUnit, sun: sun, palette: palette)
            }

            if profile.isThriving && profile.stage.rawValue >= KkTreeStage.seedling.rawValue
                && profile.atmosphere.phenology.foliageRetention >= 0.4 {
                drawFloatingMotes(in: &context, rect: rect, groundY: groundY, unit: unit, sun: sun, palette: palette)
            }

            if profile.atmosphere.enabled {
                drawSeasonalParticles(in: &context, rect: rect, groundY: groundY, unit: unit, sun: sun, palette: palette)
                drawFestivalScenes(in: &context, rect: rect, palette: palette)
            }

            // Draw sun (light), crescent moon (dark), or Mid-Autumn full moon unobstructed in upper-right sky.
            let term = profile.atmosphere.enabled ? profile.atmosphere.solarTerm : nil
            if profile.atmosphere.showsFullMoon
                || (term != .winterSolstice && (profile.hasReadToday || term == .summerSolstice)) {
                drawCelestialBody(in: &context, sun: sun, isDark: scheme == .dark && term != .summerSolstice, palette: palette)
            }
        }
        .accessibilityHidden(true)
    }

    // MARK: - Atmosphere & Ground

    private func drawCelestialBody(in context: inout GraphicsContext, sun: KkSunPlacement, isDark: Bool, palette: TreePalette) {
        let haloRect = CGRect(
            x: sun.center.x - sun.haloRadius,
            y: sun.center.y - sun.haloRadius,
            width: sun.haloRadius * 2,
            height: sun.haloRadius * 2)
        context.fill(
            Path(ellipseIn: haloRect),
            with: .radialGradient(
                Gradient(colors: [palette.celestialHalo, palette.celestialHalo.opacity(0.0)]),
                center: sun.center,
                startRadius: sun.coreRadius * 0.7,
                endRadius: sun.haloRadius))

        if profile.atmosphere.showsFullMoon {
            let fullRadius = sun.coreRadius * 1.75
            let coreRect = CGRect(
                x: sun.center.x - fullRadius,
                y: sun.center.y - fullRadius,
                width: fullRadius * 2,
                height: fullRadius * 2)
            context.fill(Path(ellipseIn: coreRect), with: .color(palette.fullMoonCore))
            return
        }

        switch KkTreeSkeleton.celestialKind(isDark: isDark) {
        case .sun:
            let coreRect = CGRect(
                x: sun.center.x - sun.coreRadius,
                y: sun.center.y - sun.coreRadius,
                width: sun.coreRadius * 2,
                height: sun.coreRadius * 2)
            context.fill(Path(ellipseIn: coreRect), with: .color(palette.celestialCore))
        case .moon:
            let moonPath = Path(KkTreeSkeleton.crescentMoonCGPath(center: sun.center, radius: sun.coreRadius * 1.18))
            context.fill(moonPath, with: .color(palette.celestialCore))
        }
    }

    private func drawGround(in context: inout GraphicsContext, rect: CGRect, groundY: CGFloat, palette: TreePalette) {
        let span = rect.width * 0.72
        let startX = rect.minX + (rect.width - span) * 0.5
        let endX = startX + span

        var mound = Path()
        mound.move(to: CGPoint(x: startX, y: groundY))
        mound.addQuadCurve(
            to: CGPoint(x: endX, y: groundY),
            control: CGPoint(x: rect.midX, y: groundY - max(4, rect.width * 0.04)))
        context.stroke(mound, with: .color(palette.groundLine),
                       style: StrokeStyle(lineWidth: 1.1, lineCap: .round))

        var wash = mound
        wash.addQuadCurve(
            to: CGPoint(x: startX, y: groundY),
            control: CGPoint(x: rect.midX, y: groundY + max(5, rect.width * 0.05)))
        wash.closeSubpath()
        context.fill(wash, with: .color(palette.groundWash))

        // Tiny grass tufts anchored on the earth line.
        let tuftOffsets: [(CGFloat, CGFloat)] = [(-0.22, 0.8), (-0.16, 0.6), (0.19, 0.75), (0.25, 0.55)]
        for (offset, scale) in tuftOffsets {
            let x = rect.midX + span * offset
            let h = max(3, rect.width * 0.032) * scale
            var blade = Path()
            blade.move(to: CGPoint(x: x, y: groundY - 0.5))
            blade.addQuadCurve(
                to: CGPoint(x: x + (offset < 0 ? -h * 0.45 : h * 0.45), y: groundY - h),
                control: CGPoint(x: x, y: groundY - h * 0.55))
            context.stroke(blade, with: .color(palette.leafMid.opacity(0.65)),
                           style: StrokeStyle(lineWidth: 0.9, lineCap: .round))
        }
    }

    // MARK: - Early Stages

    private func drawSeed(in context: inout GraphicsContext, centerX: CGFloat, groundY: CGFloat,
                          unit: CGFloat, palette: TreePalette) {
        let seedW = unit * 0.085
        let seedH = unit * 0.115
        let seedY = groundY - seedH * 0.42

        // Dashed growth aura hinting at potential.
        let ringR = unit * 0.14
        let ring = Path(ellipseIn: CGRect(x: centerX - ringR, y: seedY - ringR, width: ringR * 2, height: ringR * 2))
        context.stroke(ring, with: .color(palette.faintInk.opacity(0.35)),
                       style: StrokeStyle(lineWidth: 0.9, lineCap: .round, dash: [2.5, 3.5]))

        var seedPath = Path()
        seedPath.move(to: CGPoint(x: centerX, y: seedY - seedH * 0.52))
        seedPath.addCurve(
            to: CGPoint(x: centerX, y: seedY + seedH * 0.48),
            control1: CGPoint(x: centerX + seedW * 0.78, y: seedY - seedH * 0.12),
            control2: CGPoint(x: centerX + seedW * 0.68, y: seedY + seedH * 0.48))
        seedPath.addCurve(
            to: CGPoint(x: centerX, y: seedY - seedH * 0.52),
            control1: CGPoint(x: centerX - seedW * 0.68, y: seedY + seedH * 0.48),
            control2: CGPoint(x: centerX - seedW * 0.78, y: seedY - seedH * 0.12))
        seedPath.closeSubpath()

        context.fill(seedPath, with: .color(palette.trunk))
        var crease = Path()
        crease.move(to: CGPoint(x: centerX, y: seedY - seedH * 0.3))
        crease.addQuadCurve(
            to: CGPoint(x: centerX - seedW * 0.1, y: seedY + seedH * 0.3),
            control: CGPoint(x: centerX + seedW * 0.18, y: seedY))
        context.stroke(crease, with: .color(palette.paperHighlight),
                       style: StrokeStyle(lineWidth: 0.9, lineCap: .round))
    }

    private func drawSprout(in context: inout GraphicsContext, centerX: CGFloat, groundY: CGFloat,
                            unit: CGFloat, palette: TreePalette) {
        let stemHeight = unit * (0.24 + 0.08 * profile.stageProgress)
        let top = CGPoint(x: centerX + unit * 0.015, y: groundY - stemHeight)

        var stem = Path()
        stem.move(to: CGPoint(x: centerX, y: groundY - 1))
        stem.addQuadCurve(
            to: top,
            control: CGPoint(x: centerX - unit * 0.025, y: groundY - stemHeight * 0.55))
        context.stroke(stem, with: .color(palette.trunk),
                       style: StrokeStyle(lineWidth: max(1.8, unit * 0.022), lineCap: .round))

        // Pair of cotyledon leaves.
        let leafLen = unit * (0.14 + 0.04 * profile.stageProgress)
            * CGFloat(max(0.72, profile.atmosphere.phenology.leafScale))
        let leafWid = leafLen * 0.52
        drawLeaf(in: &context, origin: top, angle: -2.45, length: leafLen, width: leafWid,
                 fill: palette.leafLight, vein: palette.trunk.opacity(0.35))
        drawLeaf(in: &context, origin: top, angle: -0.58, length: leafLen * 0.92, width: leafWid * 0.92,
                 fill: palette.leafMid, vein: palette.trunk.opacity(0.35))

        // Early finished books appear as small fallen/resting fruits near the base.
        if profile.renderedFruits > 0 {
            let fruitR = KkTreeDrawingMetrics(unit: unit).sproutFruitRadius
            for idx in 0..<profile.renderedFruits {
                let fx = centerX + (idx == 0 ? -unit * 0.14 : unit * 0.15)
                let fy = groundY - fruitR * 0.95
                drawRipeFruit(in: &context, at: CGPoint(x: fx, y: fy), radius: fruitR, heirloom: false, palette: palette)
            }
        }
    }

    // MARK: - Procedural Tree (Seedling -> Ancient)

    private func drawTree(in context: inout GraphicsContext, size: CGSize, unit: CGFloat, sun: KkSunPlacement, palette: TreePalette) {
        let skeleton = KkTreeSkeleton.generate(profile: profile, size: size)

        // 1. Back-layer shaded foliage tucked behind the branches (crisp leaves only, no backdrop circles).
        drawFoliageLeaves(
            in: &context,
            nodes: skeleton.canopyNodes,
            viewport: skeleton.viewport,
            sun: sun,
            unit: unit,
            palette: palette,
            backLayer: true)

        // 2. Root flare, tapered trunk, spreading boughs, and drooping outer twigs.
        if profile.stage.rawValue >= KkTreeStage.sapling.rawValue {
            drawRootFlare(in: &context, root: skeleton.rootPoint, thickness: skeleton.baseThickness, palette: palette)
        }
        for segment in skeleton.branches {
            drawTaperedSegment(in: &context, segment: segment, palette: palette)
        }

        // 3. Front sunlit leaf clusters and hanging leaf sprays along drooping twigs.
        drawFoliageLeaves(
            in: &context,
            nodes: skeleton.canopyNodes,
            viewport: skeleton.viewport,
            sun: sun,
            unit: unit,
            palette: palette,
            backLayer: false)

        // Seasonal buds, flowers and frost stay separate from reading-derived
        // flower/fruit accents; they never change the accumulated reading data.
        drawPhenologyOnTree(in: &context, skeleton: skeleton, unit: unit, sun: sun, palette: palette)

        // 4. Flower-to-fruit lifecycle accents ("花果同枝") nestled along outer & drooping boughs.
        drawCanopyAccents(
            in: &context,
            nodes: skeleton.canopyNodes,
            sun: sun,
            unit: unit,
            palette: palette)

        // 5. Seasonal foliage snow, festival charms, and TTS songbird companions.
        drawTreeDecorations(
            in: &context,
            skeleton: skeleton,
            unit: unit,
            sun: sun,
            palette: palette)
    }

    private func drawRootFlare(in context: inout GraphicsContext, root: CGPoint, thickness: CGFloat, palette: TreePalette) {
        let flareSpread: CGFloat = profile.stage.rawValue >= KkTreeStage.lush.rawValue ? 1.48 : 1.22
        var flare = Path()
        flare.move(to: CGPoint(x: root.x - thickness * flareSpread, y: root.y + 0.6))
        flare.addQuadCurve(
            to: CGPoint(x: root.x - thickness * 0.38, y: root.y - thickness * 1.55),
            control: CGPoint(x: root.x - thickness * 0.56, y: root.y - thickness * 0.12))
        flare.addLine(to: CGPoint(x: root.x + thickness * 0.38, y: root.y - thickness * 1.55))
        flare.addQuadCurve(
            to: CGPoint(x: root.x + thickness * flareSpread, y: root.y + 0.6),
            control: CGPoint(x: root.x + thickness * 0.56, y: root.y - thickness * 0.12))
        flare.closeSubpath()
        context.fill(flare, with: .color(palette.trunk))
    }

    /// Renders a smoothly tapered organic limb along a quadratic Bezier curve.
    private func drawTaperedSegment(in context: inout GraphicsContext, segment: KkTreeBranch, palette: TreePalette) {
        let alpha = segment.depth <= 1 ? 1.0 : max(0.76, 1.0 - Double(segment.depth - 1) * 0.06)
        let color = palette.trunk.opacity(alpha)

        // Slender terminal twigs render crisply as rounded strokes.
        if segment.startWidth <= 1.6 {
            var path = Path()
            path.move(to: segment.start)
            path.addQuadCurve(to: segment.end, control: segment.control)
            context.stroke(
                path,
                with: .color(color),
                style: StrokeStyle(lineWidth: (segment.startWidth + segment.endWidth) * 0.5, lineCap: .round, lineJoin: .round))
            return
        }

        let steps = 7
        var leftEdge: [CGPoint] = []
        var rightEdge: [CGPoint] = []
        leftEdge.reserveCapacity(steps + 1)
        rightEdge.reserveCapacity(steps + 1)

        for i in 0...steps {
            let t = CGFloat(i) / CGFloat(steps)
            let mt = 1 - t
            let px = mt * mt * segment.start.x + 2 * mt * t * segment.control.x + t * t * segment.end.x
            let py = mt * mt * segment.start.y + 2 * mt * t * segment.control.y + t * t * segment.end.y
            let tx = 2 * mt * (segment.control.x - segment.start.x) + 2 * t * (segment.end.x - segment.control.x)
            let ty = 2 * mt * (segment.control.y - segment.start.y) + 2 * t * (segment.end.y - segment.control.y)
            let norm = max(0.001, hypot(tx, ty))
            let nx = -ty / norm
            let ny = tx / norm
            let halfW = (segment.startWidth + (segment.endWidth - segment.startWidth) * t) * 0.5
            leftEdge.append(CGPoint(x: px + nx * halfW, y: py + ny * halfW))
            rightEdge.append(CGPoint(x: px - nx * halfW, y: py - ny * halfW))
        }

        var polygon = Path()
        polygon.move(to: leftEdge[0])
        for point in leftEdge.dropFirst() { polygon.addLine(to: point) }
        for point in rightEdge.reversed() { polygon.addLine(to: point) }
        polygon.closeSubpath()
        context.fill(polygon, with: .color(color))

        // Rounded joint caps prevent tiny notch artifacts at branch forks.
        let endR = segment.endWidth * 0.5
        context.fill(
            Path(ellipseIn: CGRect(x: segment.end.x - endR, y: segment.end.y - endR, width: endR * 2, height: endR * 2)),
            with: .color(color))
    }

    private func isInsideSunDisc(_ point: CGPoint, sun: KkSunPlacement, padding: CGFloat) -> Bool {
        hypot(point.x - sun.center.x, point.y - sun.center.y) < sun.coreRadius + padding
    }

    private func drawFoliageLeaves(
        in context: inout GraphicsContext,
        nodes: [KkTreeCanopyNode],
        viewport: CGRect,
        sun: KkSunPlacement,
        unit: CGFloat,
        palette: TreePalette,
        backLayer: Bool
    ) {
        guard !nodes.isEmpty else { return }
        let density = profile.foliageDensity
        let phenology = profile.atmosphere.phenology
        let perNodeBase = backLayer ? (2.0 + density * 2.5) : (3.0 + density * 3.0)
        let leavesPerNode = max(2, Int(perNodeBase.rounded()))
        let leafSizeBase = unit * (backLayer ? 0.055 : 0.050) * CGFloat(phenology.leafScale)
        let sunExclusion = sun.coreRadius + leafSizeBase * 1.15

        for (nodeIndex, node) in nodes.enumerated() {
            let layerSeed: UInt64 = backLayer ? 0x4261636B : 0x4C656166
            let nodeSeed = layerSeed &+ UInt64(nodeIndex) &* 0x9E3779B97F4A7C15
            // Use the same retention mask throughout the year: spring fills
            // existing twigs, autumn sheds them, winter exposes the same tree.
            if !phenology.retainsFoliage(at: nodeIndex) { continue }
            var rng = KkSeededGenerator(seed: nodeSeed)
            let nodeLeafCount = node.isDrooping ? min(leavesPerNode, backLayer ? 3 : 4) : leavesPerNode
            for idx in 0..<nodeLeafCount {
                let threshold = Double(idx) / Double(max(1, nodeLeafCount))
                if threshold > density + 0.28 { continue }

                let spread = (CGFloat(rng.nextUnit()) - 0.5) * (node.isDrooping ? 1.50 : 2.50)
                let radial = unit * (0.008 + CGFloat(rng.nextUnit()) * (node.isDrooping ? 0.026 : 0.078)) * node.weight
                let pos = CGPoint(
                    x: node.point.x + cos(node.angle + spread) * radial,
                    y: node.point.y + sin(node.angle + spread) * radial)
                // A compact outward sweep forms a soft fringe, not vertical leaf chains.
                let leafAngle = (node.isDrooping
                    ? (node.angle * 0.84 + (.pi * 0.5) * 0.16 + (CGFloat(rng.nextUnit()) - 0.5) * 0.45)
                    : (node.angle + spread * 0.72)) + CGFloat(phenology.leafTilt)
                let length = leafSizeBase * (0.76 + CGFloat(rng.nextUnit()) * 0.52) * (node.isDrooping ? 0.84 : 1)
                let width = length * CGFloat(phenology.leafAspect) * (node.isDrooping ? 0.85 : 1)
                let leafBounds = KkTreeBotanicalGeometry.leafBounds(origin: pos, angle: leafAngle, length: length, width: width)
                if !viewport.insetBy(dx: unit * 0.008, dy: unit * 0.008).contains(leafBounds) { continue }
                let fringeFloor = viewport.minY + viewport.height * 0.87 - unit * 0.085
                if node.isDrooping && leafBounds.maxY > fringeFloor { continue }
                let tip = CGPoint(x: pos.x + cos(leafAngle) * length, y: pos.y + sin(leafAngle) * length)
                let mid = CGPoint(x: (pos.x + tip.x) * 0.5, y: (pos.y + tip.y) * 0.5)
                if isInsideSunDisc(pos, sun: sun, padding: sun.coreRadius * 0.9)
                    || hypot(tip.x - sun.center.x, tip.y - sun.center.y) < sunExclusion
                    || hypot(mid.x - sun.center.x, mid.y - sun.center.y) < sunExclusion {
                    continue
                }

                let colorRoll = rng.nextUnit()
                let fill: Color
                if backLayer {
                    fill = colorRoll < 0.65 ? palette.leafDark : palette.leafMid
                } else {
                    fill = colorRoll < 0.24 ? palette.leafDark : (colorRoll < 0.68 ? palette.leafMid : palette.leafLight)
                }
                drawLeaf(in: &context, origin: pos, angle: leafAngle, length: length, width: width,
                         fill: fill, vein: nil)
            }
        }
    }

    private func drawCanopyAccents(
        in context: inout GraphicsContext,
        nodes: [KkTreeCanopyNode],
        sun: KkSunPlacement,
        unit: CGFloat,
        palette: TreePalette
    ) {
        let accents = profile.accents
        guard !accents.isEmpty else { return }

        let outerNodes = nodes.filter { $0.depth >= max(1, profile.stage.branchDepth - 1) || $0.isDrooping }
        let pool = outerNodes.isEmpty ? nodes : outerNodes
        guard !pool.isEmpty else { return }

        // Separate blossom-bearing upper/sunlit nodes from fruit-hanging drooping/lower nodes,
        // and sample evenly by horizontal/angular span so left and right boughs stay balanced.
        let sortedY = pool.map(\.point.y).sorted()
        let medianY = sortedY[sortedY.count / 2]
        let blossomPool = pool.filter { !$0.isDrooping && $0.point.y <= medianY + unit * 0.05 }
        let fruitPool = pool.filter { $0.isDrooping || $0.point.y >= medianY - unit * 0.03 }

        let activeBlossomPool = balancedSpanOrder(blossomPool.isEmpty ? pool : blossomPool)
        let activeFruitPool = balancedSpanOrder(fruitPool.isEmpty ? pool : fruitPool)

        let blossomAccents = accents.filter { $0.kind.isBlossomLike }
        let fruitAccents = accents.filter { $0.kind.isFruitLike }

        var placedPoints: [CGPoint] = []
        let metrics = KkTreeDrawingMetrics(unit: unit)
        let minSpacing = metrics.accentSpacing

        func nonOverlappingCenter(candidate: CGPoint) -> CGPoint {
            var pt = candidate
            if isInsideSunDisc(pt, sun: sun, padding: sun.coreRadius * 1.35) {
                pt.x = sun.center.x - sun.clearanceRadius
                pt.y = max(pt.y, sun.center.y + sun.coreRadius)
            }
            for step in 0..<5 {
                let tooClose = placedPoints.contains { hypot($0.x - pt.x, $0.y - pt.y) < minSpacing }
                if !tooClose { break }
                let nudgeAngle = CGFloat(step) * 1.35 + 0.5
                pt.x += cos(nudgeAngle) * minSpacing * 0.65
                pt.y += sin(nudgeAngle) * minSpacing * 0.45
            }
            placedPoints.append(pt)
            return pt
        }

        // 1. Buds and full blossoms perched evenly across upper outer twigs.
        if !blossomAccents.isEmpty {
            let slots = evenlySpacedIndices(count: blossomAccents.count, poolSize: activeBlossomPool.count, offset: 0)
            let baseR = metrics.blossomRadius
            for (i, accent) in blossomAccents.enumerated() {
                let node = activeBlossomPool[slots[i]]
                let offset = CGFloat((i % 3) - 1) * unit * 0.018
                let rawCenter = CGPoint(x: node.point.x + offset, y: node.point.y - unit * 0.011)
                let center = nonOverlappingCenter(candidate: rawCenter)
                switch accent.kind {
                case .bud:
                    drawFlowerBud(
                        in: &context,
                        at: center,
                        angle: node.angle,
                        radius: baseR * 0.96,
                        maturity: accent.maturity,
                        palette: palette)
                case .blossom:
                    drawBlossom(
                        in: &context,
                        at: center,
                        radius: baseR * CGFloat(0.96 + 0.16 * accent.maturity),
                        rotation: CGFloat(i) * 0.55,
                        palette: palette)
                default:
                    break
                }
            }
        }

        // 2. Developing young fruits, ripening fruits, and ripe/heirloom fruits hanging across both sides.
        if !fruitAccents.isEmpty {
            let slots = evenlySpacedIndices(count: fruitAccents.count, poolSize: activeFruitPool.count, offset: 1)
            let fruitBaseR = metrics.fruitRadius
            for (i, accent) in fruitAccents.enumerated() {
                let node = activeFruitPool[slots[i]]
                let xShift = CGFloat((i % 3) - 1) * unit * 0.018
                let yShift = unit * (0.016 + CGFloat(i % 2) * 0.010)
                let rawCenter = CGPoint(x: node.point.x + xShift, y: node.point.y + yShift)
                let center = nonOverlappingCenter(candidate: rawCenter)

                switch accent.kind {
                case .youngFruit:
                    drawYoungFruit(
                        in: &context,
                        at: center,
                        radius: fruitBaseR * CGFloat(0.72 + 0.14 * accent.maturity),
                        hasDriftingPetal: accent.hasDriftingPetal,
                        palette: palette)
                case .ripeningFruit:
                    drawRipeningFruit(
                        in: &context,
                        at: center,
                        radius: fruitBaseR * CGFloat(0.86 + 0.12 * accent.maturity),
                        maturity: accent.maturity,
                        palette: palette)
                case .ripeFruit:
                    drawRipeFruit(
                        in: &context,
                        at: center,
                        radius: fruitBaseR,
                        heirloom: false,
                        palette: palette)
                case .heirloomFruit:
                    drawRipeFruit(
                        in: &context,
                        at: center,
                        radius: fruitBaseR * 1.08,
                        heirloom: true,
                        palette: palette)
                default:
                    break
                }
            }
        }
    }

    private func drawFloatingMotes(in context: inout GraphicsContext, rect: CGRect, groundY: CGFloat, unit: CGFloat, sun: KkSunPlacement, palette: TreePalette) {
        let points: [(CGFloat, CGFloat, CGFloat)] = [
            (0.16, 0.34, -0.4),
            (0.88, 0.48, 0.5),
            (0.22, 0.64, 0.8),
            (0.82, 0.70, -0.6)
        ]
        for (px, py, angle) in points {
            let origin = CGPoint(x: rect.minX + rect.width * px, y: rect.minY + (groundY - rect.minY) * py)
            if isInsideSunDisc(origin, sun: sun, padding: sun.coreRadius * 1.6) { continue }
            drawLeaf(in: &context, origin: origin, angle: angle, length: unit * 0.030, width: unit * 0.015,
                     fill: palette.leafLight.opacity(0.75), vein: nil)
        }
    }

    private func balancedSpanOrder(_ nodes: [KkTreeCanopyNode]) -> [KkTreeCanopyNode] {
        nodes.sorted {
            if $0.point.x != $1.point.x { return $0.point.x < $1.point.x }
            return $0.point.y < $1.point.y
        }
    }

    private func evenlySpacedIndices(count: Int, poolSize: Int, offset: Int) -> [Int] {
        guard count > 0, poolSize > 0 else { return [] }
        if poolSize == 1 { return Array(repeating: 0, count: count) }
        var indices: [Int] = []
        indices.reserveCapacity(count)
        let strideStep = Double(poolSize) / Double(count)
        for i in 0..<count {
            let raw = Int((Double(i) + 0.5) * strideStep + Double(offset)) % poolSize
            indices.append(raw)
        }
        return indices
    }
}
