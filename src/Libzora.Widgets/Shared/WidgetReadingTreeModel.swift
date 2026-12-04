import CoreGraphics
import Foundation

/// Cumulative growth stage of the reading tree, aligned with long-term
/// cumulative reading time.
enum KkTreeStage: Int, CaseIterable, Equatable {
    case seed = 0
    case sprout = 1
    case seedling = 2
    case sapling = 3
    case leafy = 4
    case lush = 5
    case ancient = 6

    /// Minimum cumulative reading seconds required to enter this stage.
    var minimumSeconds: Int64 {
        switch self {
        case .seed: return 0
        case .sprout: return 1
        case .seedling: return 3_600        // 1 hr
        case .sapling: return 18_000        // 5 hr
        case .leafy: return 72_000          // 20 hr
        case .lush: return 216_000          // 60 hr
        case .ancient: return 648_000       // 180 hr
        }
    }

    var next: KkTreeStage? {
        KkTreeStage(rawValue: rawValue + 1)
    }

    var chineseTitle: String {
        switch self {
        case .seed: return "埋下书种"
        case .sprout: return "破土萌芽"
        case .seedling: return "青枝幼苗"
        case .sapling: return "小树初成"
        case .leafy: return "亭亭如盖"
        case .lush: return "枝繁叶茂"
        case .ancient: return "参天古木"
        }
    }

    var englishTitle: String {
        switch self {
        case .seed: return "Seed"
        case .sprout: return "Sprout"
        case .seedling: return "Seedling"
        case .sapling: return "Sapling"
        case .leafy: return "Canopy"
        case .lush: return "Flourishing"
        case .ancient: return "Ancient Tree"
        }
    }

    func title(for language: WidgetLanguage = WidgetLocalization.current) -> String {
        switch (language, self) {
        case (.zhCN, _): return chineseTitle
        case (.zhHant, .seed): return "埋下書種"
        case (.zhHant, .sprout): return "破土萌芽"
        case (.zhHant, .seedling): return "青枝幼苗"
        case (.zhHant, .sapling): return "小樹初成"
        case (.zhHant, .leafy): return "亭亭如蓋"
        case (.zhHant, .lush): return "枝繁葉茂"
        case (.zhHant, .ancient): return "參天古木"
        case (.jaJP, .seed): return "本の種"
        case (.jaJP, .sprout): return "芽生え"
        case (.jaJP, .seedling): return "若芽"
        case (.jaJP, .sapling): return "若木"
        case (.jaJP, .leafy): return "青葉の木"
        case (.jaJP, .lush): return "茂る木"
        case (.jaJP, .ancient): return "大樹"
        case (.deDE, .seed): return "Samen"
        case (.deDE, .sprout): return "Keim"
        case (.deDE, .seedling): return "Setzling"
        case (.deDE, .sapling): return "Schössling"
        case (.deDE, .leafy): return "Krone"
        case (.deDE, .lush): return "Üppig"
        case (.deDE, .ancient): return "Alter Baum"
        case (.frFR, .seed): return "Graine"
        case (.frFR, .sprout): return "Pousse"
        case (.frFR, .seedling): return "Jeune plant"
        case (.frFR, .sapling): return "Arbuste"
        case (.frFR, .leafy): return "Canopée"
        case (.frFR, .lush): return "Florissant"
        case (.frFR, .ancient): return "Arbre ancien"
        case (.koKR, .seed): return "씨앗"
        case (.koKR, .sprout): return "새싹"
        case (.koKR, .seedling): return "어린나무"
        case (.koKR, .sapling): return "묘목"
        case (.koKR, .leafy): return "푸른 나무"
        case (.koKR, .lush): return "울창한 나무"
        case (.koKR, .ancient): return "고목"
        case (.esES, .seed): return "Semilla"
        case (.esES, .sprout): return "Brote"
        case (.esES, .seedling): return "Plántula"
        case (.esES, .sapling): return "Retoño"
        case (.esES, .leafy): return "Copa"
        case (.esES, .lush): return "Frondoso"
        case (.esES, .ancient): return "Árbol milenario"
        case (.itIT, .seed): return "Seme"
        case (.itIT, .sprout): return "Germoglio"
        case (.itIT, .seedling): return "Piantina"
        case (.itIT, .sapling): return "Alberello"
        case (.itIT, .leafy): return "Chioma"
        case (.itIT, .lush): return "Rigoglioso"
        case (.itIT, .ancient): return "Albero antico"
        case (.ptBR, .seed): return "Semente"
        case (.ptBR, .sprout): return "Broto"
        case (.ptBR, .seedling): return "Muda"
        case (.ptBR, .sapling): return "Arbusto"
        case (.ptBR, .leafy): return "Copa"
        case (.ptBR, .lush): return "Viçosa"
        case (.ptBR, .ancient): return "Árvore anciã"
        default: return englishTitle
        }
    }

    /// Recursive branching depth for procedural trunk/branch generation.
    var branchDepth: Int {
        switch self {
        case .seed, .sprout: return 0
        case .seedling: return 2
        case .sapling: return 3
        case .leafy: return 4
        case .lush: return 4
        case .ancient: return 5
        }
    }

    static func stage(forTotalSeconds seconds: Int64) -> KkTreeStage {
        let clamped = max(0, seconds)
        var current: KkTreeStage = .seed
        for candidate in allCases where clamped >= candidate.minimumSeconds {
            current = candidate
        }
        return current
    }
}

/// Botanical stage of a single flower or fruit accent on the reading tree,
/// evolving from bud -> blossom -> young green fruit -> ripening fruit -> ripe fruit.
enum KkTreeAccentKind: Int, CaseIterable, Equatable {
    case bud = 0
    case blossom = 1
    case youngFruit = 2
    case ripeningFruit = 3
    case ripeFruit = 4
    case heirloomFruit = 5

    var isBlossomLike: Bool {
        self == .bud || self == .blossom
    }

    var isFruitLike: Bool {
        !isBlossomLike
    }
}

/// One flower or fruit ornament anchored on the canopy.
struct KkTreeAccent: Equatable {
    let kind: KkTreeAccentKind
    /// 0...1 fine maturity progress within the kind.
    let maturity: Double
    /// Marks a freshly formed young fruit accompanied by drifting fallen petals.
    let hasDriftingPetal: Bool
}

/// Seasonal palette mode for the Reading Tree widget, rendered purely with
/// vector colors and shapes (no image assets).
enum KkTreeSeason: Equatable, CaseIterable {
    case spring
    case summer
    case autumn
    case winter

    static func resolve(for date: Date, calendar: Calendar = Calendar(identifier: .gregorian)) -> KkTreeSeason {
        KkTreeSolarTerm.resolve(for: date, calendar: calendar).season
    }
}

/// Calendar festival decorations layered subtly onto the Reading Tree canvas,
/// covering major Chinese and US holidays using pure vector shapes.
enum KkTreeFestival: Equatable, CaseIterable, Hashable {
    case none
    case newYear
    case valentinesDay
    case springFestival
    case lanternFestival
    case qingming
    case dragonBoat
    case independenceDay
    case qixi
    case midAutumn
    case nationalDay
    case doubleNinth
    case halloween
    case thanksgiving
    case christmas
    case arborDay
    case laborDay

    static func resolve(
        for date: Date,
        gregorian: Calendar = Calendar(identifier: .gregorian),
        chinese: Calendar = Calendar(identifier: .chinese)
    ) -> KkTreeFestival {
        resolveAll(for: date, gregorian: gregorian, chinese: chinese).first ?? .none
    }

    /// Lunar and Gregorian celebrations can share a day (e.g. Mid-Autumn and
    /// National Day in 2020). Keep both layers instead of silently losing one.
    static func resolveAll(
        for date: Date,
        gregorian: Calendar = Calendar(identifier: .gregorian),
        chinese: Calendar = Calendar(identifier: .chinese)
    ) -> [KkTreeFestival] {
        let gYear = gregorian.component(.year, from: date)
        let gMonth = gregorian.component(.month, from: date)
        let gDay = gregorian.component(.day, from: date)
        var result: [KkTreeFestival] = []
        let lMonth = chinese.component(.month, from: date)
        let lDay = chinese.component(.day, from: date)
        let isLeapMonth = chinese.dateComponents([.month], from: date).isLeapMonth ?? false
        if !isLeapMonth {
            if (lMonth == 1 && (1...7).contains(lDay)) || (lMonth == 12 && lDay >= 29) {
                result.append(.springFestival)
            }
            if lMonth == 1 && lDay == 15 { result.append(.lanternFestival) }
            if lMonth == 5 && lDay == 5 { result.append(.dragonBoat) }
            if lMonth == 7 && lDay == 7 { result.append(.qixi) }
            if lMonth == 8 && lDay == 15 { result.append(.midAutumn) }
            if lMonth == 9 && lDay == 9 { result.append(.doubleNinth) }
        }
        if gMonth == 12 && (24...26).contains(gDay) { result.append(.christmas) }
        if gMonth == 1 && (1...3).contains(gDay) { result.append(.newYear) }
        if gMonth == 2 && gDay == 14 { result.append(.valentinesDay) }
        if gMonth == 3 && gDay == 12 { result.append(.arborDay) }
        if gMonth == 4 && gregorian.isDate(date, inSameDayAs:
            KkTreeSolarTerm.clearAndBright.startDate(in: gYear, calendar: gregorian)) {
            result.append(.qingming)
        }
        // Festive display windows, not an official workday/leave calendar.
        if gMonth == 5 && (1...5).contains(gDay) { result.append(.laborDay) }
        if gMonth == 7 && gDay == 4 { result.append(.independenceDay) }
        if gMonth == 10 && (1...7).contains(gDay) { result.append(.nationalDay) }
        if gMonth == 10 && gDay == 31 { result.append(.halloween) }
        if gMonth == 11
            && gregorian.component(.weekday, from: date) == 5
            && gregorian.component(.weekdayOrdinal, from: date) == 4 {
            result.append(.thanksgiving)
        }
        return result
    }
}

struct KkTreeAtmosphere: Equatable {
    let season: KkTreeSeason
    let festival: KkTreeFestival
    let festivals: [KkTreeFestival]
    let enabled: Bool
    let solarTerm: KkTreeSolarTerm?

    init(season: KkTreeSeason, festival: KkTreeFestival, enabled: Bool,
         solarTerm: KkTreeSolarTerm? = nil, festivals: [KkTreeFestival]? = nil) {
        self.season = season
        self.festival = festival
        self.festivals = festivals ?? (festival == .none ? [] : [festival])
        self.enabled = enabled
        self.solarTerm = solarTerm
    }

    static let standard = KkTreeAtmosphere(season: .summer, festival: .none, enabled: false)

    static func resolve(for date: Date, enabled: Bool = true,
                        calendar: Calendar = Calendar(identifier: .gregorian)) -> KkTreeAtmosphere {
        guard enabled else { return .standard }
        let term = KkTreeSolarTerm.resolve(for: date, calendar: calendar)
        var chinese = Calendar(identifier: .chinese)
        chinese.timeZone = calendar.timeZone
        let festivals = KkTreeFestival.resolveAll(for: date, gregorian: calendar, chinese: chinese)
        return KkTreeAtmosphere(
            season: term.season,
            festival: festivals.first ?? .none,
            enabled: true,
            solarTerm: term,
            festivals: festivals)
    }

    var showsWinterSnow: Bool {
        enabled && snowCover > 0
    }

    var showsFullMoon: Bool {
        enabled && festivals.contains(.midAutumn)
    }
}

/// Pure view-model derived from cumulative reading stats so both the widget
/// canvas and unit tests share exact growth calculations.
struct KkReadingTreeProfile: Equatable {
    static let maxRenderedFruits = 24
    static let maxRenderedBlossoms = 12

    let stage: KkTreeStage
    /// Continuous 0...1 progress within the current stage (1.0 when ancient).
    let stageProgress: Double
    /// Remaining seconds needed for the next stage, or nil at the highest stage.
    let remainingSecondsToNext: Int64?
    let totalSeconds: Int64
    let todaySeconds: Int64
    let totalListeningSeconds: Int64
    let todayListeningSeconds: Int64
    let streakDays: Int
    let booksFinished: Int
    let annotationCount: Int
    let atmosphere: KkTreeAtmosphere

    /// Visible fruits rendered on the tree, one per finished book up to the cap.
    let renderedFruits: Int
    /// Subtle blossom accents derived from notes and highlights.
    let renderedBlossoms: Int
    /// Continuous 0...1 foliage fullness used to modulate leaf density.
    let foliageDensity: Double
    /// Complete flower-and-fruit lifecycle accents rendered concurrently on the canopy ("花果同枝").
    let accents: [KkTreeAccent]

    var hasReadToday: Bool { todaySeconds > 0 }
    var hasListenedToday: Bool { todayListeningSeconds > 0 }
    var hasListeningHistory: Bool { totalListeningSeconds > 0 }
    var listeningBirdCount: Int {
        guard stage.rawValue >= KkTreeStage.seedling.rawValue, totalListeningSeconds > 0 else { return 0 }
        return totalListeningSeconds >= 36_000 ? 2 : 1
    }
    var isThriving: Bool { streakDays >= 3 }
    var nextStage: KkTreeStage? { stage.next }

    init(
        totalSeconds: Int64,
        todaySeconds: Int64,
        streakDays: Int,
        booksFinished: Int,
        annotationCount: Int,
        activeBookProgresses: [Double] = [],
        totalListeningSeconds: Int64 = 0,
        todayListeningSeconds: Int64 = 0,
        atmosphere: KkTreeAtmosphere = .standard
    ) {
        let safeTotal = max(0, totalSeconds)
        let safeToday = max(0, todaySeconds)
        let safeTotalListening = max(0, totalListeningSeconds)
        let safeTodayListening = max(0, todayListeningSeconds)
        let safeStreak = max(0, streakDays)
        let safeFinished = max(0, booksFinished)
        let safeAnnotations = max(0, annotationCount)

        let resolvedStage = KkTreeStage.stage(forTotalSeconds: safeTotal)
        self.stage = resolvedStage
        self.totalSeconds = safeTotal
        self.todaySeconds = safeToday
        self.totalListeningSeconds = safeTotalListening
        self.todayListeningSeconds = safeTodayListening
        self.streakDays = safeStreak
        self.booksFinished = safeFinished
        self.annotationCount = safeAnnotations
        self.atmosphere = atmosphere

        if let next = resolvedStage.next {
            let floor = resolvedStage.minimumSeconds
            let span = max(1, next.minimumSeconds - floor)
            let gained = max(0, safeTotal - floor)
            self.stageProgress = min(1, max(0, Double(gained) / Double(span)))
            self.remainingSecondsToNext = max(0, next.minimumSeconds - safeTotal)
        } else {
            self.stageProgress = 1
            self.remainingSecondsToNext = nil
        }

        let stageFruitCap: Int
        switch resolvedStage {
        case .seed: stageFruitCap = 0
        case .sprout: stageFruitCap = 2
        case .seedling: stageFruitCap = 6
        case .sapling: stageFruitCap = 12
        case .leafy: stageFruitCap = 18
        case .lush, .ancient: stageFruitCap = Self.maxRenderedFruits
        }
        self.renderedFruits = min(safeFinished, stageFruitCap)

        let stageBlossomCap: Int
        switch resolvedStage {
        case .seed, .sprout: stageBlossomCap = 0
        case .seedling: stageBlossomCap = 4
        case .sapling: stageBlossomCap = 6
        case .leafy: stageBlossomCap = 9
        case .lush, .ancient: stageBlossomCap = Self.maxRenderedBlossoms
        }
        self.renderedBlossoms = min(safeAnnotations / 3, stageBlossomCap)

        if resolvedStage.rawValue <= KkTreeStage.sprout.rawValue {
            self.foliageDensity = 0
        } else {
            let base = Double(resolvedStage.rawValue - KkTreeStage.seedling.rawValue) / 4.0
            let step = resolvedStage == .ancient ? 0.0 : (0.25 * self.stageProgress)
            self.foliageDensity = min(1, max(0.22, 0.22 + (base + step) * 0.78))
        }

        // Build "花果同枝" lifecycle accents from in-progress books + finished books + annotations.
        var builtAccents: [KkTreeAccent] = []
        if resolvedStage.rawValue >= KkTreeStage.seedling.rawValue {
            let activeLimit: Int
            switch resolvedStage {
            case .seedling: activeLimit = 3
            case .sapling: activeLimit = 5
            case .leafy: activeLimit = 6
            case .lush, .ancient: activeLimit = 8
            default: activeLimit = 0
            }

            let validProgresses = activeBookProgresses
                .filter { $0.isFinite && $0 > 0 && $0 < 100 }
                .prefix(activeLimit)

            var activeBlossomCount = 0
            for rawProgress in validProgresses {
                let p = min(99.9, max(0.1, rawProgress))
                if p < 25 {
                    builtAccents.append(KkTreeAccent(kind: .bud, maturity: p / 25.0, hasDriftingPetal: false))
                    activeBlossomCount += 1
                } else if p < 55 {
                    builtAccents.append(KkTreeAccent(kind: .blossom, maturity: (p - 25.0) / 30.0, hasDriftingPetal: false))
                    activeBlossomCount += 1
                } else if p < 80 {
                    let mat = (p - 55.0) / 25.0
                    builtAccents.append(KkTreeAccent(kind: .youngFruit, maturity: mat, hasDriftingPetal: p < 70))
                } else {
                    let mat = (p - 80.0) / 20.0
                    builtAccents.append(KkTreeAccent(kind: .ripeningFruit, maturity: mat, hasDriftingPetal: false))
                }
            }

            // Remaining annotation blossoms enrich the crown with buds and full blooms.
            let extraBlossoms = max(0, self.renderedBlossoms - activeBlossomCount)
            for idx in 0..<extraBlossoms {
                // Mix a subtle ratio of fresh buds among full blossoms for organic variety.
                let isBud = extraBlossoms >= 3 && (idx % 4 == 3)
                builtAccents.append(KkTreeAccent(
                    kind: isBud ? .bud : .blossom,
                    maturity: isBud ? 0.65 : 0.85,
                    hasDriftingPetal: false))
            }

            // Finished books hang as ripe fruits; on mature trees every 5th becomes a prized heirloom fruit.
            let allowHeirloom = resolvedStage.rawValue >= KkTreeStage.lush.rawValue
            for idx in 0..<self.renderedFruits {
                let isHeirloom = allowHeirloom && ((idx + 1) % 5 == 0)
                builtAccents.append(KkTreeAccent(
                    kind: isHeirloom ? .heirloomFruit : .ripeFruit,
                    maturity: 1.0,
                    hasDriftingPetal: false))
            }
        } else if resolvedStage == .sprout {
            for _ in 0..<self.renderedFruits {
                builtAccents.append(KkTreeAccent(kind: .ripeFruit, maturity: 1.0, hasDriftingPetal: false))
            }
        }
        self.accents = builtAccents
    }

    init(reading: KkReading, activeBookProgresses: [Double] = [], atmosphere: KkTreeAtmosphere = .standard) {
        self.init(
            totalSeconds: reading.totalSeconds,
            todaySeconds: reading.todaySeconds,
            streakDays: reading.streakDays,
            booksFinished: reading.booksFinished,
            annotationCount: reading.annotationCount,
            activeBookProgresses: activeBookProgresses,
            totalListeningSeconds: reading.safeTotalListeningSeconds,
            todayListeningSeconds: reading.safeTodayListeningSeconds,
            atmosphere: atmosphere)
    }

    init(snapshot: KkSnapshot, date: Date = Date(), isPreview: Bool = false) {
        let books = snapshot.continueBooks ?? (snapshot.continueReading.map { [$0] } ?? [])
        let atmosphere = KkTreeAtmosphere.resolve(for: date)
        let todaySec = isPreview
            ? snapshot.reading.todaySeconds
            : KkFormat.effectiveTodaySeconds(reading: snapshot.reading, generatedAt: snapshot.generatedAt, on: date)
        let streak = isPreview
            ? snapshot.reading.streakDays
            : KkFormat.effectiveStreakDays(reading: snapshot.reading, generatedAt: snapshot.generatedAt, on: date)
        self.init(
            totalSeconds: snapshot.reading.totalSeconds,
            todaySeconds: todaySec,
            streakDays: streak,
            booksFinished: snapshot.reading.booksFinished,
            annotationCount: snapshot.reading.annotationCount,
            activeBookProgresses: books.map(\.progress),
            totalListeningSeconds: snapshot.reading.safeTotalListeningSeconds,
            todayListeningSeconds: todaySec > 0 ? snapshot.reading.safeTodayListeningSeconds : 0,
            atmosphere: atmosphere)
    }

    func stageTitle(isChinese: Bool = KkFormat.isChinese) -> String {
        isChinese ? stage.chineseTitle : stage.englishTitle
    }

    func localizedStageTitle(_ language: WidgetLanguage = WidgetLocalization.current) -> String {
        stage.title(for: language)
    }

    func nextHint(isChinese: Bool = KkFormat.isChinese,
                  durationText: (Int64) -> String = KkFormat.duration) -> String {
        guard let next = nextStage, let remaining = remainingSecondsToNext else {
            return isChinese ? "长青不息" : "Evergreen"
        }
        let targetName = isChinese ? next.chineseTitle : next.englishTitle
        let formatted = durationText(remaining)
        return isChinese ? "距「\(targetName)」还差 \(formatted)" : "\(formatted) to \(targetName)"
    }

    func localizedNextHint(_ language: WidgetLanguage = WidgetLocalization.current) -> String {
        guard let next = nextStage, let remaining = remainingSecondsToNext else {
            return WidgetLocalization.evergreen(language)
        }
        let targetName = next.title(for: language)
        let formatted = KkFormat.duration(remaining, language: language)
        return WidgetLocalization.nextStageHint(formatted, target: targetName, language)
    }
}
