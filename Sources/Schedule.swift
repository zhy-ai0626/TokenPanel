import Foundation

/// When to report and when to wake. Pure functions: no clock, no UI.
enum Schedule {
    enum Speed: Equatable { case skip, quiet, full }

    static let visibleReport: TimeInterval = 15 * 60
    static let hiddenReport: TimeInterval = 30 * 60
    static let visibleWake: TimeInterval = 60
    static let freshUsage: TimeInterval = 2 * 60
    static let freshError: TimeInterval = 10
    static let freshQuota: TimeInterval = 5 * 60
    static let quietAge: TimeInterval = 15 * 60
    static let minWake: TimeInterval = 1

    /// Seconds between automatic reports; nil when hidden and only the icon is shown.
    static func autoInterval(visible: Bool, menuBar: String, lowPower: Bool = false) -> TimeInterval? {
        let base: TimeInterval
        if visible { base = visibleReport }
        else {
            guard menuBar != "none" else { return nil }
            base = hiddenReport
        }
        return lowPower ? base * 2 : base
    }

    /// Whether a report is due before its interval is over: the day has changed since the last one, or, while someone looks
    /// at the 24 hours, their last hour has ended. One attempt only; if it fails, the interval applies again. All times are wall-clock.
    static func early(updated: Date, tried: Date, hoursEnd: Date?, now: Date) -> Bool {
        let midnight = wallClock.startOfDay(for: now)
        return (updated < midnight && tried < midnight) || hoursEnd.map { $0 <= now && tried < $0 } == true
    }

    /// Whether opening the panel reports usage, and how.
    static func openUsage(age: TimeInterval?, failed: Bool) -> Speed {
        guard let age else { return .full }
        if age <= (failed ? freshError : freshUsage) { return .skip }
        return age <= quietAge ? .quiet : .full
    }

    /// Whether opening the panel asks for limits, and how.
    static func openQuota(age: TimeInterval?) -> Speed {
        guard let age else { return .full }
        if age <= freshQuota { return .skip }
        return age <= quietAge ? .quiet : .full
    }

    /// Start of the next day in the usage time zone.
    static func nextMidnight(after now: Date, zone: TimeZone) -> Date {
        var cal = Calendar(identifier: .gregorian)
        cal.timeZone = zone
        return cal.date(byAdding: .day, value: 1, to: cal.startOfDay(for: now))!
    }

    /// When the single timer should fire next; nil when hidden with only the icon.
    static func nextWake(visible: Bool, menuBar: String, lowPower: Bool = false,
                         lastAttempt: Date, now: Date, zone: TimeZone) -> Date? {
        if visible { return now.addingTimeInterval(visibleWake) }
        guard let every = autoInterval(visible: false, menuBar: menuBar, lowPower: lowPower) else { return nil }
        let due = lastAttempt.addingTimeInterval(every)
        return max(min(due, nextMidnight(after: now, zone: zone)), now.addingTimeInterval(minWake))
    }

    /// How late that may be. macOS uses all of it, and just after midnight a late wake would show.
    static func tolerance(visible: Bool, next: Date, now: Date, zone: TimeZone) -> TimeInterval {
        visible ? 10 : min(next.timeIntervalSince(now) * 0.1, max(0, nextMidnight(after: now, zone: zone).timeIntervalSince(next)) + 10)
    }
}
