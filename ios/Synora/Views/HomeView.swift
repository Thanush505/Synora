import SwiftUI

#if canImport(UIKit)
import UIKit
#endif

public struct HomeView: View {
    @EnvironmentObject private var appState: AppState
    @EnvironmentObject private var notificationManager: NotificationManager

    public init() {}

    public var body: some View {
        NavigationStack {
            List {
                Section("Synora Companion") {
                    LabeledContent("Pairing Status", value: appState.isPaired ? "Paired" : "Not Paired")
                    if let creds = appState.credentials {
                        LabeledContent("Windows PC", value: creds.pairedWindowsDeviceName)
                    }
                    LabeledContent("Relay Status", value: appState.relayStatusText)
                    LabeledContent("Notifications", value: notificationManager.authorizationStatus.rawValue)
                }

                Section("Actions") {
                    Button("Check Relay Health") {
                        Task { await appState.checkRelayHealth() }
                    }
                    if notificationManager.authorizationStatus == .notDetermined {
                        Button("Allow Notifications") {
                            Task { _ = await notificationManager.requestAuthorization() }
                        }
                    } else if notificationManager.authorizationStatus == .denied {
                        Text("Notification permission is disabled. Enable Notifications in iOS Settings to receive alerts from your Windows PC.")
                            .font(.footnote)
                            .foregroundStyle(.secondary)
                        #if canImport(UIKit)
                        if let settingsUrl = URL(string: UIApplication.openSettingsURLString) {
                            Link("Open iOS Settings", destination: settingsUrl)
                        }
                        #endif
                    }
                }

                Section("APNs & Background Boundary") {
                    Text(notificationManager.apnsRegistrationNote)
                        .font(.footnote)
                        .foregroundStyle(.secondary)
                }
            }
            .navigationTitle("Synora")
        }
    }
}
