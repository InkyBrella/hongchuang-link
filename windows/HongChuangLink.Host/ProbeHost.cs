using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HongChuangLink.Host;

public static class ProbeHost
{
    private const int MaxMessageBytes = 4096;
    private static ReadOnlySpan<byte> ControlProbe => "HongChuang-Link M0 WSS probe"u8;

    public static WebApplication Build(IPAddress address, int port, X509Certificate2 serverCertificate) =>
        Build(address, port, serverCertificate, null);

    public static WebApplication Build(IPAddress address, int port, X509Certificate2 serverCertificate,
        Action? onControlProbeReceived)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork ||
            address.GetAddressBytes()[0] is 0 or >= 224)
        {
            throw new ArgumentException("Choose a unicast IPv4 address.", nameof(address));
        }

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(server =>
            server.Listen(address, port, listener => listener.UseHttps(serverCertificate)));
        var app = builder.Build();
        app.UseWebSockets();
        app.MapGet("/v1/health", () => Results.Json(new { status = "ok", protocolVersion = 1 }));
        app.MapGet("/m0/control-probe", context =>
            EchoAsync(context, app.Lifetime.ApplicationStopping, onControlProbeReceived, app.Logger));
        return app;
    }

    private static async Task EchoAsync(HttpContext context, CancellationToken stoppingToken,
        Action? onControlProbeReceived, ILogger logger)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, stoppingToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var cancellation = timeout.Token;
        var message = new byte[MaxMessageBytes + 1];
        var length = 0;

        try
        {
            while (true)
            {
                var result = await socket.ReceiveAsync(message.AsMemory(length), cancellation);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, cancellation);
                    return;
                }

                length += result.Count;
                if (result.MessageType != WebSocketMessageType.Text || length > MaxMessageBytes)
                {
                    var status = result.MessageType != WebSocketMessageType.Text
                        ? WebSocketCloseStatus.InvalidMessageType
                        : WebSocketCloseStatus.MessageTooBig;
                    await socket.CloseOutputAsync(status, null, cancellation);
                    return;
                }

                if (result.EndOfMessage)
                {
                    if (message.AsSpan(0, length).SequenceEqual(ControlProbe))
                    {
                        NotifyControlProbe(onControlProbeReceived, logger);
                    }

                    await socket.SendAsync(message.AsMemory(0, length), WebSocketMessageType.Text, true, cancellation);
                    length = 0;
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            socket.Abort();
        }
        catch (WebSocketException)
        {
            socket.Abort();
        }
    }

    private static void NotifyControlProbe(Action? onControlProbeReceived, ILogger logger)
    {
        if (onControlProbeReceived is null)
        {
            return;
        }

        try
        {
            onControlProbeReceived();
        }
        catch (Exception error)
        {
            logger.LogError(error, "Control probe observer failed.");
        }
    }
}
