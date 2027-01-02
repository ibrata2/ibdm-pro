import AVFoundation
import QuickLook
import SwiftUI
import UIKit

let red = Color(red: 0.84, green: 0.08, blue: 0.12)
private let card = Color(white: 0.10)
private let line = Color(white: 0.18)
private let pageBG = Color(white: 0.055)

/// Five pages: YouTube (browse, watch, download), the browser (any site; blocked sites through a proxy), the
/// downloader (paste any link), my files, and settings.
struct ContentView: View {
    @EnvironmentObject var dl: Downloader
    @Binding var incoming: String?
    // the page to open on ("-tab files" when started by the build for its screenshots)
    @State private var tab = ["youtube": 0, "browser": 4, "downloader": 1, "files": 2, "settings": 3][UserDefaults.standard.string(forKey: "tab") ?? ""] ?? 0
    @State private var toast: String?
    @ObservedObject private var player = Player.shared

    var body: some View {
        TabView(selection: $tab) {
            YouTubeTab { link, mode in
                dl.add(link, mode: mode)
                flash(t("بدأ التحميل — شوفه بـ «ملفاتي»", "Download started — see “My files”"))
            }
            .tabItem { Label("YouTube", systemImage: "play.rectangle.fill") }.tag(0)

            WebTab { link, mode in
                dl.add(link, mode: mode, proxy: Proxies.shared.pageProxied)
                flash(t("بدأ التحميل — شوفه بـ «ملفاتي»", "Download started — see “My files”"))
            }
            .tabItem { Label(t("المتصفح", "Browser"), systemImage: "globe") }.tag(4)

            DownloaderPage(incoming: $incoming, flash: flash, openFiles: { tab = 2 })
                .tabItem { Label(t("المحمّل", "Downloader"), systemImage: "arrow.down.circle.fill") }.tag(1)

            FilesPage(flash: flash)
                .tabItem { Label(t("ملفاتي", "My files"), systemImage: "folder.fill") }.tag(2)
                .badge(dl.jobs.filter { $0.status == .running || $0.status == .waiting }.count)

            SettingsPage(flash: flash)
                .tabItem { Label(t("الإعدادات", "Settings"), systemImage: "gearshape.fill") }.tag(3)
        }
        .tint(red)
        .onChange(of: incoming) { _, v in if v != nil { tab = 1 } }
        .fullScreenCover(item: $player.item) { _ in PlayerScreen() }
        .overlay(alignment: .bottom) {
            if let toast {
                Text(toast).font(.subheadline).padding(.horizontal, 14).padding(.vertical, 10)
                    .background(.black.opacity(0.88)).clipShape(Capsule()).padding(.bottom, 70)
            }
        }
    }

    private func flash(_ s: String) {
        toast = s
        DispatchQueue.main.asyncAfter(deadline: .now() + 2.2) { if toast == s { toast = nil } }
    }
}

// MARK: - The downloader page

struct DownloaderPage: View {
    @EnvironmentObject var dl: Downloader
    @Binding var incoming: String?
    let flash: (String) -> Void
    let openFiles: () -> Void
    @State private var link = ""
    @State private var mode = Prefs.defaultMode
    @State private var opening = false
    @State private var showAbout = false
    @ObservedObject private var player = Player.shared

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                header
                VStack(alignment: .leading, spacing: 10) {
                    Text(t("الصق الرابط", "Paste the link")).font(.subheadline).foregroundStyle(.secondary)
                    HStack {
                        TextField("https://…", text: $link)
                            .textInputAutocapitalization(.never).autocorrectionDisabled().keyboardType(.URL)
                            .environment(\.layoutDirection, .leftToRight)
                            .padding(10).background(pageBG).clipShape(RoundedRectangle(cornerRadius: 10))
                            .overlay(RoundedRectangle(cornerRadius: 10).stroke(line))
                            .onSubmit(download)
                        Button(t("لصق", "Paste")) { pasteIfLink(always: true) }.buttonStyle(.bordered).tint(.white)
                    }
                    Picker("", selection: $mode) {
                        Text(t("فيديو", "Video")).tag("video")
                        Text(t("صوت", "Audio")).tag("audio")
                        Text("MP3").tag("mp3")
                    }.pickerStyle(.segmented)
                    Button(action: download) {
                        Label(t("تحميل", "Download"), systemImage: "arrow.down.circle.fill").font(.headline).frame(maxWidth: .infinity).padding(.vertical, 6)
                    }.buttonStyle(.borderedProminent).tint(red)
                    Button(action: playLink) {
                        Label(opening ? t("جاري الفتح…", "Opening…") : t("تشغيل بدون تحميل", "Play without downloading"), systemImage: "play.circle.fill")
                            .frame(maxWidth: .infinity).padding(.vertical, 4)
                    }.buttonStyle(.bordered).tint(.white).disabled(opening)
                    Text(t("يحمّل أي رابط ملف، ويوتيوب (فيديو لحد 1080p، صوت، أو MP3)، وانستغرام وتيك توك وفيديو صفحات المواقع. يوصلك إشعار من يكمل التحميل.",
                           "Downloads any file link, YouTube (video up to 1080p, audio or MP3), Instagram, TikTok and videos on web pages. You get a notification when a download is done."))
                        .font(.caption).foregroundStyle(.secondary)
                }
                .padding(14).background(card).clipShape(RoundedRectangle(cornerRadius: 16))
                .overlay(RoundedRectangle(cornerRadius: 16).stroke(line))

                let active = dl.jobs.filter { $0.status == .running || $0.status == .waiting }
                if !active.isEmpty {
                    Text(t("جاري التحميل", "Downloading")).font(.headline).padding(.top, 4)
                    ForEach(active) { j in FileRow(job: j, flash: flash, preview: .constant(nil), share: .constant(nil)) }
                }
                Button(action: openFiles) {
                    Label(t("ملفاتي", "My files"), systemImage: "folder").frame(maxWidth: .infinity).padding(.vertical, 4)
                }.buttonStyle(.bordered).tint(.white)
            }
            .padding(16)
        }
        .background(pageBG.ignoresSafeArea())
        .onAppear { if Prefs.autoPaste { pasteIfLink(always: false) } }
        .onChange(of: incoming) { _, v in if let v { link = v; incoming = nil } }
        .sheet(isPresented: $showAbout) { AboutView() }
    }

    private var header: some View {
        HStack(spacing: 10) {
            Image("Logo").resizable().frame(width: 42, height: 42).clipShape(RoundedRectangle(cornerRadius: 10))
            VStack(alignment: .leading, spacing: 2) {
                Text("IBRA Download Manager").font(.title3.bold())
                Text(t("برمجة و تطوير ابراهيم الخزرجي", "Programmed and developed by Ibrahim Al-Khazraji")).font(.caption).foregroundStyle(.secondary)
            }
            Spacer()
            Button { showAbout = true } label: { Image(systemName: "info.circle").font(.title3) }.tint(.white)
        }
    }

    private func pasteIfLink(always: Bool) {
        let text = UIPasteboard.general.string ?? ""
        if let r = text.range(of: "https?://\\S+", options: .regularExpression) { link = String(text[r]) }
        else if always { flash(t("لا يوجد رابط بالحافظة", "No link on the clipboard")) }
    }

    private func download() {
        guard let r = link.range(of: "https?://\\S+", options: .regularExpression) else { flash(t("الصق رابطاً صحيحاً", "Paste a valid link")); return }
        dl.add(String(link[r]), mode: mode)
        link = ""
        flash(t("بدأ التحميل", "Download started"))
    }

    /// Plays the link straight away (YouTube, Instagram, a page's video or a file) without saving it.
    private func playLink() {
        guard let r = link.range(of: "https?://\\S+", options: .regularExpression) else { flash(t("الصق رابطاً صحيحاً", "Paste a valid link")); return }
        let url = String(link[r])
        opening = true
        Task {
            do {
                let (u, title, headers) = try await dl.playable(url, audio: mode != "video")
                player.play(u, title: title, headers: headers)
            } catch {
                flash((error as? Downloader.Failure)?.message ?? error.localizedDescription)
            }
            opening = false
        }
    }
}

// MARK: - My files

struct FilesPage: View {
    @EnvironmentObject var dl: Downloader
    let flash: (String) -> Void
    @State private var preview: URL?
    @State private var share: URL?

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(alignment: .leading, spacing: 10) {
                    if dl.jobs.isEmpty {
                        VStack(spacing: 8) {
                            Image(systemName: "tray").font(.largeTitle).foregroundStyle(.secondary)
                            Text(t("لا توجد ملفات بعد.", "No files yet.")).foregroundStyle(.secondary)
                        }.frame(maxWidth: .infinity).padding(.top, 60)
                    }
                    ForEach(dl.jobs) { j in FileRow(job: j, flash: flash, preview: $preview, share: $share) }
                }.padding(16)
            }
            .background(pageBG.ignoresSafeArea())
            .navigationTitle(t("ملفاتي", "My files"))
            .toolbar {
                if dl.jobs.contains(where: { $0.status != .waiting && $0.status != .running }) {
                    Button(t("مسح المكتملة من القائمة", "Clear finished")) { dl.clearFinished() }.font(.footnote)
                }
            }
        }
        .sheet(item: $share) { url in ShareSheet(items: [url]) }
        .quickLookPreview($preview)
    }
}

/// One download: picture, name, state and what you can do with it (play, share, save to Photos, MP3, remove).
struct FileRow: View {
    @EnvironmentObject var dl: Downloader
    let job: Job
    let flash: (String) -> Void
    @Binding var preview: URL?
    @Binding var share: URL?
    @ObservedObject private var player = Player.shared

    var body: some View {
        let j = job
        HStack(alignment: .top, spacing: 12) {
            Thumb(url: dl.path(j), job: j)
                .onTapGesture { open(j) }
            VStack(alignment: .leading, spacing: 6) {
                Text(j.title.isEmpty ? j.url : j.title).font(.subheadline.bold()).lineLimit(2)
                Group {
                    switch j.status {
                    case .waiting: Text(t("بالانتظار", "Waiting")).foregroundStyle(.secondary)
                    case .running: Text(j.detail.isEmpty ? t("جاري التحميل", "Downloading") : j.detail).foregroundStyle(red)
                    case .done: Text(j.detail).foregroundStyle(.green)
                    case .cancelled: Text(t("أُلغي", "Cancelled")).foregroundStyle(.secondary)
                    case .failed: Text(t("فشل: ", "Failed: ") + (j.error ?? "")).foregroundStyle(red)
                    }
                }.font(.caption).lineLimit(3)
                if j.status == .running { ProgressView(value: j.progress).tint(red) }
                HStack(spacing: 8) {
                    switch j.status {
                    case .done:
                        if dl.path(j) != nil {
                            Button { open(j) } label: {
                                Label(j.isPlayable ? t("تشغيل", "Play") : t("فتح", "Open"), systemImage: j.isPlayable ? "play.fill" : "doc.text.magnifyingglass")
                            }
                            Button { share = dl.path(j) } label: { Label(t("مشاركة", "Share"), systemImage: "square.and.arrow.up") }
                        }
                        Menu {
                            if j.isVideo {
                                Button { dl.saveToPhotos(j) { ok in flash(ok ? t("تم الحفظ بالصور ✓", "Saved to Photos ✓") : t("ما انحفظ بالصور — اسمح للتطبيق من الإعدادات", "Not saved — allow Photos access in Settings")) } } label: {
                                    Label(t("حفظ بالصور", "Save to Photos"), systemImage: "photo.on.rectangle")
                                }
                            }
                            if j.isPlayable, (j.file as NSString?)?.pathExtension.lowercased() != "mp3" {
                                Button { dl.convertToMP3(j); flash(t("جاري التحويل إلى MP3…", "Converting to MP3…")) } label: {
                                    Label(t("تحويل إلى MP3", "Convert to MP3"), systemImage: "music.note")
                                }
                            }
                            Button(role: .destructive) { dl.remove(j.id, deleteFile: true) } label: { Label(t("حذف الملف", "Delete file"), systemImage: "trash") }
                            Button { dl.remove(j.id) } label: { Label(t("إزالة من القائمة فقط", "Remove from list only"), systemImage: "minus.circle") }
                        } label: { Image(systemName: "ellipsis.circle").font(.title3) }
                    case .waiting, .running:
                        Button(t("إلغاء", "Cancel")) { dl.cancel(j.id) }
                    default:
                        Button(t("إعادة المحاولة", "Retry")) { dl.retry(j.id) }
                        Button(t("إزالة", "Remove")) { dl.remove(j.id) }
                    }
                }.buttonStyle(.bordered).tint(.white).font(.caption)
            }
        }
        .padding(12).frame(maxWidth: .infinity, alignment: .leading)
        .background(card).clipShape(RoundedRectangle(cornerRadius: 14))
        .overlay(RoundedRectangle(cornerRadius: 14).stroke(line))
    }

    private func open(_ j: Job) {
        guard j.status == .done, let url = dl.path(j) else { return }
        if j.isPlayable { player.play(url, title: j.title.isEmpty ? url.deletingPathExtension().lastPathComponent : j.title) }
        else { preview = url }
    }
}

/// A small picture of the file: a frame of the video, the picture itself, or an icon.
struct Thumb: View {
    let url: URL?
    let job: Job
    @State private var image: UIImage?

    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 10).fill(Color(white: 0.16))
            if let image {
                Image(uiImage: image).resizable().scaledToFill()
            } else {
                Image(systemName: icon).font(.title2).foregroundStyle(.secondary)
            }
            if job.isVideo, image != nil {
                Image(systemName: "play.circle.fill").font(.title3).foregroundStyle(.white.opacity(0.9)).shadow(radius: 3)
            }
        }
        .frame(width: 70, height: 70).clipShape(RoundedRectangle(cornerRadius: 10))
        .task(id: job.file) { image = await Thumb.make(url, job) }
    }

    private var icon: String {
        switch job.status {
        case .running, .waiting: return "arrow.down.circle"
        case .failed, .cancelled: return "exclamationmark.triangle"
        default: return job.isAudio ? "music.note" : job.isVideo ? "film" : "doc"
        }
    }

    static func make(_ url: URL?, _ job: Job) async -> UIImage? {
        guard job.status == .done, let url else { return nil }
        if ["jpg", "jpeg", "png", "gif", "webp", "heic"].contains(url.pathExtension.lowercased()) { return UIImage(contentsOfFile: url.path) }
        guard job.isVideo else { return nil }
        let gen = AVAssetImageGenerator(asset: AVURLAsset(url: url))
        gen.appliesPreferredTrackTransform = true
        gen.maximumSize = CGSize(width: 240, height: 240)
        guard let frame = try? await gen.image(at: CMTime(seconds: 1, preferredTimescale: 600)) else { return nil }
        return UIImage(cgImage: frame.image)
    }
}

// MARK: - Settings

struct SettingsPage: View {
    @EnvironmentObject var dl: Downloader
    let flash: (String) -> Void
    @AppStorage("defaultMode") private var defaultMode = "video"
    @AppStorage("maxQuality") private var maxQuality = 1080
    @AppStorage("mp3Bitrate") private var mp3Bitrate = 192
    @AppStorage("notify") private var notify = true
    @AppStorage("autoPhotos") private var autoPhotos = false
    @AppStorage("backgroundPlay") private var backgroundPlay = true
    @AppStorage("autoPaste") private var autoPaste = true
    @AppStorage("youtubeHome") private var youtubeHome = "https://m.youtube.com/"
    @AppStorage("browserHome") private var browserHome = "https://www.google.com/"
    @ObservedObject private var proxies = Proxies.shared
    @State private var showProxies = false
    @State private var confirmDelete = false
    @State private var showAbout = false

    var body: some View {
        NavigationStack {
            Form {
                Section(t("التحميل", "Downloading")) {
                    Picker(t("النوع الافتراضي", "Default type"), selection: $defaultMode) {
                        Text(t("فيديو", "Video")).tag("video")
                        Text(t("صوت", "Audio")).tag("audio")
                        Text("MP3").tag("mp3")
                    }
                    Picker(t("أعلى جودة لليوتيوب", "Highest YouTube quality"), selection: $maxQuality) {
                        ForEach([1080, 720, 480, 360], id: \.self) { Text("\($0)p").tag($0) }
                    }
                    Picker(t("جودة MP3", "MP3 quality"), selection: $mp3Bitrate) {
                        ForEach([128, 192, 256, 320], id: \.self) { Text("\($0) kbps").tag($0) }
                    }
                    Toggle(t("حفظ الفيديو بالصور تلقائياً", "Save videos to Photos automatically"), isOn: $autoPhotos)
                    Toggle(t("لصق الرابط من الحافظة تلقائياً", "Paste the link from the clipboard automatically"), isOn: $autoPaste)
                }
                Section(t("الإشعارات والتشغيل", "Notifications and playback")) {
                    Toggle(t("إشعار من يكمل التحميل", "Notify when a download is done"), isOn: $notify)
                        .onChange(of: notify) { _, on in if on { Notify.setUp() } }
                    Toggle(t("يكمل التشغيل بالخلفية", "Keep playing in the background"), isOn: $backgroundPlay)
                }
                Section("YouTube") {
                    Picker(t("صفحة البداية", "Start page"), selection: $youtubeHome) {
                        Text("YouTube").tag("https://m.youtube.com/")
                        Text("YouTube Music").tag("https://music.youtube.com/")
                    }
                    .onChange(of: youtubeHome) { _, _ in Browser.shared.goHome() }
                    Button(t("مسح بيانات يوتيوب (تسجيل الخروج)", "Clear YouTube data (sign out)")) {
                        WKCleaner.clear { flash(t("تم المسح", "Cleared")); Browser.shared.goHome() }
                    }
                }
                Section(t("المتصفح", "Browser")) {
                    Picker(t("صفحة البداية", "Start page"), selection: $browserHome) {
                        Text("Google").tag("https://www.google.com/")
                        Text("DuckDuckGo").tag("https://duckduckgo.com/")
                        Text("Bing").tag("https://www.bing.com/")
                    }
                    Button { showProxies = true } label: {
                        LabeledContent(t("🛡 البروكسي (فتح المواقع المحجوبة)", "🛡 Proxy (open blocked sites)"),
                                       value: proxies.mode == "always" ? t("دائماً", "Always") : proxies.mode == "off" ? t("مطفّأ", "Off") : t("تلقائي", "Automatic"))
                    }.tint(.white)
                    Button(t("مسح بيانات المتصفح", "Clear browser data")) {
                        WebBrowser.shared.clearData { flash(t("تم المسح", "Cleared")) }
                    }
                }
                Section(t("الملفات", "Files")) {
                    LabeledContent(t("المساحة المستخدمة", "Space used"), value: dl.usedSpace)
                    Button(t("فتح مجلد الملفات", "Open the files folder")) {
                        if let u = URL(string: "shareddocuments://" + Downloader.folder.path) { UIApplication.shared.open(u) }
                    }
                    Button(t("حذف كل الملفات", "Delete all files"), role: .destructive) { confirmDelete = true }
                }
                Section {
                    Button(t("حول التطبيق", "About")) { showAbout = true }
                }
            }
            .navigationTitle(t("الإعدادات", "Settings"))
            .confirmationDialog(t("تحذف كل الملفات المحمّلة؟", "Delete all downloaded files?"), isPresented: $confirmDelete, titleVisibility: .visible) {
                Button(t("حذف الكل", "Delete all"), role: .destructive) { dl.deleteAll(); flash(t("تم الحذف", "Deleted")) }
            }
            .sheet(isPresented: $showAbout) { AboutView() }
            .sheet(isPresented: $showProxies) { ProxySheet(pageURL: WebBrowser.made?.url) }
        }
    }
}

struct AboutView: View {
    var body: some View {
        let version = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? ""
        VStack(spacing: 14) {
            Image("Logo").resizable().frame(width: 84, height: 84).clipShape(RoundedRectangle(cornerRadius: 18))
            Text("IBRA Download Manager \(version)").font(.title3.bold())
            Text(t("برمجة و تطوير ابراهيم الخزرجي", "Programmed and developed by Ibrahim Al-Khazraji"))
            Link(t("موقع البرامج: ibraprogram.netlify.app", "Apps website: ibraprogram.netlify.app"), destination: URL(string: "https://ibraprogram.netlify.app/")!)
            Link(t("تيليجرام: t.me/ibraprogram", "Telegram: t.me/ibraprogram"), destination: URL(string: "https://t.me/ibraprogram")!)
            Link(t("تيك توك: ibraprogram", "TikTok: ibraprogram"), destination: URL(string: "https://www.tiktok.com/@ibraprogram")!)
            Text(t("الملفات تُحفظ في تطبيق «الملفات» ← على iPhone ← IBRA", "Files are saved in the Files app → On My iPhone → IBRA")).font(.caption).foregroundStyle(.secondary)
        }
        .padding(24).presentationDetents([.medium])
    }
}

extension URL: @retroactive Identifiable { public var id: String { absoluteString } }

/// The system share sheet: Instagram, WhatsApp, Telegram, AirDrop, Save to Files, …
struct ShareSheet: UIViewControllerRepresentable {
    let items: [Any]
    func makeUIViewController(context: Context) -> UIActivityViewController { UIActivityViewController(activityItems: items, applicationActivities: nil) }
    func updateUIViewController(_ vc: UIActivityViewController, context: Context) {}
}
