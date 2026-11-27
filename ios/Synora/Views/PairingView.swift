import SwiftUI

public struct PairingView: View {
    @EnvironmentObject private var appState: AppState
    @State private var pairingInput: String = ""
    @State private var manualRelayUrl: String = ""
    @State private var manualCode: String = ""
    @State private var deviceName: String = "iPhone"
    @State private var showingQrScanner: Bool = false

    public init() {}

    public var body: some View {
        NavigationStack {
            Form {
                Section("Device Name") {
                    TextField("This iPhone Name", text: $deviceName)
                }

                Section("QR Code Pairing") {
                    #if canImport(UIKit) && canImport(AVFoundation)
                    Button {
                        showingQrScanner = true
                    } label: {
                        Label("Scan Windows QR Code", systemImage: "qrcode.viewfinder")
                    }
                    .disabled(appState.isPairingInProgress)
                    #endif

                    TextField("Or paste synora://pair?... URI", text: $pairingInput, axis: .vertical)
                        .lineLimit(3...5)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()

                    Button("Complete QR Pairing") {
                        Task {
                            await appState.completePairing(rawPayload: pairingInput, iosDeviceName: deviceName)
                        }
                    }
                    .disabled(appState.isPairingInProgress || pairingInput.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                }

                Section("Manual 8-Character Code") {
                    TextField("Relay URL (https://...)", text: $manualRelayUrl)
                        .keyboardType(.URL)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()

                    TextField("8-Character Code", text: $manualCode)
                        .textInputAutocapitalization(.characters)
                        .autocorrectionDisabled()

                    Button("Pair with Code") {
                        Task {
                            await appState.completeManualCodePairing(
                                relayBaseUrl: manualRelayUrl,
                                manualCode: manualCode,
                                iosDeviceName: deviceName
                            )
                        }
                    }
                    .disabled(appState.isPairingInProgress || manualRelayUrl.isEmpty || manualCode.isEmpty)
                }

                if appState.isPairingInProgress {
                    Section {
                        HStack(spacing: 12) {
                            ProgressView()
                            Text("Completing pairing with Synora Relay…")
                                .font(.footnote)
                        }
                    }
                }

                if let status = appState.statusMessage {
                    Section("Pairing Result") {
                        Label(
                            status,
                            systemImage: appState.pairingSucceeded ? "checkmark.circle.fill" : "exclamationmark.triangle.fill"
                        )
                        .foregroundStyle(appState.pairingSucceeded ? .green : .orange)
                        .font(.footnote)
                    }
                }
            }
            .navigationTitle("Pairing")
            #if canImport(UIKit) && canImport(AVFoundation)
            .sheet(isPresented: $showingQrScanner) {
                QrScannerView { scanned in
                    pairingInput = scanned
                    Task {
                        await appState.completePairing(rawPayload: scanned, iosDeviceName: deviceName)
                    }
                }
            }
            #endif
        }
    }
}
