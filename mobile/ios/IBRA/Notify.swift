import UserNotifications

/// "Download complete" (and failures) as phone notifications — shown even while the app is open.
final class Notify: NSObject, UNUserNotificationCenterDelegate {
    static let shared = Notify()

    static func setUp() {
        let center = UNUserNotificationCenter.current()
        center.delegate = shared
        // the build's screenshots are taken without the "allow notifications" question on top
        if UserDefaults.standard.bool(forKey: "noNotifyPrompt") { return }
        center.requestAuthorization(options: [.alert, .sound, .badge]) { _, _ in }
    }

    static func post(_ title: String, _ body: String) {
        guard Prefs.notify else { return }
        let content = UNMutableNotificationContent()
        content.title = title
        content.body = body
        content.sound = .default
        UNUserNotificationCenter.current().add(UNNotificationRequest(identifier: UUID().uuidString, content: content, trigger: nil))
    }

    func userNotificationCenter(_ center: UNUserNotificationCenter, willPresent notification: UNNotification,
                                withCompletionHandler done: @escaping (UNNotificationPresentationOptions) -> Void) {
        done([.banner, .sound, .list])
    }
}
