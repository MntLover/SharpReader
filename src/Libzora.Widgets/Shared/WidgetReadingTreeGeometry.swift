import CoreGraphics
import Foundation

// MARK: - Procedural Botanical Tree Geometry

/// One curved, tapered limb or twig in the reading tree skeleton.
struct KkTreeBranch: Equatable {
    let start: CGPoint
    let control: CGPoint
    let end: CGPoint
    let startWidth: CGFloat
    let endWidth: CGFloat
    let depth: Int
    let isDrooping: Bool
}

/// Foliage attachment anchor along outer boughs, dome crests, and hanging twigs.
struct KkTreeCanopyNode: Equatable {
    let point: CGPoint
    let angle: CGFloat
    let depth: Int
    let weight: CGFloat
    let isDrooping: Bool
}

/// Celestial body shown in the widget's upper-right sky when reading today.
enum KkSkyCelestialKind: Equatable {
    case sun
    case moon
}

/// Aspect-locked viewport mapping the canonical medium tree (`134x129`) uniformly
/// into any widget canvas size so `systemSmall` and `systemMedium` share exact
/// tree proportions, branch geometry, and sky placement.
struct KkTreeViewport: Equatable {
    let frame: CGRect
    let scale: CGFloat

    var unit: CGFloat { KkTreeSkeleton.canonicalCanvasSize.height * scale }

    func map(_ point: CGPoint) -> CGPoint {
        CGPoint(x: frame.minX + point.x * scale, y: frame.minY + point.y * scale)
    }
}

/// Independent upper-right sky placement, shared by overlays and geometry tests.
/// The tree is laid out below this sky band; its crown is never pushed around the disc.
struct KkSunPlacement: Equatable {
    let center: CGPoint
    let coreRadius: CGFloat
    let haloRadius: CGFloat
    /// Minimum distance from `center` reserved around the sun so branches and
    /// foliage tips never cover the sun disc.
    let clearanceRadius: CGFloat
}

/// Deterministic, bounds-aware botanical tree skeleton shared by the widget
/// canvas and logic tests. Mature stages spread into a wide umbrella crown
/// with arching lateral boughs and graceful drooping outer twigs.
struct KkTreeSkeleton {
    static let canonicalCanvasSize = CGSize(width: 134, height: 129)
    /// Leave sky above the full crown instead of carving a sun-shaped notch.
    static let treeScale: CGFloat = 0.82

    let viewport: CGRect
    let rootPoint: CGPoint
    let trunkTop: CGPoint
    let baseThickness: CGFloat
    let sun: KkSunPlacement
    let branches: [KkTreeBranch]
    let canopyNodes: [KkTreeCanopyNode]

    var hasDroopingBranches: Bool {
        branches.contains { $0.isDrooping && $0.end.y > $0.start.y }
    }

    var canopyBounds: CGRect {
        guard let first = canopyNodes.first?.point else { return .zero }
        var minX = first.x
        var maxX = first.x
        var minY = first.y
        var maxY = first.y
        for node in canopyNodes {
            minX = min(minX, node.point.x)
            maxX = max(maxX, node.point.x)
            minY = min(minY, node.point.y)
            maxY = max(maxY, node.point.y)
        }
        return CGRect(x: minX, y: minY, width: max(0, maxX - minX), height: max(0, maxY - minY))
    }

    static func celestialKind(isDark: Bool) -> KkSkyCelestialKind {
        isDark ? .moon : .sun
    }

    /// Analytic crescent moon vector path for dark mode (two-circle intersection
    /// with upper-right bite), avoiding blend-mode dependencies in WidgetKit snapshots.
    static func crescentMoonCGPath(center: CGPoint, radius: CGFloat) -> CGPath {
        let rOuter = max(0.5, radius)
        let rInner = rOuter * 0.88
        let offsetDist = rOuter * 0.56
        let offsetAngle: CGFloat = -0.58
        let ux = cos(offsetAngle)
        let uy = sin(offsetAngle)
        let cutoutCenter = CGPoint(x: center.x + ux * offsetDist, y: center.y + uy * offsetDist)

        let a = (rOuter * rOuter - rInner * rInner + offsetDist * offsetDist) / (2 * offsetDist)
        let h = sqrt(max(0, rOuter * rOuter - a * a))
        let midX = center.x + a * ux
        let midY = center.y + a * uy
        let t1 = CGPoint(x: midX + h * (-uy), y: midY + h * ux)
        let t2 = CGPoint(x: midX - h * (-uy), y: midY - h * ux)

        let outerStart = atan2(t1.y - center.y, t1.x - center.x)
        let outerEnd = atan2(t2.y - center.y, t2.x - center.x)
        let innerStart = atan2(t2.y - cutoutCenter.y, t2.x - cutoutCenter.x)
        let innerEnd = atan2(t1.y - cutoutCenter.y, t1.x - cutoutCenter.x)

        let path = CGMutablePath()
        path.addArc(center: center, radius: rOuter, startAngle: outerStart, endAngle: outerEnd, clockwise: false)
        path.addArc(center: cutoutCenter, radius: rInner, startAngle: innerStart, endAngle: innerEnd, clockwise: true)
        path.closeSubpath()
        return path
    }

    static func viewport(in size: CGSize) -> KkTreeViewport {
        let safeW = max(1, size.width)
        let safeH = max(1, size.height)
        let scale = min(safeW / canonicalCanvasSize.width, safeH / canonicalCanvasSize.height)
        let renderedW = canonicalCanvasSize.width * scale
        let renderedH = canonicalCanvasSize.height * scale
        let frame = CGRect(
            x: (safeW - renderedW) * 0.5,
            y: (safeH - renderedH) * 0.5,
            width: renderedW,
            height: renderedH
        )
        return KkTreeViewport(frame: frame, scale: scale)
    }

    private static func canonicalSunPlacement(in size: CGSize) -> KkSunPlacement {
        let unit = min(size.width, size.height)
        let coreRadius = max(3.8, unit * 0.048)
        let haloRadius = coreRadius * 2.1
        let center = CGPoint(
            x: size.width - max(coreRadius + 6.5, size.width * 0.13),
            y: max(coreRadius + 5.5, size.height * 0.115)
        )
        let clearanceRadius = haloRadius + unit * 0.025
        return KkSunPlacement(
            center: center,
            coreRadius: coreRadius,
            haloRadius: haloRadius,
            clearanceRadius: clearanceRadius
        )
    }

    static func sunPlacement(in size: CGSize) -> KkSunPlacement {
        let vp = viewport(in: size)
        let canonical = canonicalSunPlacement(in: canonicalCanvasSize)
        return KkSunPlacement(
            center: vp.map(canonical.center),
            coreRadius: canonical.coreRadius * vp.scale,
            haloRadius: canonical.haloRadius * vp.scale,
            clearanceRadius: canonical.clearanceRadius * vp.scale
        )
    }

    static func generate(profile: KkReadingTreeProfile, size: CGSize) -> KkTreeSkeleton {
        let vp = viewport(in: size)
        let canonical = generateCanonical(profile: profile, size: canonicalCanvasSize)
        if abs(vp.scale - 1) < 0.0001 && abs(vp.frame.minX) < 0.0001 && abs(vp.frame.minY) < 0.0001 {
            return canonical
        }
        return KkTreeSkeleton(
            viewport: vp.frame,
            rootPoint: vp.map(canonical.rootPoint),
            trunkTop: vp.map(canonical.trunkTop),
            baseThickness: canonical.baseThickness * vp.scale,
            sun: KkSunPlacement(
                center: vp.map(canonical.sun.center),
                coreRadius: canonical.sun.coreRadius * vp.scale,
                haloRadius: canonical.sun.haloRadius * vp.scale,
                clearanceRadius: canonical.sun.clearanceRadius * vp.scale),
            branches: canonical.branches.map { branch in
                KkTreeBranch(
                    start: vp.map(branch.start),
                    control: vp.map(branch.control),
                    end: vp.map(branch.end),
                    startWidth: branch.startWidth * vp.scale,
                    endWidth: branch.endWidth * vp.scale,
                    depth: branch.depth,
                    isDrooping: branch.isDrooping)
            },
            canopyNodes: canonical.canopyNodes.map { node in
                KkTreeCanopyNode(
                    point: vp.map(node.point),
                    angle: node.angle,
                    depth: node.depth,
                    weight: node.weight,
                    isDrooping: node.isDrooping)
            }
        )
    }

    private static func generateCanonical(profile: KkReadingTreeProfile, size: CGSize) -> KkTreeSkeleton {
        let groundY = size.height * 0.87
        let centerX = size.width * 0.5
        let unit = min(size.width, size.height)
        let sun = canonicalSunPlacement(in: size)
        let availableHeight = max(24, groundY - size.height * 0.08)

        let stageScale: CGFloat
        let trunkHeightRatio: CGFloat
        let baseThickness: CGFloat
        let spreadWidthFactor: CGFloat

        switch profile.stage {
        case .seedling:
            stageScale = 0.56 + 0.08 * CGFloat(profile.stageProgress)
            trunkHeightRatio = 0.28
            baseThickness = unit * 0.036
            spreadWidthFactor = 0.25
        case .sapling:
            stageScale = 0.72 + 0.08 * CGFloat(profile.stageProgress)
            trunkHeightRatio = 0.30
            baseThickness = unit * 0.047
            spreadWidthFactor = 0.34
        case .leafy:
            stageScale = 0.85 + 0.06 * CGFloat(profile.stageProgress)
            trunkHeightRatio = 0.31
            baseThickness = unit * 0.056
            spreadWidthFactor = 0.40
        case .lush:
            stageScale = 0.93 + 0.05 * CGFloat(profile.stageProgress)
            trunkHeightRatio = 0.31
            baseThickness = unit * 0.064
            spreadWidthFactor = 0.43
        case .ancient:
            stageScale = 1.0
            trunkHeightRatio = 0.30
            baseThickness = unit * 0.074
            spreadWidthFactor = 0.455
        default:
            stageScale = 0.52
            trunkHeightRatio = 0.28
            baseThickness = unit * 0.040
            spreadWidthFactor = 0.24
        }

        let trunkLen = availableHeight * trunkHeightRatio * stageScale
        let crownCenterX = profile.stage.rawValue >= KkTreeStage.leafy.rawValue
            ? centerX - size.width * 0.025
            : centerX
        let rootPoint = CGPoint(x: centerX - size.width * 0.01, y: groundY - 1)
        let trunkTop = CGPoint(x: crownCenterX - unit * 0.01, y: groundY - trunkLen)
        let trunkControl = CGPoint(x: centerX + unit * 0.02, y: groundY - trunkLen * 0.48)

        // Organic elliptical dome envelope keeps the canopy naturally rounded and
        // inside the widget margins without flattening against rectangular edges.
        let crownHalfW = max(18, size.width * spreadWidthFactor)
        let topMargin = size.height * (0.14 + (1 - stageScale) * 0.22)
        let bottomCanopyY = min(groundY - availableHeight * 0.14, trunkTop.y + trunkLen * 0.45)
        let domeTopY = max(size.height * 0.13, topMargin)
        let domeCenterY = (domeTopY + bottomCanopyY) * 0.5
        let domeHalfH = max(14, (bottomCanopyY - domeTopY) * 0.5)

        // Separate horizontal & vertical reach so both wide Small canvases (127x79)
        // and wide Medium canvases (134x129) produce a generously spreading dome.
        let reachX = crownHalfW * 0.58
        let reachY = max(12, min(domeHalfH * 0.68, crownHalfW * 0.62))
        let crownReach = (reachX + reachY) * 0.5
        let xStretch = max(1.05, reachX / max(1, reachY))

        var branches: [KkTreeBranch] = []
        var canopyNodes: [KkTreeCanopyNode] = []
        var rng = KkSeededGenerator(seed: 0x4C69627A6F7261) // "Libzora"

        // Main trunk
        branches.append(KkTreeBranch(
            start: rootPoint,
            control: trunkControl,
            end: trunkTop,
            startWidth: baseThickness,
            endWidth: baseThickness * 0.64,
            depth: 0,
            isDrooping: false))

        let stageRaw = profile.stage.rawValue
        let maxDepth = profile.stage.branchDepth

        func trunkPoint(at t: CGFloat) -> CGPoint {
            let mt = 1 - t
            let x = mt * mt * rootPoint.x + 2 * mt * t * trunkControl.x + t * t * trunkTop.x
            let y = mt * mt * rootPoint.y + 2 * mt * t * trunkControl.y + t * t * trunkTop.y
            return CGPoint(x: x, y: y)
        }

        /// Softly pulls any point outside the rounded canopy dome back along the
        /// ellipse radius so the crown always forms an organic domed silhouette.
        func fitInDome(_ point: CGPoint, radialScale: CGFloat = 1.0) -> CGPoint {
            let rx = max(10, crownHalfW * radialScale)
            let ry = max(10, domeHalfH * radialScale)
            let dx = (point.x - crownCenterX) / rx
            let dy = (point.y - domeCenterY) / ry
            let dist = hypot(dx, dy)
            var result = point
            if dist > 1.0 {
                result = CGPoint(
                    x: crownCenterX + (dx / dist) * rx,
                    y: domeCenterY + (dy / dist) * ry
                )
            }
            // Also guarantee hard widget safety margins.
            return CGPoint(
                x: min(max(result.x, size.width * 0.045), size.width * 0.955),
                y: min(max(result.y, size.height * 0.12), groundY - availableHeight * 0.14)
            )
        }

        func stepVector(angle: CGFloat, length: CGFloat) -> CGVector {
            CGVector(dx: cos(angle) * length * xStretch, dy: sin(angle) * length)
        }

        // Spawns a graceful arching + drooping outer twig (分叉下垂枝条) hanging from the curved rim.
        func addDroopingSpray(
            from origin: CGPoint,
            side: CGFloat,
            length: CGFloat,
            width: CGFloat,
            depth: Int
        ) {
            // A short fringe, not a second tier of hanging branches reaching the ground.
            let fringeBottomY = bottomCanopyY - unit * 0.045
            guard origin.y < fringeBottomY - unit * 0.02 else { return }
            let sprayLength = min(length, unit * 0.095)
            // Angle outward-and-downward (22°..48° below horizontal) so twigs arch softly instead of hanging stiffly vertical.
            let dropPitch: CGFloat = 0.36 + CGFloat(rng.nextUnit()) * 0.44
            let droopAngle: CGFloat = side < 0 ? (.pi - dropPitch) : dropPitch
            let delta = stepVector(angle: droopAngle, length: sprayLength)
            let rawEnd = CGPoint(x: origin.x + delta.dx, y: origin.y + delta.dy)
            let end = fitInDome(rawEnd, radialScale: 1.04)
            // Keep a slight downward sweep, bounded by the rounded crown's
            // underside; no terminal foliage is pushed down to a ground-level line.
            let adjustedEnd = CGPoint(
                x: end.x,
                y: min(fringeBottomY, min(origin.y + unit * 0.065, max(end.y, origin.y + unit * 0.02))))
            let control = fitInDome(CGPoint(
                x: origin.x + (adjustedEnd.x - origin.x) * 0.58,
                y: origin.y - sprayLength * 0.14), radialScale: 1.04)
            let tipWidth = max(0.85, width * 0.54)

            branches.append(KkTreeBranch(
                start: origin,
                control: control,
                end: adjustedEnd,
                startWidth: width,
                endWidth: tipWidth,
                depth: depth,
                isDrooping: true))

            let midOnCurve = CGPoint(
                x: 0.25 * origin.x + 0.5 * control.x + 0.25 * adjustedEnd.x,
                y: 0.25 * origin.y + 0.5 * control.y + 0.25 * adjustedEnd.y)
            canopyNodes.append(KkTreeCanopyNode(point: midOnCurve, angle: droopAngle, depth: depth, weight: 0.82, isDrooping: true))
            canopyNodes.append(KkTreeCanopyNode(point: adjustedEnd, angle: droopAngle + side * 0.16, depth: depth + 1, weight: 0.94, isDrooping: true))

        }

        // Recursive spreading bough builder with rounded umbrella dome & natural drooping outer forks.
        func growBough(
            from start: CGPoint,
            angle: CGFloat,
            length: CGFloat,
            width: CGFloat,
            depth: Int,
            side: CGFloat
        ) {
            // Every branch records its own end below. Re-emitting that point
            // here doubles terminal leaf clusters and makes the crown speckled.
            guard depth <= maxDepth else { return }

            let isOuter = abs(angle + .pi / 2) > 0.56
            let childCount: Int = (depth == 2 && stageRaw >= KkTreeStage.lush.rawValue && !isOuter) ? 3 : 2

            for idx in 0..<childCount {
                // Outer forks on leafy/lush/ancient curve gently outward and droop downward.
                let isDroopFork = (stageRaw >= KkTreeStage.leafy.rawValue)
                    && depth == max(2, maxDepth - 1)
                    && isOuter
                    && ((side < 0 && idx == 0) || (side > 0 && idx == childCount - 1))

                if isDroopFork {
                    let droopLen = length * (0.70 + CGFloat(rng.nextUnit()) * 0.16)
                    addDroopingSpray(
                        from: start,
                        side: side,
                        length: droopLen,
                        width: max(0.95, width * 0.72),
                        depth: depth)
                    continue
                }

                let spread: CGFloat = depth == 2 ? 0.50 : 0.44
                let offsetUnit: CGFloat
                if childCount == 3 {
                    offsetUnit = CGFloat(idx - 1) * 0.82
                } else {
                    offsetUnit = idx == 0 ? -0.60 : 0.60
                }
                let jitter = (CGFloat(rng.nextUnit()) - 0.5) * 0.14
                var childAngle = angle + offsetUnit * spread + jitter

                // Keep inner branches filling the rounded crown dome naturally while outer limbs fan wide.
                childAngle = min(max(childAngle, -.pi + 0.18), -0.18)

                let lenFactor = 0.68 + CGFloat(rng.nextUnit()) * 0.12
                let horizontalBonus: CGFloat = 1.0 + 0.12 * abs(cos(childAngle))
                let childLen = length * lenFactor * horizontalBonus
                let delta = stepVector(angle: childAngle, length: childLen)
                let rawEnd = CGPoint(x: start.x + delta.dx, y: start.y + delta.dy)
                let end = fitInDome(rawEnd, radialScale: depth == maxDepth ? 0.98 : 0.90)
                // Projected forks can collapse onto their parent at the dome rim.
                // Keep the parent's existing foliage instead of drawing a tiny knot.
                if depth >= 3 && hypot(end.x - start.x, end.y - start.y) < unit * 0.018 {
                    continue
                }

                let mid = CGPoint(x: (start.x + end.x) * 0.5, y: (start.y + end.y) * 0.5)
                let archLift = childLen * (0.08 + CGFloat(rng.nextUnit()) * 0.07)
                let control = fitInDome(CGPoint(
                    x: mid.x + (CGFloat(rng.nextUnit()) - 0.5) * childLen * 0.08,
                    y: mid.y - archLift), radialScale: 0.98)

                let childWidth = max(0.9, width * 0.64)
                branches.append(KkTreeBranch(
                    start: start,
                    control: control,
                    end: end,
                    startWidth: width,
                    endWidth: childWidth,
                    depth: depth,
                    isDrooping: false))

                // Populate interior & outer canopy nodes so the crown is lush and full rather than hollow.
                if depth >= 2 {
                    canopyNodes.append(KkTreeCanopyNode(
                        point: end,
                        angle: childAngle,
                        depth: depth,
                        weight: depth == maxDepth ? 1.0 : 0.92,
                        isDrooping: false))
                    if stageRaw >= KkTreeStage.leafy.rawValue && depth <= 3 {
                        canopyNodes.append(KkTreeCanopyNode(
                            point: mid,
                            angle: childAngle,
                            depth: depth,
                            weight: 0.82,
                            isDrooping: false))
                    }
                }

                let nextSide: CGFloat = side != 0 ? side : (end.x < centerX ? -1 : 1)
                growBough(
                    from: end,
                    angle: childAngle,
                    length: childLen,
                    width: childWidth,
                    depth: depth + 1,
                    side: nextSide)
            }
        }

        // Primary crown boughs fanning generously out of the trunk top.
        struct PrimarySpec {
            let angleOffset: CGFloat   // radians relative to straight up (-pi/2)
            let lengthFactor: CGFloat
            let widthFactor: CGFloat
            let side: CGFloat
        }

        let primaries: [PrimarySpec]
        switch profile.stage {
        case .seedling:
            primaries = [
                PrimarySpec(angleOffset: -0.78, lengthFactor: 0.96, widthFactor: 0.62, side: -1),
                PrimarySpec(angleOffset: -0.04, lengthFactor: 0.92, widthFactor: 0.64, side: 0),
                PrimarySpec(angleOffset: 0.74, lengthFactor: 0.94, widthFactor: 0.60, side: 1)
            ]
        case .sapling:
            primaries = [
                PrimarySpec(angleOffset: -0.96, lengthFactor: 1.04, widthFactor: 0.62, side: -1),
                PrimarySpec(angleOffset: -0.34, lengthFactor: 0.96, widthFactor: 0.62, side: -1),
                PrimarySpec(angleOffset: 0.36, lengthFactor: 0.96, widthFactor: 0.62, side: 1),
                PrimarySpec(angleOffset: 0.94, lengthFactor: 1.02, widthFactor: 0.60, side: 1)
            ]
        case .leafy:
            primaries = [
                PrimarySpec(angleOffset: -1.08, lengthFactor: 1.06, widthFactor: 0.62, side: -1),
                PrimarySpec(angleOffset: -0.48, lengthFactor: 0.98, widthFactor: 0.62, side: -1),
                PrimarySpec(angleOffset: 0.04, lengthFactor: 0.94, widthFactor: 0.60, side: 0),
                PrimarySpec(angleOffset: 0.52, lengthFactor: 0.98, widthFactor: 0.62, side: 1),
                PrimarySpec(angleOffset: 1.06, lengthFactor: 1.04, widthFactor: 0.60, side: 1)
            ]
        case .lush, .ancient:
            primaries = [
                PrimarySpec(angleOffset: -1.16, lengthFactor: 1.12, widthFactor: 0.64, side: -1),
                PrimarySpec(angleOffset: -0.56, lengthFactor: 1.02, widthFactor: 0.62, side: -1),
                PrimarySpec(angleOffset: -0.02, lengthFactor: 0.96, widthFactor: 0.60, side: 0),
                PrimarySpec(angleOffset: 0.54, lengthFactor: 1.02, widthFactor: 0.62, side: 1),
                PrimarySpec(angleOffset: 1.14, lengthFactor: 1.10, widthFactor: 0.64, side: 1)
            ]
        default:
            primaries = [
                PrimarySpec(angleOffset: -0.75, lengthFactor: 0.92, widthFactor: 0.60, side: -1),
                PrimarySpec(angleOffset: 0.72, lengthFactor: 0.92, widthFactor: 0.60, side: 1)
            ]
        }

        for spec in primaries {
            let jitter = (CGFloat(rng.nextUnit()) - 0.5) * 0.08
            let angle = -.pi / 2 + spec.angleOffset + jitter
            let len = crownReach * spec.lengthFactor
            let delta = stepVector(angle: angle, length: len)
            let rawEnd = CGPoint(x: trunkTop.x + delta.dx, y: trunkTop.y + delta.dy)
            let end = fitInDome(rawEnd, radialScale: 0.72)
            let mid = CGPoint(x: (trunkTop.x + end.x) * 0.5, y: (trunkTop.y + end.y) * 0.5)
            let lift = len * (abs(spec.angleOffset) > 0.8 ? 0.16 : 0.08)
            let control = fitInDome(CGPoint(x: mid.x, y: mid.y - lift), radialScale: 0.82)
            let startW = baseThickness * spec.widthFactor
            let endW = max(1.2, startW * 0.64)

            branches.append(KkTreeBranch(
                start: trunkTop,
                control: control,
                end: end,
                startWidth: startW,
                endWidth: endW,
                depth: 1,
                isDrooping: false))

            canopyNodes.append(KkTreeCanopyNode(
                point: end,
                angle: angle,
                depth: 1,
                weight: 0.88,
                isDrooping: false))

            growBough(
                from: end,
                angle: angle,
                length: len * 0.74,
                width: endW,
                depth: 2,
                side: spec.side)
        }

        // Lower sweeping lateral boughs emerging directly from the upper trunk on mature stages,
        // branching into an uplifting foliage bough + a graceful overhanging drooping spray.
        if stageRaw >= KkTreeStage.leafy.rawValue {
            let lateralConfigs: [(t: CGFloat, side: CGFloat, angleOff: CGFloat, lenScale: CGFloat)] =
                stageRaw >= KkTreeStage.lush.rawValue
                ? [
                    (0.88, -1, -1.30, 1.04),
                    (0.92, 1, 1.28, 1.02)
                ]
                : [
                    (0.90, -1, -1.26, 0.92),
                    (0.94, 1, 1.24, 0.90)
                ]

            for lateral in lateralConfigs {
                let origin = trunkPoint(at: lateral.t)
                let angle = -.pi / 2 + lateral.angleOff
                let len = crownReach * lateral.lenScale
                let delta = stepVector(angle: angle, length: len)
                let end = fitInDome(CGPoint(x: origin.x + delta.dx, y: origin.y + delta.dy), radialScale: 0.86)
                let control = fitInDome(CGPoint(
                    x: origin.x + (end.x - origin.x) * 0.48,
                    y: min(origin.y, end.y) - len * 0.20), radialScale: 0.90)
                let startW = baseThickness * 0.46
                let endW = max(1.1, startW * 0.58)

                branches.append(KkTreeBranch(
                    start: origin,
                    control: control,
                    end: end,
                    startWidth: startW,
                    endWidth: endW,
                    depth: 1,
                    isDrooping: false))

                canopyNodes.append(KkTreeCanopyNode(point: end, angle: angle, depth: 2, weight: 0.92, isDrooping: false))

                // Upper lift fork + graceful drooping outer spray from each lower bough.
                let liftAngle = -.pi / 2 + lateral.side * 0.84
                let liftLen = len * 0.56
                let liftEnd = fitInDome(CGPoint(x: end.x + cos(liftAngle) * liftLen, y: end.y + sin(liftAngle) * liftLen), radialScale: 0.95)
                let liftCtrl = fitInDome(CGPoint(
                    x: (end.x + liftEnd.x) * 0.5,
                    y: (end.y + liftEnd.y) * 0.5 - liftLen * 0.12), radialScale: 0.95)
                branches.append(KkTreeBranch(
                    start: end,
                    control: liftCtrl,
                    end: liftEnd,
                    startWidth: endW,
                    endWidth: max(0.9, endW * 0.58),
                    depth: 2,
                    isDrooping: false))
                canopyNodes.append(KkTreeCanopyNode(point: liftEnd, angle: liftAngle, depth: 3, weight: 0.95, isDrooping: false))

                addDroopingSpray(
                    from: end,
                    side: lateral.side,
                    length: len * (stageRaw == KkTreeStage.ancient.rawValue ? 0.62 : 0.52),
                    width: endW * 0.92,
                    depth: 2)
            }
        }

        // Fill the inner dome core on mature trees so foliage looks genuinely lush and full ("枝繁叶茂"),
        // while keeping the lower trunk and main fork readable beneath.
        if stageRaw >= KkTreeStage.leafy.rawValue {
            let coreOffsets: [(dx: CGFloat, dy: CGFloat, w: CGFloat)] = [
                (-0.34, -0.18, 1.05),
                (0.0, -0.28, 1.12),
                (0.34, -0.18, 1.05),
                (-0.22, 0.06, 0.96),
                (0.22, 0.06, 0.96),
                (0.0, -0.02, 1.02)
            ]
            for core in coreOffsets {
                let pt = fitInDome(CGPoint(
                    x: crownCenterX + crownHalfW * core.dx,
                    y: domeCenterY + domeHalfH * core.dy), radialScale: 0.88)
                canopyNodes.append(KkTreeCanopyNode(
                    point: pt,
                    angle: -.pi / 2 + core.dx * 0.9,
                    depth: maxDepth,
                    weight: core.w,
                    isDrooping: false))
            }
        }

        // Scale around the ground anchor, not around the sun. The original
        // complete dome remains intact and sits below the independent sky body.
        func treePoint(_ point: CGPoint) -> CGPoint {
            CGPoint(x: centerX + (point.x - centerX) * treeScale - size.width * 0.018,
                    y: groundY + (point.y - groundY) * treeScale)
        }
        return KkTreeSkeleton(
            viewport: CGRect(origin: .zero, size: size),
            rootPoint: treePoint(rootPoint),
            trunkTop: treePoint(trunkTop),
            baseThickness: baseThickness * treeScale,
            sun: sun,
            branches: branches.map { branch in
                KkTreeBranch(start: treePoint(branch.start), control: treePoint(branch.control), end: treePoint(branch.end),
                             startWidth: branch.startWidth * treeScale, endWidth: branch.endWidth * treeScale,
                             depth: branch.depth, isDrooping: branch.isDrooping)
            },
            canopyNodes: canopyNodes.map { node in
                KkTreeCanopyNode(point: treePoint(node.point), angle: node.angle, depth: node.depth,
                                 weight: node.weight, isDrooping: node.isDrooping)
            })
    }
}

struct KkSeededGenerator {
    private var state: UInt64

    init(seed: UInt64) {
        self.state = seed == 0 ? 0x9E3779B97F4A7C15 : seed
    }

    mutating func next() -> UInt64 {
        state &+= 0x9E3779B97F4A7C15
        var z = state
        z = (z ^ (z >> 30)) &* 0xBF58476D1CE4E5B9
        z = (z ^ (z >> 27)) &* 0x94D049BB133111EB
        return z ^ (z >> 31)
    }

    mutating func nextUnit() -> Double {
        Double(next() >> 11) / Double(1 << 53)
    }
}
