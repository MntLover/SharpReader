import Foundation

/// Recessive atmospheric cues only. The tree's own phenology carries the main
/// seasonal difference; no detached leaves, flowers, twigs or weather badges.
struct KkTreeSolarTermScene: Equatable {
    let rainCount: Int
    let breezeCount: Int
    let fallingLeafCount: Int
    let grassCount: Int
    let wheatCount: Int
    let snowCount: Int
    let shadowLength: Double

    init(term: KkTreeSolarTerm) {
        let values: (Int, Int, Int, Int, Int, Int, Double)
        switch term {
        case .minorCold: values = (0, 1, 0, 0, 0, 2, 0)
        case .majorCold: values = (0, 0, 0, 0, 0, 6, 0)
        case .startOfSpring: values = (0, 0, 0, 2, 0, 0, 0)
        case .rainWater: values = (5, 0, 0, 2, 0, 0, 0)
        case .awakeningOfInsects: values = (0, 1, 0, 3, 0, 0, 0)
        case .springEquinox: values = (0, 0, 0, 4, 0, 0, 0)
        case .clearAndBright: values = (3, 1, 0, 4, 0, 0, 0)
        case .grainRain: values = (7, 0, 0, 5, 0, 0, 0)
        case .startOfSummer: values = (0, 0, 0, 6, 0, 0, 0)
        case .grainFull: values = (0, 0, 0, 4, 2, 0, 0)
        case .grainInEar: values = (0, 0, 0, 3, 4, 0, 0)
        case .summerSolstice: values = (0, 0, 0, 3, 0, 0, 0.28)
        case .minorHeat: values = (0, 0, 0, 4, 0, 0, 0.14)
        case .majorHeat: values = (0, 2, 0, 2, 0, 0, 0.10)
        case .startOfAutumn: values = (0, 0, 1, 0, 0, 0, 0)
        case .endOfHeat: values = (0, 1, 2, 0, 0, 0, 0)
        case .whiteDew: values = (0, 0, 1, 2, 0, 0, 0)
        case .autumnEquinox: values = (0, 0, 4, 0, 0, 0, 0)
        case .coldDew: values = (0, 1, 1, 0, 0, 0, 0)
        case .frostDescent: values = (0, 0, 2, 0, 0, 0, 0)
        case .startOfWinter: values = (0, 1, 1, 0, 0, 0, 0)
        case .minorSnow: values = (0, 0, 0, 0, 0, 3, 0)
        case .majorSnow: values = (0, 0, 0, 0, 0, 9, 0)
        case .winterSolstice: values = (0, 0, 0, 0, 0, 2, 0.18)
        }
        rainCount = values.0
        breezeCount = values.1
        fallingLeafCount = values.2
        grassCount = values.3
        wheatCount = values.4
        snowCount = values.5
        shadowLength = values.6
    }
}

extension KkTreeSolarTerm {
    /// Start of Autumn is still mostly green; gold and copper arrive in stages.
    /// Full-color only. Monochrome keeps the distinct tree silhouettes.
    var autumnGoldFraction: Double? {
        switch self {
        case .startOfAutumn: return 0.18
        case .endOfHeat: return 0.38
        case .whiteDew: return 0.58
        case .autumnEquinox: return 0.82
        case .coldDew, .frostDescent: return 1
        default: return nil
        }
    }
}
