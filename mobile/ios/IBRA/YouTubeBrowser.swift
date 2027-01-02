import AVFoundation
import SwiftUI
import UIKit
import WebKit

/// YouTube inside the app: browse and watch it as on the phone's website, download the video you are on (video,
/// sound or MP3), and leave the app or lock the phone while it plays — the sound goes on.
@MainActor
final class Browser: NSObject, ObservableObject, WKNavigationDelegate, WKUIDelegate {
    static let shared = Browser()
    static let home = URL(string: "https://m.youtube.com/")!

    @Published var canGoBack = false
    @Published var canGoForward = false
    @Published var url: URL?
    @Published var title = ""
    @Published var loading = false
    let web: WKWebView
    private var watchers: [NSKeyValueObservation] = []
    private var wasPlaying = false

    override init() {
        let cfg = WKWebViewConfiguration()
        cfg.allowsInlineMediaPlayback = true
        cfg.mediaTypesRequiringUserActionForPlayback = []
        cfg.allowsPictureInPictureMediaPlayback = true
        // YouTube stops its video when the page is hidden (app in the background, phone locked): the page is told
        // it is always visible, so it keeps playing.
        let keepPlaying = """
        (function () {
          try {
            Object.defineProperty(document, 'hidden', { configurable: true, get: function () { return false; } });
            Object.defineProperty(document, 'visibilityState', { configurable: true, get: function () { return 'visible'; } });
            Object.defineProperty(document, 'webkitHidden', { configurable: true, get: function () { return false; } });
            Object.defineProperty(document, 'webkitVisibilityState', { configurable: true, get: function () { return 'visible'; } });
          } catch (e) {}
          var stop = function (e) { e.stopImmediatePropagation(); };
          ['visibilitychange', 'webkitvisibilitychange'].forEach(function (n) { document.addEventListener(n, stop, true); window.addEventListener(n, stop, true); });
          window.addEventListener('pagehide', stop, true);
          window.addEventListener('blur', stop, true);
        })();
        """
        cfg.userContentController.addUserScript(WKUserScript(source: keepPlaying, injectionTime: .atDocumentStart, forMainFrameOnly: false))
        web = WKWebView(frame: .zero, configuration: cfg)
        super.init()
        web.navigationDelegate = self
        web.uiDelegate = self
        web.allowsBackForwardNavigationGestures = true
        web.backgroundColor = .black
        web.isOpaque = false
        try? AVAudioSession.sharedInstance().setCategory(.playback, mode: .moviePlayback)

        watchers = [
            web.observe(\.canGoBack, options: [.initial, .new]) { [weak self] w, _ in Task { @MainActor in self?.canGoBack = w.canGoBack } },
            web.observe(\.canGoForward, options: [.initial, .new]) { [weak self] w, _ in Task { @MainActor in self?.canGoForward = w.canGoForward } },
            web.observe(\.url, options: [.initial, .new]) { [weak self] w, _ in Task { @MainActor in self?.url = w.url } },
            web.observe(\.title, options: [.initial, .new]) { [weak self] w, _ in Task { @MainActor in self?.title = w.title ?? "" } },
            web.observe(\.isLoading, options: [.initial, .new]) { [weak self] w, _ in Task { @MainActor in self?.loading = w.isLoading } },
        ]

        let nc = NotificationCenter.default
        nc.addObserver(forName: UIApplication.willResignActiveNotification, object: nil, queue: .main) { _ in
            Task { @MainActor in
                let playing = try? await Browser.shared.web.evaluateJavaScript("(function(){var v=document.querySelector('video');return !!(v&&!v.paused);})()") as? Bool
                Browser.shared.wasPlaying = playing ?? false
            }
        }
        // In the background: if iOS paused the video, start it again (the sound goes on with the phone locked).
        nc.addObserver(forName: UIApplication.didEnterBackgroundNotification, object: nil, queue: .main) { _ in
            Task { @MainActor in
                guard Browser.shared.wasPlaying, Prefs.backgroundPlay else { return }
                try? AVAudioSession.sharedInstance().setActive(true)
                for delay in [300_000_000, 1_200_000_000] as [UInt64] {
                    try? await Task.sleep(nanoseconds: delay)
                    _ = try? await Browser.shared.web.evaluateJavaScript("(function(){var v=document.querySelector('video');if(v&&v.paused){v.play();}return true;})()")
                }
            }
        }
        web.load(URLRequest(url: URL(string: Prefs.youtubeHome) ?? Browser.home))
    }

    /// The video page you are on (a watch page or a Short), as a link the downloader understands.
    var videoLink: String? {
        guard let u = url, let host = u.host?.lowercased(), host.hasSuffix("youtube.com") else { return nil }
        // YouTube Music: music.youtube.com/watch?v=… works the same
        let parts = u.pathComponents.filter { $0 != "/" }
        if parts.first == "shorts", parts.count > 1 { return "https://www.youtube.com/watch?v=\(parts[1])" }
        if parts.first == "watch", let v = URLComponents(url: u, resolvingAgainstBaseURL: false)?.queryItems?.first(where: { $0.name == "v" })?.value {
            return "https://www.youtube.com/watch?v=\(v)"
        }
        return nil
    }

    func goHome() { web.load(URLRequest(url: URL(string: Prefs.youtubeHome) ?? Browser.home)) }

    /// Links that open a new window open here instead.
    func webView(_ webView: WKWebView, createWebViewWith configuration: WKWebViewConfiguration, for action: WKNavigationAction,
                 windowFeatures: WKWindowFeatures) -> WKWebView? {
        if let u = action.request.url { webView.load(URLRequest(url: u)) }
        return nil
    }
}

struct BrowserView: UIViewRepresentable {
    func makeUIView(context: Context) -> WKWebView { Browser.shared.web }
    func updateUIView(_ view: WKWebView, context: Context) {}
}

/// The YouTube tab: a small bar (back, forward, reload, home, download) above the site.
struct YouTubeTab: View {
    @ObservedObject var browser = Browser.shared
    let download: (String, String) -> Void

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 18) {
                Button { browser.web.goBack() } label: { Image(systemName: "chevron.backward") }.disabled(!browser.canGoBack)
                Button { browser.web.goForward() } label: { Image(systemName: "chevron.forward") }.disabled(!browser.canGoForward)
                Button { if browser.loading { browser.web.stopLoading() } else { browser.web.reload() } } label: {
                    Image(systemName: browser.loading ? "xmark" : "arrow.clockwise")
                }
                Button { browser.goHome() } label: { Image(systemName: "house") }
                Spacer()
                if let link = browser.videoLink {
                    Menu {
                        Button { download(link, "video") } label: { Label(t("فيديو (MP4)", "Video (MP4)"), systemImage: "film") }
                        Button { download(link, "audio") } label: { Label(t("صوت (M4A)", "Audio (M4A)"), systemImage: "waveform") }
                        Button { download(link, "mp3") } label: { Label("MP3", systemImage: "music.note") }
                    } label: {
                        Label(t("تحميل", "Download"), systemImage: "arrow.down.circle.fill")
                            .font(.subheadline.bold()).padding(.horizontal, 12).padding(.vertical, 6)
                            .background(Color(red: 0.84, green: 0.08, blue: 0.12)).foregroundStyle(.white).clipShape(Capsule())
                    }
                }
            }
            .environment(\.layoutDirection, .leftToRight)
            .font(.title3).tint(.white)
            .padding(.horizontal, 16).padding(.vertical, 8)
            .background(Color(white: 0.08))
            BrowserView()
                // the page ends above the tab buttons, and the buttons get a solid background (a white page showed through them)
                .toolbarBackground(.visible, for: .tabBar)
                .toolbarBackground(Color(white: 0.07), for: .tabBar)
        }
    }
}

/// Settings → "Clear YouTube data": cookies and saved site data of the YouTube tab (signs you out).
enum WKCleaner {
    @MainActor static func clear(_ done: @escaping () -> Void) {
        let store = WKWebsiteDataStore.default()
        store.removeData(ofTypes: WKWebsiteDataStore.allWebsiteDataTypes(), modifiedSince: .distantPast) { done() }
    }
}
