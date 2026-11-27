import SwiftUI

public struct SettingsView: View {
    @EnvironmentObject private var appState: AppState

    public init() {}

    public var body: some View {
        NavigationStack {
            Form {
                Section("Relay Configuration") {
                    TextField("https://relay.example.com", text: $appState.relayUrlInput)
                        .keyboardType(.URL)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                }

                if let creds = appState.credentials {
                    Section("Paired Windows Device") {
                        LabeledContent("Windows PC", value: creds.pairedWindowsDeviceName)
                        LabeledContent("Windows ID", value: creds.pairedWindowsDeviceId)
                        LabeledContent("iOS Device ID", value: creds.iosDeviceId)
                        LabeledContent("Paired On", value: creds.pairedAtUtc.formatted(date: .abbreviated, time: .shortened))
                        LabeledContent("Relay Status", value: appState.relayStatusText)

                        Button("Refresh Connection Status") {
                            Task { await appState.refreshPairedDeviceStatus() }
                        }

                        Button("Disconnect & Unpair", role: .destructive) {
                            Task { await appState.unpair() }
                        }
                    }
                }

                Section("Security & Background Limits") {
                    Text("Credentials are stored in Apple Keychain (AfterFirstUnlockThisDeviceOnly) and never exposed in UI or logs. Reliable background delivery requires APNs on a signed physical iPhone.")
                        .font(.footnote)
                        .foregroundStyle(.secondary)
                }
            }
            .navigationTitle("Settings")
        }
    }
}
