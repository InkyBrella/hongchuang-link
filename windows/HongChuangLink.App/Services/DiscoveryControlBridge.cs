using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace HongChuangLink.App.Services;

public sealed record DiscoveredDeviceSnapshot(
    string InstanceId,
    string DeviceName,
    string Platform,
    string IpAddress,
    int HttpsPort,
    DateTimeOffset LastSeenUtc,
    bool IsAlreadyPaired);

public sealed record PairedDeviceSnapshot(
    string DeviceId,
    string DeviceName,
    string Platform,
    string LastKnownIp,
    bool IsDefault,
    bool IsOnline,
    DateTimeOffset PairedAtUtc,
    DateTimeOffset LastSeenUtc);

public sealed record PendingPairRequestSnapshot(
    string RequestId,
    string ClientName,
    string Platform,
    string RemoteIp,
    string VerificationCode,
    DateTimeOffset ExpiresAtUtc);

public sealed record ConnectionPreferencesSnapshot(
    bool IsBackendSupported,
    bool HasAuthorizedPairedDevice,
    bool AutoScanEnabled,
    string AutoConnectMode);

public static class DiscoveryControlBridge
{
    private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;
    private const string DefaultAutoConnectMode = "defaultOnly";

    private static readonly ConditionalWeakTable<DiagnosticsHostService, List<Delegate>> Subscriptions = new();

    public static bool IsBackendSupported(DiagnosticsHostService host)
    {
        ArgumentNullException.ThrowIfNull(host);
        var type = host.GetType();
        return FindMethod(type, "GetDiscoveredDevices") is not null
            || FindMethod(type, "GetPairedDevices") is not null
            || FindMethod(type, "GetPendingPairRequests") is not null
            || FindMethod(type, "ScanNowAsync") is not null
            || type.GetEvent("DevicesStateChanged", PublicInstance) is not null;
    }

    public static ConnectionPreferencesSnapshot GetPreferences(DiagnosticsHostService host)
    {
        ArgumentNullException.ThrowIfNull(host);
        var supported = IsBackendSupported(host);
        var hasPaired = ReadBool(host, "HasAuthorizedPairedDevice")
            ?? (host.IsRunning && host.Pairing is { IsPaired: true });
        var autoScan = ReadBool(host, "AutoScanEnabled") ?? true;
        var mode = ReadString(host, "AutoConnectMode");
        if (mode is not ("never" or "defaultOnly" or "allPaired"))
        {
            mode = DefaultAutoConnectMode;
        }

        return new ConnectionPreferencesSnapshot(supported, hasPaired, autoScan, mode);
    }

    public static bool TrySubscribeStateChanged(DiagnosticsHostService host, Action callback)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(callback);

        var eventInfo = host.GetType().GetEvent("DevicesStateChanged", PublicInstance);
        if (eventInfo?.EventHandlerType is not { } handlerType)
        {
            return false;
        }

        try
        {
            var invoke = handlerType.GetMethod("Invoke");
            if (invoke is null)
            {
                return false;
            }

            var parameterCount = invoke.GetParameters().Length;
            var sink = new StateChangedSink(callback);
            var sinkMethod = parameterCount switch
            {
                0 => typeof(StateChangedSink).GetMethod(nameof(StateChangedSink.OnChangedWithoutArguments)),
                2 => typeof(StateChangedSink).GetMethod(nameof(StateChangedSink.OnChanged)),
                _ => null,
            };
            if (sinkMethod is null)
            {
                return false;
            }

            var handler = Delegate.CreateDelegate(handlerType, sink, sinkMethod);
            eventInfo.AddEventHandler(host, handler);
            Subscriptions.GetOrCreateValue(host).Add(handler);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or MethodAccessException or InvalidOperationException or NotSupportedException)
        {
            return false;
        }
    }

    public static IReadOnlyList<DiscoveredDeviceSnapshot> GetDiscoveredDevices(DiagnosticsHostService host)
    {
        ArgumentNullException.ThrowIfNull(host);
        var snapshots = new List<DiscoveredDeviceSnapshot>();
        foreach (var item in InvokeList(host, "GetDiscoveredDevices"))
        {
            snapshots.Add(new DiscoveredDeviceSnapshot(
                ReadString(item, "InstanceId"),
                ReadString(item, "DeviceName"),
                ReadString(item, "Platform"),
                ReadString(item, "IpAddress"),
                ReadInt(item, "HttpsPort"),
                ReadTimestamp(item, "LastSeenUtc"),
                ReadBool(item, "IsAlreadyPaired") ?? false));
        }

        return snapshots;
    }

    public static IReadOnlyList<PairedDeviceSnapshot> GetPairedDevices(DiagnosticsHostService host)
    {
        ArgumentNullException.ThrowIfNull(host);
        var snapshots = new List<PairedDeviceSnapshot>();
        foreach (var item in InvokeList(host, "GetPairedDevices"))
        {
            snapshots.Add(new PairedDeviceSnapshot(
                ReadString(item, "DeviceId"),
                ReadString(item, "DeviceName"),
                ReadString(item, "Platform"),
                ReadString(item, "LastKnownIp"),
                ReadBool(item, "IsDefault") ?? false,
                ReadBool(item, "IsOnline") ?? false,
                ReadTimestamp(item, "PairedAtUtc"),
                ReadTimestamp(item, "LastSeenUtc")));
        }

        return snapshots;
    }

    public static IReadOnlyList<PendingPairRequestSnapshot> GetPendingPairRequests(DiagnosticsHostService host)
    {
        ArgumentNullException.ThrowIfNull(host);
        var snapshots = new List<PendingPairRequestSnapshot>();
        foreach (var item in InvokeList(host, "GetPendingPairRequests"))
        {
            snapshots.Add(new PendingPairRequestSnapshot(
                ReadString(item, "RequestId"),
                ReadString(item, "ClientName"),
                ReadString(item, "Platform"),
                ReadString(item, "RemoteIp"),
                ReadString(item, "VerificationCode"),
                ReadTimestamp(item, "ExpiresAtUtc")));
        }

        return snapshots;
    }

    public static Task<bool> ApprovePairRequestAsync(
        DiagnosticsHostService host,
        string requestId,
        CancellationToken cancellationToken = default) =>
        InvokeActionAsync(host, "ApprovePairRequestAsync", requestId, false, cancellationToken);

    public static Task<bool> RejectPairRequestAsync(
        DiagnosticsHostService host,
        string requestId,
        CancellationToken cancellationToken = default) =>
        InvokeActionAsync(host, "RejectPairRequestAsync", requestId, false, cancellationToken);

    public static Task<bool> SetDefaultDeviceAsync(
        DiagnosticsHostService host,
        string deviceId,
        CancellationToken cancellationToken = default) =>
        InvokeActionAsync(host, "SetDefaultDeviceAsync", deviceId, false, cancellationToken);

    public static Task<bool> RevokePairedDeviceAsync(
        DiagnosticsHostService host,
        string deviceId,
        CancellationToken cancellationToken = default) =>
        InvokeActionAsync(host, "RevokePairedDeviceAsync", deviceId, false, cancellationToken);

    public static Task<bool> UpdatePreferencesAsync(
        DiagnosticsHostService host,
        bool autoScanEnabled,
        string autoConnectMode,
        CancellationToken cancellationToken = default) =>
        InvokeActionAsync(host, "UpdateConnectionPreferencesAsync", autoConnectMode, autoScanEnabled, cancellationToken);

    public static Task<bool> ScanNowAsync(
        DiagnosticsHostService host,
        CancellationToken cancellationToken = default) =>
        InvokeActionAsync(host, "ScanNowAsync", null, false, cancellationToken);

    private static async Task<bool> InvokeActionAsync(
        DiagnosticsHostService host,
        string methodName,
        string? textArgument,
        bool boolArgument,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(host);
        var method = FindMethod(host.GetType(), methodName);
        if (method is null)
        {
            return false;
        }

        var parameters = method.GetParameters();
        var arguments = new object?[parameters.Length];
        for (var index = 0; index < parameters.Length; index++)
        {
            var parameterType = parameters[index].ParameterType;
            if (parameterType == typeof(CancellationToken))
            {
                arguments[index] = cancellationToken;
            }
            else if (parameterType == typeof(bool))
            {
                arguments[index] = boolArgument;
            }
            else if (parameterType == typeof(string))
            {
                arguments[index] = textArgument ?? string.Empty;
            }
            else
            {
                return false;
            }
        }

        try
        {
            var target = method.IsStatic ? null : host;
            var result = method.Invoke(target, arguments);
            switch (result)
            {
                case Task task:
                    await task.ConfigureAwait(false);
                    break;
                case ValueTask valueTask:
                    await valueTask.ConfigureAwait(false);
                    break;
            }

            return true;
        }
        catch (TargetInvocationException)
        {
            return false;
        }
        catch (Exception ex) when (ex is ArgumentException or MemberAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    private static IEnumerable<object?> InvokeList(DiagnosticsHostService host, string methodName)
    {
        var method = FindMethod(host.GetType(), methodName);
        if (method is null || method.GetParameters().Length != 0)
        {
            return [];
        }

        try
        {
            var result = method.Invoke(host, null);
            if (result is IEnumerable enumerable and not string)
            {
                var items = new List<object?>();
                foreach (var item in enumerable)
                {
                    if (item is not null)
                    {
                        items.Add(item);
                    }
                }

                return items;
            }
        }
        catch (TargetInvocationException)
        {
        }
        catch (Exception ex) when (ex is ArgumentException or MemberAccessException or InvalidOperationException)
        {
        }

        return [];
    }

    private static MethodInfo? FindMethod(Type type, string name)
    {
        try
        {
            return type.GetMethod(name, PublicInstance) ?? type.GetMethod(name, PublicInstance | BindingFlags.Static);
        }
        catch (AmbiguousMatchException)
        {
            return null;
        }
    }

    private static PropertyInfo? FindProperty(object? source, string name) =>
        source is null ? null : source.GetType().GetProperty(name, PublicInstance);

    private static string ReadString(object? source, string name)
    {
        try
        {
            var value = FindProperty(source, name)?.GetValue(source);
            return value switch
            {
                null => string.Empty,
                string text => text,
                _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
            };
        }
        catch (Exception ex) when (ex is TargetInvocationException or MethodAccessException or InvalidOperationException)
        {
            return string.Empty;
        }
    }

    private static int ReadInt(object? source, string name)
    {
        try
        {
            var value = FindProperty(source, name)?.GetValue(source);
            return value is null ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is TargetInvocationException or MethodAccessException or InvalidOperationException
            or FormatException or InvalidCastException or OverflowException)
        {
            return 0;
        }
    }

    private static bool? ReadBool(object? source, string name)
    {
        try
        {
            var value = FindProperty(source, name)?.GetValue(source);
            return value is null ? null : Convert.ToBoolean(value, CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is TargetInvocationException or MethodAccessException or InvalidOperationException
            or FormatException or InvalidCastException)
        {
            return null;
        }
    }

    private static DateTimeOffset ReadTimestamp(object? source, string name)
    {
        try
        {
            return FindProperty(source, name)?.GetValue(source) switch
            {
                DateTimeOffset offset => offset,
                DateTime time => new DateTimeOffset(time.ToUniversalTime()),
                string text when DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed) => parsed,
                _ => default,
            };
        }
        catch (Exception ex) when (ex is TargetInvocationException or MethodAccessException or InvalidOperationException)
        {
            return default;
        }
    }

    private sealed class StateChangedSink(Action callback)
    {
        public void OnChanged(object? sender, EventArgs args) => callback();

        public void OnChangedWithoutArguments() => callback();
    }
}
