using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using HongChuangLink.Core;
using HongChuangLink.Host;
using Microsoft.AspNetCore.Builder;

namespace HongChuangLink.App.Services;

public sealed class DiagnosticsHostService : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ProbeIdentity? _identity;
    private WebApplication? _app;
    private ShareStore? _shareStore;
    private IPAddress? _boundAddress;
    private int _boundPort;

    public bool IsRunning => _app is not null;
    public string EndpointText { get; private set; } = "未启动";
    public string CaDerBase64 { get; private set; } = string.Empty;
    public string ServerPublicKeyPin { get; private set; } = string.Empty;
    public string StatusMessage { get; private set; } = "M0 诊断宿主未运行。可按需启动以供手机开发诊断页联调。";
    public PairingSession? Pairing { get; private set; }

    public static IReadOnlyList<string> GetCandidateIpv4Addresses()
    {
        var list = new List<string> { "127.0.0.1" };
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up ||
                nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                {
                    continue;
                }

                var bytes = unicast.Address.GetAddressBytes();
                if (bytes[0] is 0 or >= 224 || (bytes[0] == 169 && bytes[1] == 254))
                {
                    continue;
                }

                var text = unicast.Address.ToString();
                if (!list.Contains(text, StringComparer.Ordinal))
                {
                    list.Add(text);
                }
            }
        }

        return list;
    }

    public async Task<bool> StartAsync(string ipText, int port, string? receiveRoot = null)
    {
        if (!IPAddress.TryParse(ipText, out var address) ||
            address.AddressFamily != AddressFamily.InterNetwork ||
            address.GetAddressBytes()[0] is 0 or >= 224 ||
            port is < 1 or > 65535)
        {
            StatusMessage = "请选择有效的单播 IPv4 地址和 1–65535 端口。";
            return false;
        }

        await _gate.WaitAsync();
        try
        {
            await StopCoreAsync();

            ProbeIdentity? identity = null;
            WebApplication? app = null;
            ShareStore? shareStore = null;
            try
            {
                var pairing = receiveRoot is null ? null : new PairingSession();
                identity = pairing is null ? ProbeIdentity.Create(address) : ProbeIdentity.CreateForPairing(address);
                shareStore = pairing is null ? null : new ShareStore();
                app = pairing is null
                    ? ProbeHost.Build(address, port, identity.ServerCertificate)
                    : ProbeHost.BuildForPairing(address, port, identity.ServerCertificate, pairing, receiveRoot!, shareStore);
                await app.StartAsync();
                _identity = identity;
                _app = app;
                _shareStore = shareStore;
                Pairing = pairing;
                _boundAddress = address;
                _boundPort = port;
                EndpointText = $"https://{address}:{port}";
                CaDerBase64 = identity.CaDerBase64;
                ServerPublicKeyPin = identity.ServerPublicKeyPin;
                StatusMessage = pairing is null ? $"Kestrel 诊断宿主监听中：{EndpointText}" : $"文件接收会话：{EndpointText}";
                return true;
            }
            catch (Exception ex)
            {
                if (app is not null)
                {
                    await app.DisposeAsync();
                }

                identity?.Dispose();
                shareStore?.Dispose();
                StatusMessage = $"无法在 {address}:{port} 启动诊断宿主：{ex.Message}";
                return false;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task StopHostAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await StopCoreAsync();
            StatusMessage = "Kestrel 诊断宿主已停止并释放证书身份。";
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ShareStatus> PublishShareAsync(string selectedFilePath,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_app is null || Pairing is not { IsPaired: true } || _shareStore is null)
            {
                throw new InvalidOperationException("已配对的文件接收宿主未运行，无法发布文件分享。");
            }

            return await _shareStore.PublishAsync(selectedFilePath, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ShareStatus> CancelShareAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return _shareStore is null
                ? ShareStatus.None
                : await _shareStore.CancelAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public ShareStatus GetShareStatus() => _shareStore?.GetStatus() ?? ShareStatus.None;

    public async Task<string> VerifyHealthAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_app is null || _identity is null || _boundAddress is null)
            {
                return "诊断宿主未启动。";
            }

            var authorityCert = _identity.Authority;
            using var handler = new SocketsHttpHandler
            {
                SslOptions = new SslClientAuthenticationOptions
                {
                    RemoteCertificateValidationCallback = (_, cert, _, errors) =>
                    {
                        if (cert is null || (errors & SslPolicyErrors.RemoteCertificateNameMismatch) != 0)
                        {
                            return false;
                        }

                        using var peer = new X509Certificate2(cert);
                        using var chain = new X509Chain();
                        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                        chain.ChainPolicy.CustomTrustStore.Add(authorityCert);
                        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                        return chain.Build(peer);
                    }
                }
            };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
            var body = await client.GetStringAsync($"https://{_boundAddress}:{_boundPort}/v1/health");
            return $"自检通过 HTTP 200：{body}";
        }
        catch (Exception ex)
        {
            return $"自检失败：{ex.Message}";
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task StopCoreAsync()
    {
        var app = _app;
        var identity = _identity;
        var shareStore = _shareStore;
        _app = null;
        _shareStore = null;
        Pairing?.CloseInvitation();
        Pairing = null;
        _identity = null;
        _boundAddress = null;
        _boundPort = 0;
        EndpointText = "未启动";
        CaDerBase64 = string.Empty;
        ServerPublicKeyPin = string.Empty;
        shareStore?.Dispose();

        if (app is not null)
        {
            try
            {
                await app.StopAsync();
            }
            finally
            {
                await app.DisposeAsync();
            }
        }

        identity?.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        await StopHostAsync();
        _gate.Dispose();
    }
}
