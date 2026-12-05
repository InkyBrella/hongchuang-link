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
    private IPAddress? _boundAddress;
    private int _boundPort;

    public bool IsRunning => _app is not null;
    public string EndpointText { get; private set; } = "未启动";
    public string CaDerBase64 { get; private set; } = string.Empty;
    public string ServerPublicKeyPin { get; private set; } = string.Empty;
    public string StatusMessage { get; private set; } = "M0 诊断宿主未运行。可按需启动以供手机开发诊断页联调。";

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

    public async Task<bool> StartAsync(string ipText, int port)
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

            var identity = ProbeIdentity.Create(address);
            WebApplication? app = null;
            try
            {
                app = ProbeHost.Build(address, port, identity.ServerCertificate);
                await app.StartAsync();
                _identity = identity;
                _app = app;
                _boundAddress = address;
                _boundPort = port;
                EndpointText = $"https://{address}:{port}";
                CaDerBase64 = identity.CaDerBase64;
                ServerPublicKeyPin = identity.ServerPublicKeyPin;
                StatusMessage = $"Kestrel 诊断宿主监听中：{EndpointText}";
                return true;
            }
            catch (Exception ex)
            {
                if (app is not null)
                {
                    await app.DisposeAsync();
                }

                identity.Dispose();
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
                    RemoteCertificateValidationCallback = (_, cert, _, _) =>
                    {
                        if (cert is null)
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
        _app = null;
        _identity = null;
        _boundAddress = null;
        _boundPort = 0;
        EndpointText = "未启动";
        CaDerBase64 = string.Empty;
        ServerPublicKeyPin = string.Empty;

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
