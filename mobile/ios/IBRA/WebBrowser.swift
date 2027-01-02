import Network
import SwiftUI
import UIKit
import WebKit

// MARK: - The proxy

/// The browser's proxy, to open sites that are blocked where you live.
///  - «تلقائي» (auto, the default): every site opens directly; a site that does not open (blocked) is remembered and
///    only that site goes through the proxy from then on — open sites never get slower.
///  - «دائماً» (always): every page of the browser tab goes through the proxy (the YouTube tab never does).
///  - «مطفّأ» (off).
/// Free public proxies are fetched from public lists, each one is tested (a real secure page through it) and timed,
/// and the list is kept fastest first. The fastest is used; when it stops working the next one is taken.
@MainActor
final class Proxies: ObservableObject {
    static let shared = Proxies()

    struct Item: Codable, Identifiable, Hashable {
        var address: String
        var ms: Int
        var own = false
        var id: String { address }
    }

    @Published var items: [Item] = []
    @Published var blocked: Set<String> = []
    @Published var mode: String { didSet { d.set(mode, forKey: "proxyMode"); changed() } }
    @Published var picked: String? { didSet { d.set(picked, forKey: "proxyPicked"); changed() } }
    @Published var checking = false
    @Published var status = ""
    /// Goes up at every change (the downloader makes its connection again when it sees a new number).
    private(set) var stamp = 0

    private let d = UserDefaults.standard

    private init() {
        // set straight into the stored values: the setters would tell the browser, which asks this object back
        // while it is still being made (the app stopped at its start)
        _mode = Published(initialValue: UserDefaults.standard.string(forKey: "proxyMode") ?? "auto")
        _picked = Published(initialValue: UserDefaults.standard.string(forKey: "proxyPicked"))
        if let data = d.data(forKey: "proxyItems"), let saved = try? JSONDecoder().decode([Item].self, from: data) { items = saved }
        blocked = Set(d.stringArray(forKey: "proxyBlocked") ?? [])
    }

    /// The proxy in use: the one picked by hand, or the fastest.
    var current: String? {
        if let p = picked, items.contains(where: { $0.address == p }) { return p }
        return items.first?.address
    }

    private func save() {
        items.sort { $0.ms < $1.ms } // fastest first
        if let data = try? JSONEncoder().encode(items) { d.set(data, forKey: "proxyItems") }
        d.set(Array(blocked), forKey: "proxyBlocked")
    }

    private func changed() { stamp += 1; WebBrowser.made?.applyProxy() } // only a browser that is already open

    static func host(_ url: URL?) -> String? {
        guard var h = url?.host?.lowercased() else { return nil }
        if h.hasPrefix("www.") { h.removeFirst(4) }
        return h
    }

    func isBlocked(_ url: URL?) -> Bool { Proxies.host(url).map { blocked.contains($0) } ?? false }

    func viaProxy(_ url: URL?) -> Bool {
        guard current != nil else { return false }
        return mode == "always" || (mode == "auto" && isBlocked(url))
    }

    @discardableResult func markBlocked(_ url: URL?) -> Bool {
        guard let h = Proxies.host(url), !blocked.contains(h) else { return false }
        blocked.insert(h); save(); changed(); page(url); return true
    }

    func unmark(_ url: URL?) { if let h = Proxies.host(url), blocked.remove(h) != nil { save(); changed() } }

    /// The working proxy failed: the next fastest takes its place. False when there is no other.
    func next() -> Bool {
        guard let c = current, items.count > 1, let i = items.firstIndex(where: { $0.address == c }) else { return false }
        var bad = items.remove(at: i)
        if bad.own { bad.ms = 99_999; items.append(bad) } // your own proxy is kept, at the end
        picked = nil
        save(); changed(); return current != nil
    }

    func addOwn(_ text: String) -> Bool {
        var a = text.trimmingCharacters(in: .whitespacesAndNewlines)
        for p in ["http://", "https://"] where a.hasPrefix(p) { a.removeFirst(p.count) }
        if a.hasSuffix("/") { a.removeLast() }
        guard a.range(of: "^[A-Za-z0-9.\\-]+:\\d{2,5}$", options: .regularExpression) != nil else { return false }
        items.removeAll { $0.address == a }
        items.insert(Item(address: a, ms: 1, own: true), at: 0)
        save(); picked = a; return true
    }

    func remove(_ a: String) {
        items.removeAll { $0.address == a }
        if picked == a { picked = nil }
        save(); changed()
    }

    nonisolated static func endpoint(_ a: String) -> ProxyConfiguration? {
        guard let colon = a.lastIndex(of: ":"), let n = UInt16(a[a.index(after: colon)...]), let port = NWEndpoint.Port(rawValue: n) else { return nil }
        return ProxyConfiguration(httpCONNECTProxy: .hostPort(host: NWEndpoint.Host(String(a[..<colon])), port: port), tlsOptions: nil)
    }

    /// The proxy settings for the browser tab and for downloads (auto: only the blocked sites use it).
    /// The browser is on a page that opens through the proxy: then ALL of that page goes through it — its videos and
    /// pictures often come from other sites (which are blocked too), not only the page itself.
    private(set) var pageProxied = false

    /// The browser tells which page it is about to open.
    func page(_ url: URL?) {
        let on = mode == "always" || (mode == "auto" && isBlocked(url))
        if on != pageProxied { pageProxied = on; changed() }
    }

    /// Everything through the proxy (YouTube left out): a page that opened through it, and its downloads.
    func allConfigurations() -> [ProxyConfiguration] {
        guard let c = current, var p = Proxies.endpoint(c) else { return [] }
        p.excludedDomains = ["youtube.com", "googlevideo.com", "ytimg.com", "ggpht.com", "youtu.be"]
        return [p]
    }

    func configurations() -> [ProxyConfiguration] {
        guard let c = current, var p = Proxies.endpoint(c) else { return [] }
        if pageProxied { return allConfigurations() }
        switch mode {
        case "always":
            p.excludedDomains = ["youtube.com", "googlevideo.com", "ytimg.com", "ggpht.com", "youtu.be"]
            return [p]
        case "auto":
            guard !blocked.isEmpty else { return [] }
            p.matchDomains = Array(blocked)
            return [p]
        default:
            return []
        }
    }

    private static let lists = [
        "https://api.proxyscrape.com/v2/?request=displayproxies&protocol=http&timeout=6000&country=all&ssl=yes&anonymity=all",
        "https://raw.githubusercontent.com/TheSpeedX/PROXY-List/master/http.txt",
        "https://raw.githubusercontent.com/monosans/proxy-list/main/proxies/http.txt",
        "https://raw.githubusercontent.com/clarketm/proxy-list/master/proxy-list-raw.txt",
        "https://raw.githubusercontent.com/ShiftyTR/Proxy-List/master/https.txt",
    ]

    /// How long a secure page takes through this proxy (ms), or nil when it does not work.
    nonisolated static func test(_ a: String) async -> Int? {
        guard let p = endpoint(a) else { return nil }
        let cfg = URLSessionConfiguration.ephemeral
        cfg.proxyConfigurations = [p]
        cfg.timeoutIntervalForRequest = 7
        cfg.timeoutIntervalForResource = 9
        let s = URLSession(configuration: cfg)
        defer { s.invalidateAndCancel() }
        var req = URLRequest(url: URL(string: "https://www.google.com/generate_204")!)
        req.setValue("Mozilla/5.0", forHTTPHeaderField: "User-Agent")
        let t0 = Date()
        guard let (_, resp) = try? await s.data(for: req), (resp as? HTTPURLResponse)?.statusCode == 204 else { return nil }
        return Int(Date().timeIntervalSince(t0) * 1000)
    }

    /// Fetches new proxies (when `fetch`) and tests them all, fastest first.
    @discardableResult func refresh(fetch: Bool) async -> Int {
        guard !checking else { return 0 }
        checking = true
        defer { checking = false }
        status = t("أجيب وأفحص البروكسيات…", "Getting and testing proxies…")
        let own = Set(items.filter { $0.own }.map { $0.address })
        var candidates = items.map { $0.address }
        if fetch {
            let texts = await withTaskGroup(of: String.self) { g -> [String] in
                for u in Proxies.lists {
                    g.addTask {
                        var req = URLRequest(url: URL(string: u)!, timeoutInterval: 15)
                        req.setValue("Mozilla/5.0", forHTTPHeaderField: "User-Agent")
                        guard let (data, _) = try? await URLSession.shared.data(for: req) else { return "" }
                        return String(decoding: data, as: UTF8.self)
                    }
                }
                var all: [String] = []
                for await s in g { all.append(s) }
                return all
            }
            let re = try! NSRegularExpression(pattern: "(\\d{1,3}(?:\\.\\d{1,3}){3}):(\\d{2,5})")
            var fresh = Set<String>()
            for s in texts {
                for m in re.matches(in: s, range: NSRange(s.startIndex..., in: s)) {
                    if let r = Range(m.range, in: s) { fresh.insert(String(s[r])) }
                }
            }
            candidates += Array(fresh).shuffled().prefix(500)
        }
        var seen = Set<String>()
        candidates = candidates.filter { seen.insert($0).inserted }
        let total = candidates.count
        var good: [Item] = []
        var tested = 0
        await withTaskGroup(of: (String, Int?).self) { g in
            var it = candidates.makeIterator()
            for _ in 0..<min(48, total) { if let a = it.next() { g.addTask { (a, await Proxies.test(a)) } } }
            for await (a, ms) in g {
                tested += 1
                if let ms { good.append(Item(address: a, ms: ms, own: own.contains(a))) }
                if tested % 10 == 0 || tested == total {
                    status = t("فحصت \(tested) من \(total) — شغّالة: \(good.count)", "Tested \(tested) of \(total) — working: \(good.count)")
                }
                if good.count >= 40 { g.cancelAll(); break } // enough to choose from
                if let a = it.next() { g.addTask { (a, await Proxies.test(a)) } }
            }
        }
        var list = good.sorted { $0.ms < $1.ms }
        for o in own where !list.contains(where: { $0.address == o }) { list.append(Item(address: o, ms: 99_999, own: true)) }
        items = list
        if let p = picked, !good.contains(where: { $0.address == p }) { picked = nil }
        save(); changed()
        status = good.isEmpty ? t("ما لقيت بروكسي شغّال هسه، جرّب بعد شوية", "No working proxy found now, try again later")
                              : t("لقيت \(good.count) بروكسي شغّال، مرتّبات حسب السرعة", "Found \(good.count) working proxies, fastest first")
        return good.count
    }
}

// MARK: - The browser

/// A web browser inside the app: any site, files it opens are downloaded by the app, and blocked sites open through
/// the proxy. It keeps its own cookies and site data (apart from the YouTube tab).
@MainActor
final class WebBrowser: NSObject, ObservableObject, WKNavigationDelegate, WKUIDelegate {
    /// Made the first time the browser tab is opened (nothing of it at the app's start).
    static var made: WebBrowser?
    static var shared: WebBrowser {
        if let b = made { return b }
        let b = WebBrowser(); made = b; return b
    }
    static var home: String { UserDefaults.standard.string(forKey: "browserHome") ?? "https://www.google.com/" }

    @Published var canGoBack = false
    @Published var canGoForward = false
    @Published var url: URL?
    @Published var progress = 0.0
    @Published var loading = false
    @Published var note: String?
    /// A file a page wants to download (the tab asks, then gives it to the downloader).
    @Published var fileToDownload: URL?
    let web: WKWebView
    private let store: WKWebsiteDataStore
    private var watchers: [NSKeyValueObservation] = []
    private var retries = 0
    private var started = false

    override init() {
        // the app's usual web storage (in "auto" only the blocked sites use the proxy; "always" leaves YouTube out)
        store = WKWebsiteDataStore.default()
        let cfg = WKWebViewConfiguration()
        cfg.websiteDataStore = store
        cfg.allowsInlineMediaPlayback = true
        cfg.allowsPictureInPictureMediaPlayback = true
        web = WKWebView(frame: .zero, configuration: cfg)
        super.init()
        web.navigationDelegate = self
        web.uiDelegate = self
        web.allowsBackForwardNavigationGestures = true
        watchers = [
            web.observe(\.canGoBack, options: [.initial, .new]) { [weak self] w, _ in Task { @MainActor in self?.canGoBack = w.canGoBack } },
            web.observe(\.canGoForward, options: [.initial, .new]) { [weak self] w, _ in Task { @MainActor in self?.canGoForward = w.canGoForward } },
            web.observe(\.url, options: [.initial, .new]) { [weak self] w, _ in Task { @MainActor in self?.url = w.url } },
            web.observe(\.estimatedProgress, options: [.new]) { [weak self] w, _ in Task { @MainActor in self?.progress = w.estimatedProgress } },
            web.observe(\.isLoading, options: [.initial, .new]) { [weak self] w, _ in Task { @MainActor in self?.loading = w.isLoading } },
        ]
    }

    func applyProxy() { store.proxyConfigurations = Proxies.shared.configurations() }

    /// The first page opens when the tab is first shown.
    func start() {
        guard !started else { return }
        started = true
        applyProxy()
        go(WebBrowser.home)
    }

    func goHome() { go(WebBrowser.home) }

    /// Opens what was typed: a link, or a search.
    func go(_ input: String) {
        let s = input.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !s.isEmpty else { return }
        retries = 0
        var link: URL?
        if s.range(of: "^[a-z]+://", options: [.regularExpression, .caseInsensitive]) != nil { link = URL(string: s) }
        else if !s.contains(" "), s.range(of: "^[\\w\\-]+(\\.[\\w\\-]+)+(:\\d+)?(/.*)?$", options: .regularExpression) != nil { link = URL(string: "https://" + s) }
        if link == nil {
            var c = URLComponents(string: "https://www.google.com/search")!
            c.queryItems = [URLQueryItem(name: "q", value: s)]
            link = c.url
        }
        if let link { web.load(URLRequest(url: link)) }
    }

    func reload() { retries = 0; if web.url == nil { goHome() } else { web.reload() } }

    private func say(_ s: String) {
        note = s
        DispatchQueue.main.asyncAfter(deadline: .now() + 3) { [weak self] in if self?.note == s { self?.note = nil } }
    }

    // a page that did not open: blocked? then through the proxy; a dead proxy: the next one
    private func failed(_ error: Error) {
        let e = error as NSError
        guard e.domain == NSURLErrorDomain, e.code != NSURLErrorCancelled,
              let link = (e.userInfo[NSURLErrorFailingURLErrorKey] as? URL) ?? web.url else { return }
        let blockedLike: Set<Int> = [NSURLErrorCannotFindHost, NSURLErrorCannotConnectToHost, NSURLErrorTimedOut, NSURLErrorNetworkConnectionLost,
                                      NSURLErrorDNSLookupFailed, NSURLErrorSecureConnectionFailed, NSURLErrorServerCertificateUntrusted,
                                      NSURLErrorServerCertificateHasBadDate, NSURLErrorServerCertificateNotYetValid, NSURLErrorServerCertificateHasUnknownRoot,
                                      NSURLErrorCannotLoadFromNetwork, NSURLErrorBadServerResponse, NSURLErrorUnknown]
        guard blockedLike.contains(e.code) else { return }
        let p = Proxies.shared
        let reload = { [weak self] in
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) { self?.web.load(URLRequest(url: link)) }
        }
        if p.mode == "off" {
            say(t("الموقع ما انفتح. إذا محجوب، شغّل البروكسي 🛡", "The site didn't open. If it's blocked, turn on the proxy 🛡"))
        } else if p.current == nil {
            say(t("ماكو بروكسي شغّال بعد — اضغط 🛡 ثم «جلب بروكسيات جديدة»", "No working proxy yet — tap 🛡 then “Get new proxies”"))
        } else if !p.viaProxy(link) {
            p.markBlocked(link)
            say(t("الموقع محجوب — ينفتح هسه عبر البروكسي", "Site blocked — opening it through the proxy"))
            retries = 1; reload()
        } else if retries < 4, p.next() {
            retries += 1
            say(t("البروكسي ما اشتغل — أجرّب اللي بعده (\(retries))", "That proxy failed — trying the next one (\(retries))"))
            reload()
        } else {
            say(t("تعذّر فتح الموقع حتى بالبروكسي. جرّب «جلب بروكسيات جديدة»", "Couldn't open the site even through the proxy. Try “Get new proxies”"))
        }
    }

    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) { failed(error) }
    func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) { failed(error) }
    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) { retries = 0 }

    /// A link that is a file (not a page): the app downloads it.
    func webView(_ webView: WKWebView, decidePolicyFor response: WKNavigationResponse) async -> WKNavigationResponsePolicy {
        if response.isForMainFrame, !response.canShowMIMEType, let u = response.response.url {
            fileToDownload = u
            return .cancel
        }
        if let h = response.response as? HTTPURLResponse, response.isForMainFrame,
           (h.value(forHTTPHeaderField: "Content-Disposition") ?? "").lowercased().contains("attachment"), let u = h.url {
            fileToDownload = u
            return .cancel
        }
        return .allow
    }

    func webView(_ webView: WKWebView, decidePolicyFor action: WKNavigationAction) async -> WKNavigationActionPolicy {
        guard let s = action.request.url?.scheme?.lowercased() else { return .allow }
        guard ["http", "https", "about", "data", "blob"].contains(s) else { return .cancel } // app links are not opened
        // a page of a blocked site: all of it (videos from other sites too) through the proxy, set before it loads
        if action.targetFrame?.isMainFrame ?? true, s == "http" || s == "https" { Proxies.shared.page(action.request.url) }
        return .allow
    }

    /// Links that open a new window open here instead.
    func webView(_ webView: WKWebView, createWebViewWith configuration: WKWebViewConfiguration, for action: WKNavigationAction,
                 windowFeatures: WKWindowFeatures) -> WKWebView? {
        if let u = action.request.url { webView.load(URLRequest(url: u)) }
        return nil
    }

    func clearData(_ done: @escaping () -> Void) {
        store.removeData(ofTypes: WKWebsiteDataStore.allWebsiteDataTypes(), modifiedSince: .distantPast) { done() }
    }
}

private struct WebBrowserView: UIViewRepresentable {
    func makeUIView(context: Context) -> WKWebView { WebBrowser.shared.web }
    func updateUIView(_ view: WKWebView, context: Context) {}
}

/// The browser tab: back, forward, the address (search or link), 🛡 proxy, download, home — above the page.
/// The browser tab: the browser itself is made only when the tab is first opened.
struct WebTab: View {
    let download: (String, String) -> Void
    @State private var open = false
    var body: some View {
        if open { WebTabPage(download: download) }
        else { Color.black.onAppear { open = true } }
    }
}

private struct WebTabPage: View {
    @ObservedObject var browser = WebBrowser.shared
    @ObservedObject var proxies = Proxies.shared
    let download: (String, String) -> Void
    @State private var address = ""
    @State private var showProxies = false
    @FocusState private var typing: Bool

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 12) {
                Button { browser.web.goBack() } label: { Image(systemName: "chevron.backward") }.disabled(!browser.canGoBack)
                Button { browser.web.goForward() } label: { Image(systemName: "chevron.forward") }.disabled(!browser.canGoForward)
                TextField(t("ابحث أو اكتب رابط", "Search or type a link"), text: $address)
                    .textInputAutocapitalization(.never).autocorrectionDisabled().keyboardType(.webSearch).submitLabel(.go)
                    .font(.subheadline).focused($typing)
                    .padding(.horizontal, 12).padding(.vertical, 7)
                    .background(Color(white: 0.055)).clipShape(Capsule())
                    .overlay(Capsule().stroke(Color(white: 0.18)))
                    .onSubmit { browser.go(address); typing = false }
                Button { showProxies = true } label: {
                    Image(systemName: proxies.viaProxy(browser.url) ? "shield.lefthalf.filled" : "shield")
                        .padding(5).background(proxies.viaProxy(browser.url) ? red : Color.clear).clipShape(RoundedRectangle(cornerRadius: 8))
                }
                Menu {
                    if let u = browser.url?.absoluteString {
                        Button { download(u, "video") } label: { Label(t("فيديو / ملف", "Video / file"), systemImage: "arrow.down.doc") }
                        Button { download(u, "audio") } label: { Label(t("صوت (M4A)", "Audio (M4A)"), systemImage: "waveform") }
                        Button { download(u, "mp3") } label: { Label("MP3", systemImage: "music.note") }
                    }
                } label: { Image(systemName: "arrow.down.circle") }
                Button { if browser.loading { browser.web.stopLoading() } else { browser.reload() } } label: {
                    Image(systemName: browser.loading ? "xmark" : "arrow.clockwise")
                }
            }
            .environment(\.layoutDirection, .leftToRight)
            .font(.title3).tint(.white)
            .padding(.horizontal, 12).padding(.vertical, 8)
            .background(Color(white: 0.08))
            ProgressView(value: browser.progress).tint(red).frame(height: 2).opacity(browser.loading ? 1 : 0)
            WebBrowserView()
                // the page ends above the tab buttons, and the buttons get a solid background (a white page showed through them)
                .toolbarBackground(.visible, for: .tabBar)
                .toolbarBackground(Color(white: 0.07), for: .tabBar)
        }
        .overlay(alignment: .bottom) {
            if let n = browser.note {
                Text(n).font(.subheadline).multilineTextAlignment(.center).padding(.horizontal, 14).padding(.vertical, 10)
                    .background(.black.opacity(0.88)).clipShape(Capsule()).padding(.bottom, 20).padding(.horizontal, 12)
            }
        }
        .onAppear {
            browser.start()
            // "-proxies YES": the build opens the proxy window for its screenshots
            if UserDefaults.standard.bool(forKey: "proxies") { showProxies = true }
        }
        .onChange(of: browser.url) { _, u in if !typing { address = u?.absoluteString ?? "" } }
        .sheet(isPresented: $showProxies) { ProxySheet(pageURL: browser.url) }
        .confirmationDialog(t("تحميل الملف", "Download the file"), isPresented: Binding(get: { browser.fileToDownload != nil }, set: { if !$0 { browser.fileToDownload = nil } }),
                            titleVisibility: .visible) {
            Button(t("⬇ تحميل", "⬇ Download")) {
                if let u = browser.fileToDownload { download(u.absoluteString, "video") }
                browser.fileToDownload = nil
            }
        } message: { Text(browser.fileToDownload?.lastPathComponent ?? "") }
    }
}

/// The proxy window: how it is used, this site, the list fastest first (pick one), get new ones, test again, add yours.
struct ProxySheet: View {
    @ObservedObject var proxies = Proxies.shared
    let pageURL: URL?
    @Environment(\.dismiss) private var dismiss
    @State private var own = ""
    @State private var askOwn = false

    private func modeName(_ m: String) -> String {
        switch m {
        case "always": return t("دائماً — كل المواقع عبر البروكسي", "Always — every site through the proxy")
        case "off": return t("مطفّأ", "Off")
        default: return t("تلقائي — بس المواقع المحجوبة", "Automatic — blocked sites only")
        }
    }

    var body: some View {
        NavigationStack {
            List {
                Section {
                    Picker(t("الوضع", "Mode"), selection: $proxies.mode) {
                        ForEach(["auto", "always", "off"], id: \.self) { Text(modeName($0)).tag($0) }
                    }
                    if proxies.mode == "auto", let h = Proxies.host(pageURL) {
                        Toggle(isOn: Binding(get: { proxies.isBlocked(pageURL) }, set: { on in
                            if on { proxies.markBlocked(pageURL) } else { proxies.unmark(pageURL) }
                            WebBrowser.shared.reload()
                        })) {
                            VStack(alignment: .leading) {
                                Text(h)
                                Text(t("فتح هذا الموقع عبر البروكسي", "Open this site through the proxy")).font(.caption).foregroundStyle(.secondary)
                            }
                        }.tint(red)
                    }
                }
                Section {
                    Button { Task { await proxies.refresh(fetch: true); WebBrowser.shared.reload() } } label: {
                        Label(t("جلب بروكسيات جديدة", "Get new proxies"), systemImage: "arrow.triangle.2.circlepath")
                    }.disabled(proxies.checking)
                    Button { Task { await proxies.refresh(fetch: false) } } label: {
                        Label(t("فحص السرعة وترتيبها", "Test speed and sort"), systemImage: "speedometer")
                    }.disabled(proxies.checking || proxies.items.isEmpty)
                    Button { askOwn = true } label: { Label(t("إضافة بروكسي خاص بيك", "Add your own proxy"), systemImage: "plus") }
                    if proxies.checking || !proxies.status.isEmpty {
                        HStack {
                            if proxies.checking { ProgressView().padding(.trailing, 6) }
                            Text(proxies.status).font(.footnote).foregroundStyle(.secondary)
                        }
                    }
                }
                Section {
                    if proxies.items.isEmpty {
                        Text(t("ماكو بروكسيات بعد — اضغط «جلب بروكسيات جديدة».", "No proxies yet — tap “Get new proxies”.")).foregroundStyle(.secondary)
                    }
                    ForEach(proxies.items.prefix(40)) { item in
                        Button {
                            proxies.picked = item.address
                            WebBrowser.shared.reload()
                        } label: {
                            HStack {
                                Image(systemName: item.address == proxies.current ? "largecircle.fill.circle" : "circle").foregroundStyle(red)
                                Text(item.address + (item.own ? "  ★" : "")).font(.body.monospacedDigit()).foregroundStyle(.white)
                                Spacer()
                                Text(item.ms >= 99_999 ? "—" : "\(item.ms) ms").font(.callout.bold().monospacedDigit())
                                    .foregroundStyle(item.ms < 800 ? Color.green : item.ms < 2000 ? Color.yellow : red)
                            }.environment(\.layoutDirection, .leftToRight)
                        }
                        .swipeActions { Button(role: .destructive) { proxies.remove(item.address) } label: { Label(t("حذف", "Delete"), systemImage: "trash") } }
                    }
                } header: {
                    Text(t("الأسرع بالأول — اضغط على واحد حتى تستعمله", "Fastest first — tap one to use it"))
                } footer: {
                    Text(t("البروكسيات مجانية وعامة: لا تسجّل دخول أو تدفع من خلالها. اسحب على بروكسي حتى تحذفه. التحميل من موقع محجوب يمر هم عبر البروكسي.",
                           "These are free public proxies: don't sign in or pay through them. Swipe a proxy to delete it. Downloads from a blocked site also go through the proxy."))
                }
            }
            .navigationTitle(t("🛡 بروكسي المتصفح", "🛡 Browser proxy"))
            .navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .confirmationAction) { Button(t("تم", "Done")) { dismiss() } } }
            .alert(t("بروكسي HTTP (العنوان:المنفذ)", "HTTP proxy (host:port)"), isPresented: $askOwn) {
                TextField("1.2.3.4:8080", text: $own).textInputAutocapitalization(.never).autocorrectionDisabled().keyboardType(.URL)
                Button(t("إضافة", "Add")) { if proxies.addOwn(own) { own = ""; WebBrowser.shared.reload() } }
                Button(t("إلغاء", "Cancel"), role: .cancel) {}
            }
        }
        .task { if proxies.items.isEmpty && !proxies.checking { await proxies.refresh(fetch: true) } }
    }
}
