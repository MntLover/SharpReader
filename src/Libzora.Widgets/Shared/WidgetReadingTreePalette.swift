import SwiftUI

// MARK: - Palette

struct TreePalette {
    let trunk: Color
    let faintInk: Color
    let groundLine: Color
    let groundWash: Color
    let leafDark: Color
    let leafMid: Color
    let leafLight: Color
    let budTip: Color
    let blossom: Color
    let blossomCore: Color
    let blossomStamen: Color
    let youngFruitLight: Color
    let youngFruit: Color
    let youngFruitBorder: Color
    let ripeningBase: Color
    let ripeningAmber: Color
    let ripeningBlush: Color
    let ripeningBorder: Color
    let fruitSun: Color
    let fruit: Color
    let fruitBorder: Color
    let fruitHighlight: Color
    let heirloomSun: Color
    let heirloomDeep: Color
    let heirloomBorder: Color
    let celestialHalo: Color
    let celestialCore: Color
    let fullMoonCore: Color
    let paperHighlight: Color
    let birdBody: Color
    let birdWing: Color
    let birdTail: Color
    let birdBeak: Color
    let soundWave: Color
    let snowAccent: Color
    let festiveRed: Color
    let festiveGold: Color
    let festiveBlue: Color

    init(scheme: ColorScheme, isFullColor: Bool, atmosphere: KkTreeAtmosphere = .standard) {
        if !isFullColor {
            trunk = Color.primary.opacity(0.86)
            faintInk = Color.primary.opacity(0.45)
            groundLine = Color.primary.opacity(0.55)
            groundWash = Color.primary.opacity(0.08)
            leafDark = Color.primary.opacity(0.42)
            leafMid = Color.primary.opacity(0.30)
            leafLight = Color.primary.opacity(0.20)
            budTip = Color.primary.opacity(0.62)
            blossom = Color.primary.opacity(0.55)
            blossomCore = Color.primary.opacity(0.90)
            blossomStamen = Color.primary.opacity(0.70)
            youngFruitLight = Color.primary.opacity(0.36)
            youngFruit = Color.primary.opacity(0.52)
            youngFruitBorder = Color.primary.opacity(0.75)
            ripeningBase = Color.primary.opacity(0.56)
            ripeningAmber = Color.primary.opacity(0.68)
            ripeningBlush = Color.primary.opacity(0.76)
            ripeningBorder = Color.primary.opacity(0.84)
            fruitSun = Color.primary.opacity(0.72)
            fruit = Color.primary.opacity(0.88)
            fruitBorder = Color.primary.opacity(0.95)
            fruitHighlight = Color.primary.opacity(0.25)
            heirloomSun = Color.primary.opacity(0.80)
            heirloomDeep = Color.primary.opacity(0.95)
            heirloomBorder = Color.primary.opacity(0.98)
            celestialHalo = scheme == .dark ? Color.primary.opacity(0.14) : Color.primary.opacity(0.12)
            celestialCore = scheme == .dark ? Color.primary.opacity(0.65) : Color.primary.opacity(0.30)
            fullMoonCore = Color.primary.opacity(0.45)
            paperHighlight = Color.primary.opacity(0.28)
            birdBody = Color.primary.opacity(0.76)
            birdWing = Color.primary.opacity(0.42)
            birdTail = Color.primary.opacity(0.65)
            birdBeak = Color.primary.opacity(0.88)
            soundWave = Color.primary.opacity(0.58)
            snowAccent = Color.primary.opacity(0.35)
            festiveRed = Color.primary.opacity(0.72)
            festiveGold = Color.primary.opacity(0.52)
            festiveBlue = Color.primary.opacity(0.60)
            return
        }

        let isDark = scheme == .dark
        let seasonalLeaves: (Color, Color, Color)
        if !atmosphere.enabled {
            seasonalLeaves = isDark
                ? (
                    Color(red: 0.34, green: 0.50, blue: 0.39).opacity(0.88),
                    Color(red: 0.46, green: 0.62, blue: 0.50).opacity(0.86),
                    Color(red: 0.59, green: 0.73, blue: 0.61).opacity(0.84)
                )
                : (
                    Color(red: 0.28, green: 0.43, blue: 0.33).opacity(0.88),
                    Color(red: 0.40, green: 0.55, blue: 0.44).opacity(0.86),
                    Color(red: 0.54, green: 0.67, blue: 0.56).opacity(0.84)
                )
        } else {
            switch atmosphere.season {
            case .spring:
                seasonalLeaves = isDark
                    ? (
                        Color(red: 0.36, green: 0.56, blue: 0.38).opacity(0.88),
                        Color(red: 0.52, green: 0.70, blue: 0.48).opacity(0.86),
                        Color(red: 0.69, green: 0.80, blue: 0.58).opacity(0.84)
                    )
                    : (
                        Color(red: 0.31, green: 0.50, blue: 0.33).opacity(0.88),
                        Color(red: 0.46, green: 0.65, blue: 0.44).opacity(0.86),
                        Color(red: 0.63, green: 0.77, blue: 0.56).opacity(0.84)
                    )
            case .summer:
                seasonalLeaves = isDark
                    ? (
                        Color(red: 0.34, green: 0.50, blue: 0.39).opacity(0.88),
                        Color(red: 0.46, green: 0.62, blue: 0.50).opacity(0.86),
                        Color(red: 0.59, green: 0.73, blue: 0.61).opacity(0.84)
                    )
                    : (
                        Color(red: 0.28, green: 0.43, blue: 0.33).opacity(0.88),
                        Color(red: 0.40, green: 0.55, blue: 0.44).opacity(0.86),
                        Color(red: 0.54, green: 0.67, blue: 0.56).opacity(0.84)
                    )
            case .autumn:
                seasonalLeaves = isDark
                    ? (
                        Color(red: 0.66, green: 0.38, blue: 0.22).opacity(0.88),
                        Color(red: 0.82, green: 0.54, blue: 0.25).opacity(0.86),
                        Color(red: 0.90, green: 0.71, blue: 0.34).opacity(0.84)
                    )
                    : (
                        Color(red: 0.58, green: 0.31, blue: 0.16).opacity(0.88),
                        Color(red: 0.76, green: 0.47, blue: 0.19).opacity(0.86),
                        Color(red: 0.86, green: 0.65, blue: 0.26).opacity(0.84)
                    )
            case .winter:
                seasonalLeaves = isDark
                    ? (
                        Color(red: 0.24, green: 0.38, blue: 0.35).opacity(0.88),
                        Color(red: 0.34, green: 0.48, blue: 0.45).opacity(0.86),
                        Color(red: 0.48, green: 0.60, blue: 0.58).opacity(0.84)
                    )
                    : (
                        Color(red: 0.20, green: 0.33, blue: 0.31).opacity(0.88),
                        Color(red: 0.31, green: 0.44, blue: 0.41).opacity(0.86),
                        Color(red: 0.45, green: 0.56, blue: 0.54).opacity(0.84)
                    )
            }
        }

        if let gold = atmosphere.enabled ? atmosphere.solarTerm?.autumnGoldFraction : nil {
            // Autumn moves from mostly green to gold instead of instantly using
            // the same orange for all six terms. Silhouettes remain the fallback
            // in monochrome (handled above without any hue dependence).
            let greens: [(Double, Double, Double)] = isDark
                ? [(0.34, 0.50, 0.39), (0.46, 0.62, 0.50), (0.59, 0.73, 0.61)]
                : [(0.28, 0.43, 0.33), (0.40, 0.55, 0.44), (0.54, 0.67, 0.56)]
            let golds: [(Double, Double, Double)] = isDark
                ? [(0.66, 0.38, 0.22), (0.82, 0.54, 0.25), (0.90, 0.71, 0.34)]
                : [(0.58, 0.31, 0.16), (0.76, 0.47, 0.19), (0.86, 0.65, 0.26)]
            func blend(_ index: Int) -> Color {
                let a = greens[index], b = golds[index]
                return Color(red: a.0 + (b.0 - a.0) * gold,
                             green: a.1 + (b.1 - a.1) * gold,
                             blue: a.2 + (b.2 - a.2) * gold).opacity(0.88 - Double(index) * 0.02)
            }
            leafDark = blend(0)
            leafMid = blend(1)
            leafLight = blend(2)
        } else {
            leafDark = seasonalLeaves.0
            leafMid = seasonalLeaves.1
            leafLight = seasonalLeaves.2
        }

        if isDark {
            trunk = Color(red: 0.78, green: 0.76, blue: 0.71)
            faintInk = KkTheme.faintInk(scheme)
            groundLine = Color.white.opacity(0.28)
            groundWash = Color.white.opacity(0.05)
            budTip = Color(red: 0.96, green: 0.72, blue: 0.72).opacity(0.98)
            blossom = Color(red: 0.98, green: 0.90, blue: 0.87).opacity(0.98)
            blossomCore = Color(red: 0.90, green: 0.65, blue: 0.36)
            blossomStamen = Color(red: 1.00, green: 0.87, blue: 0.54)
            youngFruitLight = Color(red: 0.80, green: 0.90, blue: 0.44)
            youngFruit = Color(red: 0.57, green: 0.75, blue: 0.32)
            youngFruitBorder = Color(red: 0.32, green: 0.48, blue: 0.18).opacity(0.85)
            ripeningBase = Color(red: 0.86, green: 0.80, blue: 0.34)
            ripeningAmber = Color(red: 0.95, green: 0.70, blue: 0.32)
            ripeningBlush = Color(red: 0.94, green: 0.52, blue: 0.32)
            ripeningBorder = Color(red: 0.65, green: 0.41, blue: 0.22).opacity(0.75)
            fruitSun = Color(red: 0.94, green: 0.52, blue: 0.36)
            fruit = Color(red: 0.83, green: 0.37, blue: 0.25)
            fruitBorder = Color(red: 0.62, green: 0.25, blue: 0.17).opacity(0.80)
            fruitHighlight = Color(red: 0.99, green: 0.84, blue: 0.73).opacity(0.78)
            heirloomSun = Color(red: 0.95, green: 0.71, blue: 0.34)
            heirloomDeep = Color(red: 0.77, green: 0.36, blue: 0.24)
            heirloomBorder = Color(red: 0.56, green: 0.26, blue: 0.16).opacity(0.85)
            celestialHalo = Color(red: 0.84, green: 0.88, blue: 0.96).opacity(0.18)
            celestialCore = Color(red: 0.96, green: 0.94, blue: 0.84).opacity(0.90)
            fullMoonCore = Color(red: 0.98, green: 0.93, blue: 0.74).opacity(0.94)
            paperHighlight = Color(red: 0.12, green: 0.12, blue: 0.12).opacity(0.65)
            birdBody = Color(red: 0.44, green: 0.68, blue: 0.74)
            birdWing = Color(red: 0.88, green: 0.83, blue: 0.71).opacity(0.82)
            birdTail = Color(red: 0.32, green: 0.54, blue: 0.60)
            birdBeak = Color(red: 0.95, green: 0.72, blue: 0.34)
            soundWave = Color(red: 0.58, green: 0.80, blue: 0.82)
            snowAccent = Color(red: 0.92, green: 0.95, blue: 0.99)
            festiveRed = Color(red: 0.88, green: 0.30, blue: 0.24)
            festiveGold = Color(red: 0.96, green: 0.78, blue: 0.36)
            festiveBlue = Color(red: 0.42, green: 0.64, blue: 0.92)
        } else {
            trunk = Color(red: 0.18, green: 0.16, blue: 0.14)
            faintInk = KkTheme.faintInk(scheme)
            groundLine = Color.black.opacity(0.26)
            groundWash = Color.black.opacity(0.04)
            budTip = Color(red: 0.92, green: 0.60, blue: 0.60).opacity(0.98)
            blossom = Color(red: 0.98, green: 0.88, blue: 0.85).opacity(0.98)
            blossomCore = Color(red: 0.86, green: 0.54, blue: 0.26)
            blossomStamen = Color(red: 0.99, green: 0.80, blue: 0.38)
            youngFruitLight = Color(red: 0.76, green: 0.88, blue: 0.38)
            youngFruit = Color(red: 0.51, green: 0.70, blue: 0.26)
            youngFruitBorder = Color(red: 0.28, green: 0.44, blue: 0.14).opacity(0.84)
            ripeningBase = Color(red: 0.84, green: 0.78, blue: 0.30)
            ripeningAmber = Color(red: 0.94, green: 0.66, blue: 0.26)
            ripeningBlush = Color(red: 0.90, green: 0.45, blue: 0.26)
            ripeningBorder = Color(red: 0.60, green: 0.34, blue: 0.17).opacity(0.70)
            fruitSun = Color(red: 0.90, green: 0.43, blue: 0.27)
            fruit = Color(red: 0.75, green: 0.27, blue: 0.18)
            fruitBorder = Color(red: 0.52, green: 0.18, blue: 0.11).opacity(0.72)
            fruitHighlight = Color(red: 0.99, green: 0.84, blue: 0.74).opacity(0.88)
            heirloomSun = Color(red: 0.91, green: 0.64, blue: 0.25)
            heirloomDeep = Color(red: 0.70, green: 0.27, blue: 0.17)
            heirloomBorder = Color(red: 0.49, green: 0.19, blue: 0.11).opacity(0.78)
            celestialHalo = Color(red: 0.88, green: 0.70, blue: 0.38).opacity(0.22)
            celestialCore = Color(red: 0.90, green: 0.68, blue: 0.32).opacity(0.62)
            fullMoonCore = Color(red: 0.96, green: 0.83, blue: 0.46).opacity(0.82)
            paperHighlight = Color.white.opacity(0.55)
            birdBody = Color(red: 0.28, green: 0.51, blue: 0.58)
            birdWing = Color(red: 0.85, green: 0.79, blue: 0.64).opacity(0.88)
            birdTail = Color(red: 0.21, green: 0.40, blue: 0.47)
            birdBeak = Color(red: 0.89, green: 0.57, blue: 0.24)
            soundWave = Color(red: 0.28, green: 0.52, blue: 0.58)
            snowAccent = Color(red: 0.94, green: 0.96, blue: 0.99)
            festiveRed = Color(red: 0.78, green: 0.20, blue: 0.16)
            festiveGold = Color(red: 0.89, green: 0.66, blue: 0.22)
            festiveBlue = Color(red: 0.20, green: 0.41, blue: 0.73)
        }
    }
}
