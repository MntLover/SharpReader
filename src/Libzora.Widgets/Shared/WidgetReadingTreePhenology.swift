import Foundation

/// Calendar-driven foliage, independent of the cumulative reading growth model.
/// Retention changes the visible crown, not the skeleton, stage, or book accents.
struct KkTreePhenology: Equatable, Hashable {
    let foliageRetention: Double
    let leafScale: Double
    let leafAspect: Double
    let leafTilt: Double
    let budCount: Int
    let flowerCount: Int
    let snowCover: Double
    let frost: Double

    static let evergreen = KkTreePhenology(
        foliageRetention: 1, leafScale: 1, leafAspect: 0.52, leafTilt: 0,
        budCount: 0, flowerCount: 0, snowCover: 0, frost: 0)

    init(foliageRetention: Double, leafScale: Double, leafAspect: Double = 0.52,
         leafTilt: Double = 0, budCount: Int = 0, flowerCount: Int = 0,
         snowCover: Double = 0, frost: Double = 0) {
        self.foliageRetention = foliageRetention
        self.leafScale = leafScale
        self.leafAspect = leafAspect
        self.leafTilt = leafTilt
        self.budCount = budCount
        self.flowerCount = flowerCount
        self.snowCover = snowCover
        self.frost = frost
    }

    func retainsFoliage(at nodeIndex: Int) -> Bool {
        guard nodeIndex >= 0 else { return false }
        var mask = KkSeededGenerator(seed: UInt64(nodeIndex) &* 0x9E3779B97F4A7C15 &+ 0x5068656E6F)
        return mask.nextUnit() <= foliageRetention
    }

    static func seasonal(_ season: KkTreeSeason) -> KkTreePhenology {
        switch season {
        case .spring:
            return KkTreeSolarTerm.springEquinox.phenology
        case .summer:
            return KkTreeSolarTerm.summerSolstice.phenology
        case .autumn:
            return KkTreeSolarTerm.autumnEquinox.phenology
        case .winter:
            return KkTreeSolarTerm.majorSnow.phenology
        }
    }
}

extension KkTreeSolarTerm {
    var season: KkTreeSeason {
        switch rawValue {
        case 2...7: return .spring
        case 8...13: return .summer
        case 14...19: return .autumn
        default: return .winter
        }
    }

    /// Each term has a distinct, visible combination, including in monochrome.
    /// Small leaf buds become a summer canopy, then shed back to winter branches.
    var phenology: KkTreePhenology {
        switch self {
        case .minorCold:
            return KkTreePhenology(foliageRetention: 0.08, leafScale: 0.58, leafAspect: 0.38,
                                  leafTilt: 0.22, snowCover: 0.38, frost: 0.55)
        case .majorCold:
            return KkTreePhenology(foliageRetention: 0.04, leafScale: 0.54, leafAspect: 0.36,
                                  leafTilt: 0.26, snowCover: 0.82, frost: 0.85)
        case .startOfSpring:
            return KkTreePhenology(foliageRetention: 0.12, leafScale: 0.55, leafAspect: 0.42,
                                  leafTilt: -0.16, budCount: 4)
        case .rainWater:
            return KkTreePhenology(foliageRetention: 0.28, leafScale: 0.66, leafAspect: 0.44,
                                  leafTilt: -0.13, budCount: 5)
        case .awakeningOfInsects:
            return KkTreePhenology(foliageRetention: 0.40, leafScale: 0.72, leafAspect: 0.46,
                                  leafTilt: -0.10, budCount: 6, flowerCount: 2)
        case .springEquinox:
            return KkTreePhenology(foliageRetention: 0.52, leafScale: 0.76, leafAspect: 0.48,
                                  leafTilt: -0.07, budCount: 2, flowerCount: 7)
        case .clearAndBright:
            return KkTreePhenology(foliageRetention: 0.70, leafScale: 0.95, leafAspect: 0.32,
                                  leafTilt: 0.05, budCount: 2, flowerCount: 3)
        case .grainRain:
            return KkTreePhenology(foliageRetention: 0.84, leafScale: 0.88, leafAspect: 0.50,
                                  leafTilt: 0.02, flowerCount: 3)
        case .startOfSummer:
            return KkTreePhenology(foliageRetention: 0.90, leafScale: 1.04, leafAspect: 0.65,
                                  leafTilt: -0.02)
        case .grainFull:
            return KkTreePhenology(foliageRetention: 1.00, leafScale: 1.07, leafAspect: 0.54,
                                  leafTilt: -0.01)
        case .grainInEar:
            return KkTreePhenology(foliageRetention: 1.00, leafScale: 1.10, leafAspect: 0.56,
                                  leafTilt: 0.02)
        case .summerSolstice:
            return KkTreePhenology(foliageRetention: 1.00, leafScale: 1.12, leafAspect: 0.58,
                                  leafTilt: 0.04)
        case .minorHeat:
            return KkTreePhenology(foliageRetention: 0.98, leafScale: 1.08, leafAspect: 0.56,
                                  leafTilt: 0.08)
        case .majorHeat:
            return KkTreePhenology(foliageRetention: 0.92, leafScale: 1.02, leafAspect: 0.54,
                                  leafTilt: 0.12)
        case .startOfAutumn:
            return KkTreePhenology(foliageRetention: 0.90, leafScale: 1.04, leafAspect: 0.58,
                                  leafTilt: 0.05)
        case .endOfHeat:
            return KkTreePhenology(foliageRetention: 0.82, leafScale: 0.98, leafAspect: 0.60,
                                  leafTilt: 0.09)
        case .whiteDew:
            return KkTreePhenology(foliageRetention: 0.76, leafScale: 0.94, leafAspect: 0.60,
                                  leafTilt: 0.12)
        case .autumnEquinox:
            return KkTreePhenology(foliageRetention: 0.58, leafScale: 0.89, leafAspect: 0.62,
                                  leafTilt: 0.15)
        case .coldDew:
            return KkTreePhenology(foliageRetention: 0.38, leafScale: 0.75, leafAspect: 0.50,
                                  leafTilt: 0.20, frost: 0.12)
        case .frostDescent:
            return KkTreePhenology(foliageRetention: 0.20, leafScale: 0.65, leafAspect: 0.46,
                                  leafTilt: 0.24, frost: 0.70)
        case .startOfWinter:
            return KkTreePhenology(foliageRetention: 0.18, leafScale: 0.64, leafAspect: 0.44,
                                  leafTilt: 0.25, frost: 0.32)
        case .minorSnow:
            return KkTreePhenology(foliageRetention: 0.12, leafScale: 0.60, leafAspect: 0.42,
                                  leafTilt: 0.23, snowCover: 0.24, frost: 0.38)
        case .majorSnow:
            return KkTreePhenology(foliageRetention: 0.02, leafScale: 0.56, leafAspect: 0.38,
                                  leafTilt: 0.25, snowCover: 1.00, frost: 0.65)
        case .winterSolstice:
            return KkTreePhenology(foliageRetention: 0.07, leafScale: 0.58, leafAspect: 0.40,
                                  leafTilt: 0.22, snowCover: 0.55, frost: 0.72)
        }
    }
}

extension KkTreeAtmosphere {
    var phenology: KkTreePhenology {
        guard enabled else { return .evergreen }
        return solarTerm?.phenology ?? .seasonal(season)
    }

    var snowCover: Double {
        guard enabled else { return 0 }
        return festivals.contains(.christmas) ? max(0.80, phenology.snowCover) : phenology.snowCover
    }
}
