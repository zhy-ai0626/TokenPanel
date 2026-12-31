import Foundation

// The interface speaks Chinese or English. Both texts stand side by side where they are used, so neither can go missing.

enum Language: String, CaseIterable {
    case system, zh, en

    var name: String {
        switch self {
        case .system: L("跟随系统", "Same as system")
        case .zh: "简体中文"
        case .en: "English"
        }
    }
    /// `preferred` is the system's list of languages, best first.
    func isEnglish(preferred: [String] = Locale.preferredLanguages) -> Bool {
        switch self {
        case .system: preferred.first?.lowercased().hasPrefix("zh") == false
        case .zh: false
        case .en: true
        }
    }
}

enum Speech {
    /// Set on the main thread only; texts are made there too.
    static var english = false
    static var locale: Locale { Locale(identifier: english ? "en_US" : "zh_CN") }
}

func L(_ zh: String, _ en: String) -> String { Speech.english ? en : zh }

/// A text that is made in one place and shown later, perhaps after the language has changed.
struct Words: Equatable, Sendable {
    var zh: String, en: String
    init(_ zh: String, _ en: String) { self.zh = zh; self.en = en }
    /// An error's own text; other errors come from macOS, in the system's language.
    init(_ e: Error) { self = (e as? Spoken)?.words ?? Words(e.localizedDescription, e.localizedDescription) }
    var text: String { L(zh, en) }
    static func + (a: Words, b: Words) -> Words { Words(a.zh + b.zh, a.en + b.en) }
}

protocol Spoken: LocalizedError { var words: Words { get } }
extension Spoken { var errorDescription: String? { words.text } }
