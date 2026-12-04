import Foundation

/// The 24 solar terms in Gregorian-year order, beginning with January's 小寒.
///
/// Boundaries are the *whole local civil day* containing the geocentric apparent
/// solar-longitude crossing, not the crossing instant or a fixed Beijing date.
/// Pass a Gregorian calendar with an explicit time zone for reproducible results.
///
/// The compact Meeus/VSOP87 model includes planetary perturbations, nutation,
/// aberration and TT-to-UT correction. Its intended accuracy is about one minute
/// in 1900...2100, not an observatory ephemeris. An event within that uncertainty
/// of local midnight can fall on an adjacent day; outside that range the model
/// and predicted delta-T are less reliable. No tables of fixed yearly dates,
/// current-time access, shared mutable cache, network requests or runtime I/O.
/// Sources: Meeus, Astronomical Algorithms, ch. 22, 25 and Appendix III;
/// https://eclipse.gsfc.nasa.gov/SEcat5/deltatpoly.html (delta-T).
enum KkTreeSolarTerm: Int, CaseIterable, Equatable, Hashable {
    case minorCold = 0              // 小寒, 285°
    case majorCold = 1              // 大寒
    case startOfSpring = 2          // 立春
    case rainWater = 3              // 雨水
    case awakeningOfInsects = 4     // 惊蛰
    case springEquinox = 5          // 春分, 0°
    case clearAndBright = 6         // 清明
    case grainRain = 7              // 谷雨
    case startOfSummer = 8          // 立夏
    case grainFull = 9              // 小满
    case grainInEar = 10            // 芒种
    case summerSolstice = 11        // 夏至, 90°
    case minorHeat = 12             // 小暑
    case majorHeat = 13             // 大暑
    case startOfAutumn = 14         // 立秋
    case endOfHeat = 15             // 处暑
    case whiteDew = 16              // 白露
    case autumnEquinox = 17         // 秋分, 180°
    case coldDew = 18               // 寒露
    case frostDescent = 19          // 霜降
    case startOfWinter = 20         // 立冬
    case minorSnow = 21             // 小雪
    case majorSnow = 22             // 大雪
    case winterSolstice = 23        // 冬至, 270°

    /// Returns the most recently begun term, inclusive of its entire boundary
    /// day. January 1 before 小寒 still belongs to last year's winter solstice.
    /// The supplied calendar must be Gregorian; its time zone is preserved.
    static func resolve(
        for date: Date,
        calendar: Calendar = Calendar(identifier: .gregorian)
    ) -> KkTreeSolarTerm {
        precondition(calendar.identifier == .gregorian, "Solar terms require a Gregorian calendar")
        let year = calendar.component(.year, from: date)
        // Boundaries are ordered by civil date, including the longitude wrap
        // at 春分. Binary search limits each widget render to five crossings.
        var lower = 0
        var upper = allCases.count
        while lower < upper {
            let middle = (lower + upper) / 2
            if date >= allCases[middle].startDate(in: year, calendar: calendar) {
                lower = middle + 1
            } else {
                upper = middle
            }
        }
        return lower == 0 ? .winterSolstice : allCases[lower - 1]
    }

    /// Start of the local Gregorian day containing this year's solar term.
    /// Calendar.startOfDay handles DST days whose first valid time is not 00:00.
    func startDate(in year: Int, calendar: Calendar) -> Date {
        precondition(calendar.identifier == .gregorian, "Solar terms require a Gregorian calendar")
        precondition((1...9999).contains(year), "Solar terms require a Gregorian CE year in 1...9999")
        let crossing = Self.crossingJulianDay(in: year, index: rawValue)
        let instant = Date(timeIntervalSince1970: (crossing - 2_440_587.5) * 86_400)
        return calendar.startOfDay(for: instant)
    }

    private static func crossingJulianDay(in year: Int, index: Int) -> Double {
        // Proleptic Gregorian January 5, 00:00 UT. Using arithmetic rather than
        // the caller's calendar makes the astronomical crossing time-zone free.
        let y = Double(year - 1)
        let january5 = floor(365.25 * (y + 4716)) + floor(30.6001 * 14)
            + 5 + 2 - floor(y / 100) + floor(y / 400) - 1524.5
        let seed = january5 + Double(index) * (365.2422 / 24)
        let target = Double((285 + index * 15) % 360)
        let deltaTDays = deltaTSeconds(year: Double(year) + Double(index) / 24) / 86_400
        var lower = seed - 8
        var upper = seed + 8

        func residual(_ julianDay: Double) -> Double {
            signedDegrees(apparentLongitude(julianDayTT: julianDay + deltaTDays) - target)
        }

        // A 16-day bracket covers seasonal orbital-speed variation in the
        // intended range and contains only this term's crossing, not 180° wrap.
        precondition(residual(lower) <= 0 && residual(upper) >= 0,
                     "Solar-term crossing lies outside the astronomical model's bracket")
        // Bounded bisection: <0.1 s numerical uncertainty after 24 iterations.
        // This tolerance is much smaller than the *model's* timing uncertainty.
        for _ in 0..<24 {
            let midpoint = (lower + upper) / 2
            if residual(midpoint) < 0 { lower = midpoint } else { upper = midpoint }
        }
        return (lower + upper) / 2
    }

    private static func apparentLongitude(julianDayTT: Double) -> Double {
        let tau = (julianDayTT - 2_451_545) / 365_250
        let t = tau * 10
        var longitude = 0.0
        // Horner evaluation of the abridged VSOP87 Earth longitude series.
        for series in earthLongitudeSeries.reversed() {
            let sum = series.reduce(0.0) { result, term in
                result + term.0 * cos(term.1 + term.2 * tau)
            }
            longitude = longitude * tau + sum
        }
        let geometric = longitude / 100_000_000 * 180 / .pi + 180

        // A Keplerian radius is sufficient for the small aberration correction;
        // its omitted perturbations affect this longitude by <0.01 arcsecond.
        let anomaly = radians(357.52911 + 35999.05029 * t - 0.0001537 * t * t)
        let center = (1.914602 - 0.004817 * t - 0.000014 * t * t) * sin(anomaly)
            + (0.019993 - 0.000101 * t) * sin(2 * anomaly)
            + 0.000289 * sin(3 * anomaly)
        let eccentricity = 0.016708634 - 0.000042037 * t - 0.0000001267 * t * t
        let radius = 1.000001018 * (1 - eccentricity * eccentricity)
            / (1 + eccentricity * cos(anomaly + radians(center)))
        let aberration = -20.4898 / radius / 3600
        let fk5Correction = -0.09033 / 3600
        return normalizedDegrees(geometric + nutationLongitude(t: t) + aberration + fk5Correction)
    }

    private static func nutationLongitude(t: Double) -> Double {
        let t2 = t * t
        let t3 = t2 * t
        // D, M, M', F, Ω (Meeus ch. 22). Twenty leading IAU 1980 terms;
        // remaining terms together are below 0.1 arcsecond in this era.
        let arguments = [
            radians(297.85036 + 445267.111480 * t - 0.0019142 * t2 + t3 / 189474),
            radians(357.52772 + 35999.050340 * t - 0.0001603 * t2 - t3 / 300000),
            radians(134.96298 + 477198.867398 * t + 0.0086972 * t2 + t3 / 56250),
            radians(93.27191 + 483202.017538 * t - 0.0036825 * t2 + t3 / 327270),
            radians(125.04452 - 1934.136261 * t + 0.0020708 * t2 + t3 / 450000)
        ]
        var sum = 0.0
        for term in nutationTerms {
            let angle = term.arguments.enumerated().reduce(0.0) { result, entry in
                result + Double(entry.element) * arguments[entry.offset]
            }
            sum += (term.amplitude + term.rate * t) * sin(angle)
        }
        return sum / 10_000 / 3600
    }

    private static func deltaTSeconds(year: Double) -> Double {
        // NASA/Espenak-Meeus piecewise TT-UT estimates. Future UTC cannot be
        // predicted exactly; UT is treated as UTC at this model's precision.
        switch year {
        case 1900..<1920:
            let t = year - 1900
            return -2.79 + 1.494119 * t - 0.0598939 * pow(t, 2)
                + 0.0061966 * pow(t, 3) - 0.000197 * pow(t, 4)
        case 1920..<1941:
            let t = year - 1920
            return 21.20 + 0.84493 * t - 0.076100 * t * t + 0.0020936 * t * t * t
        case 1941..<1961:
            let t = year - 1950
            return 29.07 + 0.407 * t - t * t / 233 + t * t * t / 2547
        case 1961..<1986:
            let t = year - 1975
            return 45.45 + 1.067 * t - t * t / 260 - t * t * t / 718
        case 1986..<2005:
            let t = year - 2000
            return 63.86 + 0.3345 * t - 0.060374 * pow(t, 2)
                + 0.0017275 * pow(t, 3) + 0.000651814 * pow(t, 4) + 0.00002373599 * pow(t, 5)
        case 2005..<2050:
            let t = year - 2000
            return 62.92 + 0.32217 * t + 0.005589 * t * t
        case 2050..<2150:
            let u = (year - 1820) / 100
            return -20 + 32 * u * u - 0.5628 * (2150 - year)
        default:
            // Coarse extrapolation only, not a historical calendar guarantee.
            let u = (year - 1820) / 100
            return -20 + 32 * u * u
        }
    }

    private static func normalizedDegrees(_ angle: Double) -> Double {
        let remainder = angle.truncatingRemainder(dividingBy: 360)
        return remainder < 0 ? remainder + 360 : remainder
    }

    private static func signedDegrees(_ angle: Double) -> Double {
        normalizedDegrees(angle + 180) - 180
    }

    private static func radians(_ degrees: Double) -> Double {
        normalizedDegrees(degrees) * .pi / 180
    }

    // Numerical coefficients, not calendar dates: A*cos(B+C*tau), scaled 1e-8.
    // Meeus abridged VSOP87 Earth series, 64/34/20/7/3/1 terms for L0...L5.
    private static let earthLongitudeSeries: [[(Double, Double, Double)]] = [
        [
            (175347046, 0, 0), (3341656, 4.6692568, 6283.07585),
            (34894, 4.6261, 12566.1517), (3497, 2.7441, 5753.3849),
            (3418, 2.8289, 3.5231), (3136, 3.6277, 77713.7715),
            (2676, 4.4181, 7860.4194), (2343, 6.1352, 3930.2097),
            (1324, 0.7425, 11506.7698), (1273, 2.0371, 529.6910),
            (1199, 1.1096, 1577.3435), (990, 5.233, 5884.927),
            (902, 2.045, 26.298), (857, 3.508, 398.149),
            (780, 1.179, 5223.694), (753, 2.533, 5507.553),
            (505, 4.583, 18849.228), (492, 4.205, 775.523),
            (357, 2.920, 0.067), (317, 5.849, 11790.629),
            (284, 1.899, 796.298), (271, 0.315, 10977.079),
            (243, 0.345, 5486.778), (206, 4.806, 2544.314),
            (205, 1.869, 5573.143), (202, 2.458, 6069.777),
            (156, 0.833, 213.299), (132, 3.411, 2942.463),
            (126, 1.083, 20.775), (115, 0.645, 0.980),
            (103, 0.636, 4694.003), (102, 0.976, 15720.839),
            (102, 4.267, 7.114), (99, 6.21, 2146.17),
            (98, 0.68, 155.42), (86, 5.98, 161000.69),
            (85, 1.30, 6275.96), (85, 3.67, 71430.70),
            (80, 1.81, 17260.15), (79, 3.04, 12036.46),
            (75, 1.76, 5088.63), (74, 3.50, 3154.69),
            (74, 4.68, 801.82), (70, 0.83, 9437.76),
            (62, 3.98, 8827.39), (61, 1.82, 7084.90),
            (57, 2.78, 6286.60), (56, 4.39, 14143.50),
            (56, 3.47, 6279.55), (52, 0.19, 12139.55),
            (52, 1.33, 1748.02), (51, 0.28, 5856.48),
            (49, 0.49, 1194.45), (41, 5.37, 8429.24),
            (41, 2.40, 19651.05), (39, 6.17, 10447.39),
            (37, 6.04, 10213.29), (37, 2.57, 1059.38),
            (36, 1.71, 2352.87), (36, 1.78, 6812.77),
            (33, 0.59, 17789.85), (30, 0.44, 83996.85),
            (30, 2.74, 1349.87), (25, 3.16, 4690.48)
        ],
        [
            (628331966747, 0, 0), (206059, 2.678235, 6283.07585),
            (4303, 2.6351, 12566.1517), (425, 1.590, 3.523),
            (119, 5.796, 26.298), (109, 2.966, 1577.344),
            (93, 2.59, 18849.23), (72, 1.14, 529.69),
            (68, 1.87, 398.15), (67, 4.41, 5507.55),
            (59, 2.89, 5223.69), (56, 2.17, 155.42),
            (45, 0.40, 796.30), (36, 0.47, 775.52),
            (29, 2.65, 7.11), (21, 5.34, 0.98),
            (19, 1.85, 5486.78), (19, 4.97, 213.30),
            (17, 2.99, 6275.96), (16, 0.03, 2544.31),
            (16, 1.43, 2146.17), (15, 1.21, 10977.08),
            (12, 2.83, 1748.02), (12, 3.26, 5088.63),
            (12, 5.27, 1194.45), (12, 2.08, 4694.00),
            (11, 0.77, 553.57), (10, 1.30, 6286.60),
            (10, 4.24, 1349.87), (9, 2.70, 242.73),
            (9, 5.64, 951.72), (8, 5.30, 2352.87),
            (6, 2.65, 9437.76), (6, 4.67, 4690.48)
        ],
        [
            (52919, 0, 0), (8720, 1.0721, 6283.0758),
            (309, 0.867, 12566.152), (27, 0.05, 3.52),
            (16, 5.19, 26.30), (16, 3.68, 155.42),
            (10, 0.76, 18849.23), (9, 2.06, 77713.77),
            (7, 0.83, 775.52), (5, 4.66, 1577.34),
            (4, 1.03, 7.11), (4, 3.44, 5573.14),
            (3, 5.14, 796.30), (3, 6.05, 5507.55),
            (3, 1.19, 242.73), (3, 6.12, 529.69),
            (3, 0.31, 398.15), (3, 2.28, 553.57),
            (2, 4.38, 5223.69), (2, 3.75, 0.98)
        ],
        [
            (289, 5.844, 6283.076), (35, 0, 0), (17, 5.49, 12566.15),
            (3, 5.20, 155.42), (1, 4.72, 3.52), (1, 5.30, 18849.23), (1, 5.97, 242.73)
        ],
        [(114, 3.142, 0), (8, 4.13, 6283.08), (1, 3.84, 12566.15)],
        [(1, 3.14, 0)]
    ]

    private static let nutationTerms: [(arguments: [Int], amplitude: Double, rate: Double)] = [
        ([0, 0, 0, 0, 1], -171996, -174.2),
        ([-2, 0, 0, 2, 2], -13187, -1.6),
        ([0, 0, 0, 2, 2], -2274, -0.2),
        ([0, 0, 0, 0, 2], 2062, 0.2),
        ([0, 1, 0, 0, 0], 1426, -3.4),
        ([0, 0, 1, 0, 0], 712, 0.1),
        ([-2, 1, 0, 2, 2], -517, 1.2),
        ([0, 0, 0, 2, 1], -386, -0.4),
        ([0, 0, 1, 2, 2], -301, 0),
        ([-2, -1, 0, 2, 2], 217, -0.5),
        ([-2, 0, 1, 0, 0], -158, 0),
        ([-2, 0, 0, 2, 1], 129, 0.1),
        ([0, 0, -1, 2, 2], 123, 0),
        ([2, 0, 0, 0, 0], 63, 0),
        ([0, 0, 1, 0, 1], 63, 0.1),
        ([2, 0, -1, 2, 2], -59, 0),
        ([0, 0, -1, 0, 1], -58, -0.1),
        ([0, 0, 1, 2, 1], -51, 0),
        ([-2, 0, 2, 0, 0], 48, 0),
        ([0, 0, -2, 2, 1], 46, 0)
    ]
}
