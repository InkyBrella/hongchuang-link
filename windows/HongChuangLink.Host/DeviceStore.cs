using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HongChuangLink.Core;

namespace HongChuangLink.Host;

/// <summary>
/// Persistent store for paired devices, the local device's stable identifier, and connection preferences.
/// Credentials are stored only as SHA-256 hashes. The backing file is DPAPI-protected when available.
/// </summary>
public sealed class DeviceStore : IDisposable
{
    public const string ModeNever = "never";
    public const string ModeDefaultOnly = "defaultOnly";
    public const string ModeAllPaired = "allPaired";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly TimeProvider _clock;
    private readonly string _file;
    private readonly string _directory;
    private DeviceState _state;
    private bool _disposed;

    /// <summary>
    /// Raised after any persisted mutation (pairing, rename, online state, revocation, preferences).
    /// </summary>
    public event Action? StateChanged;

    public DeviceStore(string stateDirectory, TimeProvider? clock = null)
    {
        if (string.IsNullOrWhiteSpace(stateDirectory))
        {
            throw new ArgumentException("A state directory is required.", nameof(stateDirectory));
        }

        _directory = Path.GetFullPath(stateDirectory);
        Directory.CreateDirectory(_directory);
        _file = Path.Combine(_directory, "devices.json");
        _clock = clock ?? TimeProvider.System;
        _state = Load();
    }

    public bool AutoScanEnabled
    {
        get { lock (_gate) return _state.AutoScanEnabled; }
    }

    public string AutoConnectMode
    {
        get { lock (_gate) return _state.AutoConnectMode; }
    }

    public static bool IsValidMode(string? mode) =>
        mode is ModeNever or ModeDefaultOnly or ModeAllPaired;

    public static string NormalizeMode(string? mode) =>
        IsValidMode(mode) ? mode! : ModeDefaultOnly;

    public IReadOnlyList<PairedDeviceInfo> GetDevices()
    {
        lock (_gate)
        {
            return _state.Devices
                .OrderByDescending(device => device.IsDefault)
                .ThenBy(device => device.DeviceName, StringComparer.OrdinalIgnoreCase)
                .Select(ToInfoLocked)
                .ToArray();
        }
    }

    public bool HasAnyDevice
    {
        get { lock (_gate) return _state.Devices.Count > 0; }
    }

    public bool HasOnlineDevice
    {
        get { lock (_gate) return _state.Devices.Any(device => device.IsOnline); }
    }

    public PairedDeviceInfo? GetDevice(string? deviceId)
    {
        lock (_gate)
        {
            var device = FindLocked(deviceId);
            return device is null ? null : ToInfoLocked(device);
        }
    }

    public string? FindDeviceIdByCredential(string? credential)
    {
        if (string.IsNullOrEmpty(credential))
        {
            return null;
        }

        var hash = HashCredential(credential);
        lock (_gate)
        {
            foreach (var device in _state.Devices)
            {
                if (CryptographicOperations.FixedTimeEquals(Convert.FromHexString(device.CredentialHash), hash))
                {
                    return device.DeviceId;
                }
            }
        }

        return null;
    }

    public (string DeviceId, string Credential)? AddDevice(string deviceName, string platform, string? lastKnownIp)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return null;
            }

            var credential = NewSecret(32);
            var deviceId = NewSecret(16);
            var device = CreateEntry(deviceId, credential, deviceName, platform, lastKnownIp);
            _state.Devices.Add(device);
            SaveLocked();
            return (deviceId, credential);
        }
    }

    /// <summary>
    /// Persists a device credential that was minted elsewhere (for example the QR invitation flow).
    /// The credential is stored only as a hash.
    /// </summary>
    public bool RecordDevice(string deviceId, string credential, string? deviceName, string? platform,
        string? lastKnownIp)
    {
        if (string.IsNullOrEmpty(deviceId) || string.IsNullOrEmpty(credential))
        {
            return false;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return false;
            }

            if (FindLocked(deviceId) is not null)
            {
                return false;
            }

            _state.Devices.Add(CreateEntry(deviceId, credential, deviceName, platform, lastKnownIp));
            SaveLocked();
            return true;
        }
    }

    private DeviceEntry CreateEntry(string deviceId, string credential, string? deviceName, string? platform,
        string? lastKnownIp)
    {
        var now = _clock.GetUtcNow();
        return new DeviceEntry
        {
            DeviceId = deviceId,
            DeviceName = CleanName(deviceName, platform),
            Platform = NormalizePlatform(platform),
            CredentialHash = Convert.ToHexStringLower(HashCredential(credential)),
            LastKnownIp = NormalizeIp(lastKnownIp),
            IsDefault = _state.Devices.Count == 0,
            PairedAtUtc = now,
            LastSeenUtc = now,
            IsOnline = false
        };
    }

    public bool SetDefault(string? deviceId)
    {
        lock (_gate)
        {
            var target = FindLocked(deviceId);
            if (target is null)
            {
                return false;
            }

            foreach (var device in _state.Devices)
            {
                device.IsDefault = ReferenceEquals(device, target);
            }

            SaveLocked();
            return true;
        }
    }

    public bool Revoke(string? deviceId)
    {
        lock (_gate)
        {
            var target = FindLocked(deviceId);
            if (target is null)
            {
                return false;
            }

            var wasDefault = target.IsDefault;
            _state.Devices.Remove(target);
            if (wasDefault && _state.Devices.Count > 0)
            {
                _state.Devices[0].IsDefault = true;
            }

            SaveLocked();
            return true;
        }
    }

    public bool UpdatePreferences(bool autoScanEnabled, string? autoConnectMode)
    {
        lock (_gate)
        {
            var normalized = NormalizeMode(autoConnectMode);
            if (_state.AutoScanEnabled == autoScanEnabled && _state.AutoConnectMode == normalized)
            {
                return false;
            }

            _state.AutoScanEnabled = autoScanEnabled;
            _state.AutoConnectMode = normalized;
            SaveLocked();
            return true;
        }
    }

    public void MarkSeen(string? deviceId, string? ipAddress)
    {
        lock (_gate)
        {
            var device = FindLocked(deviceId);
            if (device is null)
            {
                return;
            }

            device.LastSeenUtc = _clock.GetUtcNow();
            var normalized = NormalizeIp(ipAddress);
            if (normalized is not null)
            {
                device.LastKnownIp = normalized;
            }

            SaveLocked();
        }
    }

    public bool SetOnline(string? deviceId, bool online)
    {
        lock (_gate)
        {
            var device = FindLocked(deviceId);
            if (device is null)
            {
                return false;
            }

            device.IsOnline = online;
            if (online)
            {
                device.LastSeenUtc = _clock.GetUtcNow();
            }

            SaveLocked();
            return true;
        }
    }

    public bool RenameDevice(string? deviceId, string? name)
    {
        lock (_gate)
        {
            var device = FindLocked(deviceId);
            if (device is null)
            {
                return false;
            }

            var cleaned = CleanName(name, device.Platform);
            if (string.Equals(device.DeviceName, cleaned, StringComparison.Ordinal))
            {
                return false;
            }

            device.DeviceName = cleaned;
            SaveLocked();
            return true;
        }
    }

    private DeviceEntry? FindLocked(string? deviceId)
    {
        if (string.IsNullOrEmpty(deviceId))
        {
            return null;
        }

        return _state.Devices.FirstOrDefault(device =>
            string.Equals(device.DeviceId, deviceId, StringComparison.Ordinal));
    }

    private static PairedDeviceInfo ToInfoLocked(DeviceEntry device) =>
        new(device.DeviceId, device.DeviceName, device.Platform, device.LastKnownIp ?? string.Empty, device.IsDefault,
            device.IsOnline, device.PairedAtUtc, device.LastSeenUtc);

    private static string? NormalizeIp(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip) || !System.Net.IPAddress.TryParse(ip, out var parsed) ||
            parsed.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            return null;
        }

        return parsed.ToString();
    }

    private static string NormalizePlatform(string? platform) =>
        string.Equals(platform, "windows", StringComparison.OrdinalIgnoreCase) ? "windows" : "harmonyos";

    private static string CleanName(string? name, string? platform)
    {
        var trimmed = name?.Trim();
        if (!string.IsNullOrEmpty(trimmed) && trimmed.Length <= 80)
        {
            return trimmed;
        }

        return NormalizePlatform(platform) == "windows" ? "Windows 电脑" : "HarmonyOS 手机";
    }

    private DeviceState Load()
    {
        if (!File.Exists(_file))
        {
            return NewState();
        }

        try
        {
            var protectedBytes = File.ReadAllBytes(_file);
            var plain = Dpapi.Unprotect(protectedBytes);
            try
            {
                var parsed = JsonSerializer.Deserialize<DeviceState>(plain, JsonOptions);
                if (parsed is null)
                {
                    return NewState();
                }

                var state = new DeviceState
                {
                    AutoScanEnabled = parsed.AutoScanEnabled,
                    AutoConnectMode = NormalizeMode(parsed.AutoConnectMode)
                };
                foreach (var device in parsed.Devices ?? [])
                {
                    if (string.IsNullOrEmpty(device.DeviceId) || string.IsNullOrEmpty(device.CredentialHash) ||
                        device.CredentialHash.Length != 64)
                    {
                        continue;
                    }

                    device.Platform = NormalizePlatform(device.Platform);
                    device.DeviceName = CleanName(device.DeviceName, device.Platform);
                    device.LastKnownIp = NormalizeIp(device.LastKnownIp);
                    device.IsOnline = false;
                    state.Devices.Add(device);
                }

                NormalizeDefaults(state);
                return state;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
        catch (Exception error) when (error is IOException or JsonException or CryptographicException or
            UnauthorizedAccessException or FormatException or ArgumentException)
        {
            return NewState();
        }
    }

    private static DeviceState NewState() => new()
    {
        AutoScanEnabled = true,
        AutoConnectMode = ModeDefaultOnly,
        Devices = []
    };

    private static void NormalizeDefaults(DeviceState state)
    {
        if (state.Devices.Count == 0)
        {
            return;
        }

        var defaults = state.Devices.Where(device => device.IsDefault).ToArray();
        if (defaults.Length == 1)
        {
            return;
        }

        foreach (var device in state.Devices)
        {
            device.IsDefault = false;
        }

        state.Devices[0].IsDefault = true;
    }

    private void SaveLocked()
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(_state, JsonOptions);
        try
        {
            var encrypted = Dpapi.Protect(plain);
            var temporary = _file + ".tmp";
            File.WriteAllBytes(temporary, encrypted);
            File.Move(temporary, _file, true);
            CryptographicOperations.ZeroMemory(encrypted);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }

        try
        {
            StateChanged?.Invoke();
        }
        catch (Exception)
        {
            // Observers must not break persistence.
        }
    }

    private static byte[] HashCredential(string credential) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(credential));

    private static string NewSecret(int size) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(size))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
        }
    }

    private sealed class DeviceState
    {
        public bool AutoScanEnabled { get; set; } = true;
        public string AutoConnectMode { get; set; } = ModeDefaultOnly;
        public List<DeviceEntry> Devices { get; set; } = [];
    }

    private sealed class DeviceEntry
    {
        public string DeviceId { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public string Platform { get; set; } = "harmonyos";
        public string CredentialHash { get; set; } = string.Empty;
        public string? LastKnownIp { get; set; }
        public bool IsDefault { get; set; }
        public DateTimeOffset PairedAtUtc { get; set; }
        public DateTimeOffset LastSeenUtc { get; set; }
        public bool IsOnline { get; set; }
    }
}
