import SwiftUI

#if canImport(UIKit) && canImport(AVFoundation)
import AVFoundation
import UIKit

public struct QrScannerView: View {
    public let onCodeScanned: (String) -> Void
    @Environment(\.dismiss) private var dismiss
    @State private var cameraPermission: AVAuthorizationStatus = AVCaptureDevice.authorizationStatus(for: .video)

    private var isCameraHardwareAvailable: Bool {
        AVCaptureDevice.default(for: .video) != nil
    }

    public init(onCodeScanned: @escaping (String) -> Void) {
        self.onCodeScanned = onCodeScanned
    }

    public var body: some View {
        NavigationStack {
            Group {
                if !isCameraHardwareAvailable {
                    ContentUnavailableView {
                        Label("Camera Unavailable", systemImage: "camera.badge.ellipsis")
                    } description: {
                        Text("No camera is available on this device or iOS Simulator. Cancel and paste the synora://pair URI or enter the 8-character manual code instead.")
                    } actions: {
                        Button("Use Manual Pairing") { dismiss() }
                            .buttonStyle(.borderedProminent)
                    }
                } else {
                    switch cameraPermission {
                    case .authorized:
                        QrCameraPreviewRepresentable { scanned in
                            onCodeScanned(scanned)
                            dismiss()
                        }
                        .ignoresSafeArea(edges: .bottom)

                    case .notDetermined:
                        VStack(spacing: 16) {
                            ProgressView()
                            Text("Requesting camera access for QR pairing…")
                                .font(.subheadline)
                                .foregroundStyle(.secondary)
                        }
                        .task {
                            let granted = await AVCaptureDevice.requestAccess(for: .video)
                            cameraPermission = granted ? .authorized : AVCaptureDevice.authorizationStatus(for: .video)
                        }

                    case .restricted:
                        ContentUnavailableView {
                            Label("Camera Restricted", systemImage: "lock.shield")
                        } description: {
                            Text("Camera access is restricted by device policy or Screen Time. Use the 8-character manual pairing code instead.")
                        } actions: {
                            Button("Use Manual Pairing") { dismiss() }
                                .buttonStyle(.borderedProminent)
                        }

                    case .denied:
                        ContentUnavailableView {
                            Label("Camera Access Denied", systemImage: "camera.fill")
                        } description: {
                            Text("Allow Camera access in iOS Settings to scan the Synora pairing QR code, or use Manual Pairing instead.")
                        } actions: {
                            if let settingsUrl = URL(string: UIApplication.openSettingsURLString) {
                                Link("Open iOS Settings", destination: settingsUrl)
                                    .buttonStyle(.borderedProminent)
                            }
                        }

                    @unknown default:
                        ContentUnavailableView(
                            "Camera Unavailable",
                            systemImage: "camera.fill",
                            description: Text("Use Manual Pairing instead.")
                        )
                    }
                }
            }
            .navigationTitle("Scan Pairing QR")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Cancel") { dismiss() }
                }
            }
        }
    }
}

private struct QrCameraPreviewRepresentable: UIViewControllerRepresentable {
    let onScanned: (String) -> Void

    func makeUIViewController(context: Context) -> QrScannerViewController {
        let controller = QrScannerViewController()
        controller.onScanned = onScanned
        return controller
    }

    func updateUIViewController(_ uiViewController: QrScannerViewController, context: Context) {}
}

private final class QrScannerViewController: UIViewController, AVCaptureMetadataOutputObjectsDelegate {
    var onScanned: ((String) -> Void)?
    private let captureSession = AVCaptureSession()
    private let sessionQueue = DispatchQueue(label: "com.synora.ios.qr-capture", qos: .userInitiated)
    private var previewLayer: AVCaptureVideoPreviewLayer?
    private var didEmit = false

    override func viewDidLoad() {
        super.viewDidLoad()
        view.backgroundColor = .black

        guard let videoDevice = AVCaptureDevice.default(for: .video),
              let videoInput = try? AVCaptureDeviceInput(device: videoDevice),
              captureSession.canAddInput(videoInput) else {
            return
        }
        captureSession.addInput(videoInput)

        let metadataOutput = AVCaptureMetadataOutput()
        guard captureSession.canAddOutput(metadataOutput) else { return }
        captureSession.addOutput(metadataOutput)
        metadataOutput.setMetadataObjectsDelegate(self, queue: DispatchQueue.main)
        metadataOutput.metadataObjectTypes = [.qr]

        let preview = AVCaptureVideoPreviewLayer(session: captureSession)
        preview.frame = view.layer.bounds
        preview.videoGravity = .resizeAspectFill
        view.layer.addSublayer(preview)
        previewLayer = preview
    }

    override func viewDidLayoutSubviews() {
        super.viewDidLayoutSubviews()
        previewLayer?.frame = view.layer.bounds
    }

    override func viewWillAppear(_ animated: Bool) {
        super.viewWillAppear(animated)
        let session = captureSession
        sessionQueue.async {
            if !session.isRunning {
                session.startRunning()
            }
        }
    }

    override func viewWillDisappear(_ animated: Bool) {
        super.viewWillDisappear(animated)
        let session = captureSession
        sessionQueue.async {
            if session.isRunning {
                session.stopRunning()
            }
        }
    }

    func metadataOutput(
        _ output: AVCaptureMetadataOutput,
        didOutput metadataObjects: [AVMetadataObject],
        from connection: AVCaptureConnection
    ) {
        guard !didEmit,
              let readable = metadataObjects.first as? AVMetadataMachineReadableCodeObject,
              let value = readable.stringValue,
              !value.isEmpty else {
            return
        }

        didEmit = true
        let session = captureSession
        sessionQueue.async {
            if session.isRunning {
                session.stopRunning()
            }
        }
        onScanned?(value)
    }
}
#endif
