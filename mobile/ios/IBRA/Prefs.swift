import Foundation

/// The app's settings (the Settings page changes them; the rest of the app reads them from here).
enum Prefs {
    private static var d: UserDefaults { .standard }
    private static func int(_ k: String, _ def: Int) -> Int { d.object(forKey: k) as? Int ?? def }
    private static func bool(_ k: String, _ def: Bool) -> Bool { d.object(forKey: k) as? Bool ?? def }

    /// "video", "audio" or "mp3" — what the download button does first.
    static var defaultMode: String { d.string(forKey: "defaultMode") ?? "video" }
    /// Highest YouTube picture to download (1080, 720, 480, 360).
    static var maxQuality: Int { int("maxQuality", 1080) }
    /// MP3 bitrate in kbps (128, 192, 256, 320).
    static var mp3Bitrate: Int { int("mp3Bitrate", 192) }
    static var notify: Bool { bool("notify", true) }
    static var autoPhotos: Bool { bool("autoPhotos", false) }
    static var backgroundPlay: Bool { bool("backgroundPlay", true) }
    static var autoPaste: Bool { bool("autoPaste", true) }
    /// The page the YouTube tab opens: YouTube or YouTube Music.
    static var youtubeHome: String { d.string(forKey: "youtubeHome") ?? "https://m.youtube.com/" }
}
