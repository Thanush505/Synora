import SwiftUI

public struct InboxView: View {
    @EnvironmentObject private var appState: AppState
    @State private var navigationPath: [String] = []

    public init() {}

    public var body: some View {
        NavigationStack(path: $navigationPath) {
            Group {
                if appState.notifications.isEmpty {
                    ContentUnavailableView(
                        "No Forwarded Notifications",
                        systemImage: "bell.slash",
                        description: Text("Notifications forwarded from your paired Windows PC via APNs will appear here.")
                    )
                } else {
                    List {
                        ForEach(appState.notifications) { item in
                            NavigationLink(value: item.messageId) {
                                HStack(alignment: .top, spacing: 10) {
                                    Circle()
                                        .fill(item.isRead ? Color.clear : Color.accentColor)
                                        .frame(width: 8, height: 8)
                                        .padding(.top, 6)

                                    VStack(alignment: .leading, spacing: 4) {
                                        HStack {
                                            Text(item.sourceAppName)
                                                .font(.caption)
                                                .foregroundStyle(.secondary)
                                            Spacer()
                                            Text(item.createdUtc, style: .time)
                                                .font(.caption2)
                                                .foregroundStyle(.tertiary)
                                        }
                                        Text(item.displayTitle)
                                            .font(.headline)
                                            .lineLimit(1)
                                        Text(item.displayBody)
                                            .font(.subheadline)
                                            .foregroundStyle(.secondary)
                                            .lineLimit(2)
                                    }
                                }
                            }
                        }
                        .onDelete { offsets in
                            appState.deleteNotification(at: offsets)
                        }
                    }
                }
            }
            .navigationTitle("Inbox")
            .navigationDestination(for: String.self) { messageId in
                if let item = appState.notifications.first(where: { $0.messageId == messageId }) {
                    NotificationDetailView(item: item)
                        .onAppear { appState.markAsRead(messageId: item.messageId) }
                } else {
                    ContentUnavailableView(
                        "Notification Unavailable",
                        systemImage: "bell.slash",
                        description: Text("This notification was deleted or has expired.")
                    )
                }
            }
            .toolbar {
                if !appState.notifications.isEmpty {
                    Button("Clear All", role: .destructive) {
                        navigationPath.removeAll()
                        appState.clearInbox()
                    }
                }
            }
            .onChange(of: appState.selectedMessageId, initial: true) { _, messageId in
                guard let messageId else { return }
                if appState.notifications.contains(where: { $0.messageId == messageId }) {
                    navigationPath = [messageId]
                }
                appState.selectedMessageId = nil
            }
        }
    }
}

public struct NotificationDetailView: View {
    public let item: InboxNotificationItem

    public init(item: InboxNotificationItem) {
        self.item = item
    }

    public var body: some View {
        List {
            Section("Source") {
                LabeledContent("Application", value: item.sourceAppName)
                if let appId = item.sourceAppId {
                    LabeledContent("Identifier", value: appId)
                }
                LabeledContent("Received", value: item.receivedUtc.formatted(date: .abbreviated, time: .standard))
            }

            Section("Notification") {
                Text(item.displayTitle)
                    .font(.headline)
                Text(item.displayBody)
                    .font(.body)
            }
        }
        .navigationTitle("Details")
    }
}
