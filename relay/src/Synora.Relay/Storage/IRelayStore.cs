using System.Text;
using System.Text.Json;
using Synora.Relay.Models;
using Synora.Relay.Security;

namespace Synora.Relay.Storage;

/// <summary>
/// Persistence abstraction for device registrations, pairing sessions, and bounded delivery dedup records.
/// Intentionally never stores notification titles or bodies.
/// </summary>
public interface IRelayStore
{
    RegisteredDeviceRecord? GetDevice(string deviceId);
    RegisteredDeviceRecord? FindDeviceByTokenHash(string tokenHash);
    void UpsertDevice(RegisteredDeviceRecord device);

    PairingSessionRecord? GetPairingSession(string pairingSessionId);
    PairingSessionRecord? FindPendingPairingByManualCodeHash(string manualCodeHash);
    void UpsertPairingSession(PairingSessionRecord session);

    bool TryRecordDeliveryIfNew(DeliveryAuditRecord record, int maxRecords);
    void UpdateDeliveryOutcome(string messageId, string outcome, string deliveryState, string errorCategory);
    void RemoveDelivery(string messageId);
    IReadOnlyList<DeliveryAuditRecord> GetRecentDeliveries();
}

/// <summary>
/// Thread-safe JSON-file-backed store for local/development relay persistence with atomic temp-file replacement.
/// </summary>
public sealed class JsonFileRelayStore : IRelayStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _filePath;
    private readonly Lock _syncLock = new();
    private RelayPersistedState _state;

    public JsonFileRelayStore(string filePath)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath)
            ? throw new ArgumentNullException(nameof(filePath))
            : filePath;
        _state = LoadFromDisk();
    }

    public RegisteredDeviceRecord? GetDevice(string deviceId)
    {
        lock (_syncLock)
        {
            return _state.Devices.GetValueOrDefault(deviceId);
        }
    }

    public RegisteredDeviceRecord? FindDeviceByTokenHash(string tokenHash)
    {
        lock (_syncLock)
        {
            return _state.Devices.Values.FirstOrDefault(
                d => string.Equals(d.TokenHash, tokenHash, StringComparison.Ordinal));
        }
    }

    public void UpsertDevice(RegisteredDeviceRecord device)
    {
        lock (_syncLock)
        {
            _state.Devices[device.DeviceId] = device;
            SaveToDiskLocked();
        }
    }

    public PairingSessionRecord? GetPairingSession(string pairingSessionId)
    {
        lock (_syncLock)
        {
            return _state.PairingSessions.GetValueOrDefault(pairingSessionId);
        }
    }

    public PairingSessionRecord? FindPendingPairingByManualCodeHash(string manualCodeHash)
    {
        lock (_syncLock)
        {
            return _state.PairingSessions.Values.FirstOrDefault(s =>
                s.Status == PairingSessionStatus.Pending
                && RelayAuthService.ConstantTimeEqualsHex(s.ManualCodeHash, manualCodeHash));
        }
    }

    public void UpsertPairingSession(PairingSessionRecord session)
    {
        lock (_syncLock)
        {
            _state.PairingSessions[session.PairingSessionId] = session;
            PruneStaleSessionsLocked(DateTimeOffset.UtcNow);
            SaveToDiskLocked();
        }
    }

    public bool TryRecordDeliveryIfNew(DeliveryAuditRecord record, int maxRecords)
    {
        lock (_syncLock)
        {
            if (_state.Deliveries.Any(d => string.Equals(d.MessageId, record.MessageId, StringComparison.Ordinal)))
            {
                return false;
            }

            _state.Deliveries.Add(record);
            while (_state.Deliveries.Count > Math.Max(100, maxRecords))
            {
                _state.Deliveries.RemoveAt(0);
            }

            SaveToDiskLocked();
            return true;
        }
    }

    public void UpdateDeliveryOutcome(string messageId, string outcome, string deliveryState, string errorCategory)
    {
        lock (_syncLock)
        {
            int idx = _state.Deliveries.FindIndex(d => string.Equals(d.MessageId, messageId, StringComparison.Ordinal));
            if (idx < 0)
            {
                return;
            }

            _state.Deliveries[idx] = _state.Deliveries[idx] with
            {
                Outcome = outcome,
                DeliveryState = deliveryState,
                ErrorCategory = errorCategory
            };
            SaveToDiskLocked();
        }
    }

    public void RemoveDelivery(string messageId)
    {
        lock (_syncLock)
        {
            int removed = _state.Deliveries.RemoveAll(d => string.Equals(d.MessageId, messageId, StringComparison.Ordinal));
            if (removed > 0)
            {
                SaveToDiskLocked();
            }
        }
    }

    public IReadOnlyList<DeliveryAuditRecord> GetRecentDeliveries()
    {
        lock (_syncLock)
        {
            return _state.Deliveries.ToList();
        }
    }

    private void PruneStaleSessionsLocked(DateTimeOffset now)
    {
        DateTimeOffset cutoff = now.AddHours(-24);
        List<string> staleKeys = _state.PairingSessions
            .Where(kvp => kvp.Value.ExpiresUtc < cutoff && kvp.Value.Status != PairingSessionStatus.Pending)
            .Select(kvp => kvp.Key)
            .ToList();

        foreach (string key in staleKeys)
        {
            _state.PairingSessions.Remove(key);
        }
    }

    private RelayPersistedState LoadFromDisk()
    {
        if (!File.Exists(_filePath))
        {
            return new RelayPersistedState();
        }

        try
        {
            string json = File.ReadAllText(_filePath, Encoding.UTF8);
            return JsonSerializer.Deserialize<RelayPersistedState>(json, JsonOptions) ?? new RelayPersistedState();
        }
        catch
        {
            try
            {
                File.Copy(_filePath, $"{_filePath}.corrupt", overwrite: true);
            }
            catch
            {
                // Best-effort backup of corrupted state file.
            }

            return new RelayPersistedState();
        }
    }

    private void SaveToDiskLocked()
    {
        string? dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string temp = $"{_filePath}.tmp";
        string json = JsonSerializer.Serialize(_state, JsonOptions);
        File.WriteAllText(temp, json, Encoding.UTF8);
        File.Move(temp, _filePath, overwrite: true);
    }

    private sealed class RelayPersistedState
    {
        public Dictionary<string, RegisteredDeviceRecord> Devices { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, PairingSessionRecord> PairingSessions { get; set; } = new(StringComparer.Ordinal);
        public List<DeliveryAuditRecord> Deliveries { get; set; } = [];
    }
}
