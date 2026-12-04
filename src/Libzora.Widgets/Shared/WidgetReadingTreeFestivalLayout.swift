import CoreGraphics
import Foundation

/// Semantic silhouettes, not variants of the same tiny dot/star decoration.
enum KkTreeFestivalMotif: Equatable, Hashable {
    case fireworks, pairedLanterns, heartGarland, lanternFestoon, weepingWillow
    case plantedSapling, wheatSheaf, wrappedZongzi, starStreamers, magpieBridge
    case moonAndOsmanthus, pennantGarland, chrysanthemums, pumpkinAndBat
    case harvestBasket, starAndBaubles
}

/// Canonical artwork bounds are independent of tree growth and foliage density.
/// All stages use the same recognizable motif; scaling preserves Small/Medium
/// proportions, while the complete crown and upper-right sun stay separate.
struct KkTreeFestivalScene: Equatable {
    let motif: KkTreeFestivalMotif
    let primaryBounds: CGRect

    static func forFestival(_ festival: KkTreeFestival) -> KkTreeFestivalScene? {
        let motif: KkTreeFestivalMotif
        let bounds: CGRect
        switch festival {
        case .none: return nil
        case .newYear:
            motif = .fireworks; bounds = CGRect(x: 17, y: 4, width: 64, height: 30)
        case .springFestival:
            motif = .pairedLanterns; bounds = CGRect(x: 16, y: 36, width: 99, height: 34)
        case .valentinesDay:
            motif = .heartGarland; bounds = CGRect(x: 23, y: 27, width: 77, height: 42)
        case .lanternFestival:
            motif = .lanternFestoon; bounds = CGRect(x: 17, y: 34, width: 96, height: 28)
        case .qingming:
            motif = .weepingWillow; bounds = CGRect(x: 15, y: 39, width: 37, height: 53)
        case .arborDay:
            motif = .plantedSapling; bounds = CGRect(x: 12, y: 82, width: 27, height: 32)
        case .laborDay:
            motif = .wheatSheaf; bounds = CGRect(x: 12, y: 80, width: 28, height: 34)
        case .dragonBoat:
            motif = .wrappedZongzi; bounds = CGRect(x: 17, y: 39, width: 23, height: 33)
        case .independenceDay:
            motif = .starStreamers; bounds = CGRect(x: 17, y: 7, width: 67, height: 30)
        case .qixi:
            motif = .magpieBridge; bounds = CGRect(x: 20, y: 8, width: 69, height: 29)
        case .midAutumn:
            motif = .moonAndOsmanthus; bounds = CGRect(x: 104, y: 3, width: 25, height: 25)
        case .nationalDay:
            motif = .pennantGarland; bounds = CGRect(x: 19, y: 31, width: 91, height: 35)
        case .doubleNinth:
            motif = .chrysanthemums; bounds = CGRect(x: 16, y: 59, width: 34, height: 34)
        case .halloween:
            motif = .pumpkinAndBat; bounds = CGRect(x: 13, y: 89, width: 29, height: 24)
        case .thanksgiving:
            motif = .harvestBasket; bounds = CGRect(x: 12, y: 90, width: 36, height: 24)
        case .christmas:
            motif = .starAndBaubles; bounds = CGRect(x: 25, y: 23, width: 76, height: 58)
        }
        return KkTreeFestivalScene(motif: motif, primaryBounds: bounds)
    }

    func mappedBounds(in size: CGSize) -> CGRect {
        let viewport = KkTreeSkeleton.viewport(in: size)
        return CGRect(origin: viewport.map(primaryBounds.origin),
                      size: CGSize(width: primaryBounds.width * viewport.scale, height: primaryBounds.height * viewport.scale))
    }
}
