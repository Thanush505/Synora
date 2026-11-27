import SwiftUI

public struct ContentView: View {
    public enum Tab: Hashable {
        case home
        case inbox
        case pair
        case settings
    }

    @EnvironmentObject private var appState: AppState
    @State private var selectedTab: Tab = .home

    public init() {}

    public var body: some View {
        TabView(selection: $selectedTab) {
            HomeView()
                .tabItem {
                    Label("Home", systemImage: "house.fill")
                }
                .tag(Tab.home)

            InboxView()
                .tabItem {
                    Label("Inbox", systemImage: "bell.badge")
                }
                .tag(Tab.inbox)

            PairingView()
                .tabItem {
                    Label("Pair", systemImage: "qrcode")
                }
                .tag(Tab.pair)

            SettingsView()
                .tabItem {
                    Label("Settings", systemImage: "gearshape")
                }
                .tag(Tab.settings)
        }
        .onChange(of: appState.selectedMessageId, initial: true) { _, messageId in
            if messageId != nil {
                selectedTab = .inbox
            }
        }
    }
}
