using System.Net;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using HongChuangLink.Core;
using HongChuangLink.Host;

using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
var token = cancellation.Token;
using var identity = ProbeIdentity.Create(IPAddress.Loopback);
using var mismatched = ProbeIdentity.Create(IPAddress.Parse("127.0.0.2"));
await using var host = ProbeHost.Build(IPAddress.Loopback, 0, identity.ServerCertificate);
await using var wrongAddressHost = ProbeHost.Build(IPAddress.Loopback, 0, mismatched.ServerCertificate);
await host.StartAsync(token);
await wrongAddressHost.StartAsync(token);

var origin = new Uri(host.Urls.Single());
var wrongAddress = new Uri(wrongAddressHost.Urls.Single());
using var trusted = new HttpClient(CreateHandler(identity.Authority));
using var untrusted = new HttpClient(CreateHandler(mismatched.Authority));
using var trustedWrongAddress = new HttpClient(CreateHandler(mismatched.Authority));

using var health = JsonDocument.Parse(await trusted.GetStringAsync(new Uri(origin, "/v1/health"), token));
Require(health.RootElement.GetProperty("status").GetString() == "ok" &&
    health.RootElement.GetProperty("protocolVersion").GetInt32() == 1, "health response");
using var plain = await trusted.GetAsync(new Uri(origin, "/m0/control-probe"), token);
Require(plain.StatusCode == HttpStatusCode.BadRequest, "missing WebSocket upgrade");
await RejectTlsAsync(() => untrusted.GetStringAsync(new Uri(origin, "/v1/health"), token), "HTTPS wrong CA");
await RejectTlsAsync(() => trustedWrongAddress.GetStringAsync(new Uri(wrongAddress, "/v1/health"), token),
    "HTTPS wrong IP SAN");

using var wsTransport = new HttpMessageInvoker(CreateHandler(identity.Authority));
using var wrongTransport = new HttpMessageInvoker(CreateHandler(mismatched.Authority));
using var wrongCaSocket = new ClientWebSocket();
await RejectTlsAsync(() => wrongCaSocket.ConnectAsync(WebSocketUri(origin), wrongTransport, token), "WSS wrong CA");
using var wrongIpSocket = new ClientWebSocket();
await RejectTlsAsync(() => wrongIpSocket.ConnectAsync(WebSocketUri(wrongAddress), wrongTransport, token), "WSS wrong IP SAN");

using (var socket = new ClientWebSocket())
{
    await socket.ConnectAsync(WebSocketUri(origin), wsTransport, token);
    await socket.SendAsync(Encoding.UTF8.GetBytes("HongChuang"), WebSocketMessageType.Text, false, token);
    await socket.SendAsync(Encoding.UTF8.GetBytes("-Link"), WebSocketMessageType.Text, true, token);
    await RequireEchoAsync(socket, Encoding.UTF8.GetBytes("HongChuang-Link"), token);
    var maxMessage = Encoding.UTF8.GetBytes(new string('a', 4096));
    await socket.SendAsync(maxMessage, WebSocketMessageType.Text, true, token);
    await RequireEchoAsync(socket, maxMessage, token);
    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, token);
}
await RequireCloseAsync(origin, wsTransport, new byte[4097], WebSocketMessageType.Text,
    WebSocketCloseStatus.MessageTooBig, token);
await RequireCloseAsync(origin, wsTransport, new byte[1], WebSocketMessageType.Binary,
    WebSocketCloseStatus.InvalidMessageType, token);

using var idle = new ClientWebSocket();
await idle.ConnectAsync(WebSocketUri(origin), wsTransport, token);
using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(token);
shutdown.CancelAfter(TimeSpan.FromSeconds(3));
await host.StopAsync(shutdown.Token);
Require(!shutdown.IsCancellationRequested, "shutdown with idle WebSocket");
await wrongAddressHost.StopAsync(token);
Console.WriteLine("PASS: HTTPS health, WSS fragmented echo, TLS rejection, message limits, and host shutdown.");

if (OperatingSystem.IsWindows())
{
    H264DecoderTests.Run();
}
else
{
    Console.WriteLine("SKIP: Media Foundation requires Windows.");
}

static SocketsHttpHandler CreateHandler(X509Certificate2 authority)
{
    var policy = new X509ChainPolicy
    {
        TrustMode = X509ChainTrustMode.CustomRootTrust,
        RevocationMode = X509RevocationMode.NoCheck
    };
    policy.CustomTrustStore.Add(authority);
    return new SocketsHttpHandler { UseProxy = false, SslOptions = { CertificateChainPolicy = policy } };
}

static Uri WebSocketUri(Uri origin) => new UriBuilder(origin) { Scheme = "wss", Path = "/m0/control-probe" }.Uri;

static async Task RejectTlsAsync(Func<Task> connect, string name)
{
    try
    {
        await connect();
    }
    catch (Exception error) when (HasAuthenticationError(error))
    {
        return;
    }

    throw new InvalidOperationException($"Expected TLS rejection: {name}");
}

static bool HasAuthenticationError(Exception error) =>
    error is AuthenticationException || (error.InnerException is { } inner && HasAuthenticationError(inner));

static async Task RequireEchoAsync(ClientWebSocket socket, byte[] expected, CancellationToken token)
{
    var received = new byte[expected.Length + 1];
    var length = 0;
    ValueWebSocketReceiveResult result;
    do
    {
        result = await socket.ReceiveAsync(received.AsMemory(length), token);
        Require(result.MessageType == WebSocketMessageType.Text, "echo text frame");
        length += result.Count;
        Require(length <= expected.Length, "echo length");
    } while (!result.EndOfMessage);
    Require(received.AsSpan(0, length).SequenceEqual(expected), "echo payload");
}

static async Task RequireCloseAsync(Uri origin, HttpMessageInvoker transport, byte[] payload,
    WebSocketMessageType type, WebSocketCloseStatus expected, CancellationToken token)
{
    using var socket = new ClientWebSocket();
    await socket.ConnectAsync(WebSocketUri(origin), transport, token);
    await socket.SendAsync(payload, type, true, token);
    var response = await socket.ReceiveAsync(new ArraySegment<byte>(new byte[1]), token);
    Require(response.MessageType == WebSocketMessageType.Close && response.CloseStatus == expected, $"close {expected}");
}

static void Require(bool condition, string test)
{
    if (!condition)
    {
        throw new InvalidOperationException($"Failed: {test}");
    }
}
