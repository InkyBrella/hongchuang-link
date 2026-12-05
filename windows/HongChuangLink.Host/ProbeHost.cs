using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HongChuangLink.Host;

public static class ProbeHost
{
    private const int MaxMessageBytes = 4096;
    private static ReadOnlySpan<byte> ControlProbe => "HongChuang-Link M0 WSS probe"u8;
    private static readonly JsonSerializerOptions UploadJson = new(JsonSerializerDefaults.Web);
    private static readonly JsonSerializerOptions OfferJson = new(JsonSerializerDefaults.Web);

    public static WebApplication Build(IPAddress address, int port, X509Certificate2 serverCertificate) =>
        Build(address, port, serverCertificate, null, null, null);

    public static WebApplication Build(IPAddress address, int port, X509Certificate2 serverCertificate,
        Action? onControlProbeReceived) =>
        Build(address, port, serverCertificate, onControlProbeReceived, null, null);

    public static WebApplication Build(IPAddress address, int port, X509Certificate2 serverCertificate,
        Action? onControlProbeReceived, string? bearerToken, string? storageRoot)
    {
        var app = BuildDiagnostics(address, port, serverCertificate, onControlProbeReceived);
        if (!string.IsNullOrEmpty(bearerToken) && !string.IsNullOrEmpty(storageRoot))
        {
            var expected = SHA256.HashData(Encoding.UTF8.GetBytes(bearerToken));
            EnableUploads(app, new UploadStore(storageRoot), supplied =>
                CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(supplied)), expected));
        }

        return app;
    }

    public static WebApplication BuildForPairing(IPAddress address, int port, X509Certificate2 serverCertificate,
        PairingSession pairing, string storageRoot, ShareStore? shareStore = null)
    {
        var app = BuildDiagnostics(address, port, serverCertificate, null);
        app.MapPost("/v1/pair", async (HttpContext context) =>
        {
            var bodyLimit = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (bodyLimit is { IsReadOnly: false })
            {
                bodyLimit.MaxRequestBodySize = 1024;
            }

            context.Response.Headers.CacheControl = "no-store";
            PairRequest? request;
            try
            {
                request = await JsonSerializer.DeserializeAsync<PairRequest>(
                    context.Request.Body, UploadJson, context.RequestAborted);
            }
            catch (JsonException)
            {
                return Results.Json(new { code = "invalid_json" }, statusCode: 400);
            }
            catch (BadHttpRequestException error) when (error.StatusCode == 413)
            {
                return Results.StatusCode(413);
            }

            var result = pairing.Redeem(request?.Token);
            return result is { } paired
                ? Results.Json(new { paired.DeviceId, paired.Credential }, UploadJson, statusCode: 201)
                : Results.Json(new { code = "invalid_invitation" }, statusCode: 403);
        });
        // Pairing is session-only. An old partial upload must not block a new device.
        var sessionRoot = Path.Combine(storageRoot, "sessions", Guid.NewGuid().ToString("N"));
        EnableUploads(app, new UploadStore(sessionRoot, Path.Combine(storageRoot, "inbox")), pairing.IsAuthorized);
        EnableOffers(app, shareStore ?? new ShareStore(), pairing.IsAuthorized);
        return app;
    }

    private static WebApplication BuildDiagnostics(IPAddress address, int port, X509Certificate2 serverCertificate,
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

    private static void EnableUploads(WebApplication app, UploadStore store, Func<string, bool> authorize)
    {
        app.Lifetime.ApplicationStopped.Register(store.Dispose);
        app.MapPost("/v1/uploads", context =>
            HandleAsync(context, authorize, async () =>
            {
                UploadCreateRequest? request;
                try
                {
                    request = await JsonSerializer.DeserializeAsync<UploadCreateRequest>(
                        context.Request.Body, UploadJson, context.RequestAborted);
                }
                catch (JsonException)
                {
                    throw new UploadException(400, "invalid_json");
                }

                if (request is null)
                {
                    throw new UploadException(400, "invalid_json");
                }

                var result = await store.CreateAsync(request.RequestId, request.FileName, request.Size,
                    request.Sha256, context.RequestAborted);
                return (result.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK, result.Status);
            }));

        app.MapGet("/v1/uploads/{uploadId}", context =>
            HandleAsync(context, authorize, async () =>
            {
                var status = await store.GetAsync(context.Request.RouteValues["uploadId"] as string,
                    context.RequestAborted);
                return (StatusCodes.Status200OK, status);
            }));

        app.MapPut("/v1/uploads/{uploadId}/chunks/{offset}", context =>
            HandleAsync(context, authorize, async () =>
            {
                var uploadId = context.Request.RouteValues["uploadId"] as string;
                if (!long.TryParse(context.Request.RouteValues["offset"] as string,
                        System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
                        out var offset))
                {
                    throw new UploadException(400, "invalid_offset");
                }

                var status = await store.PutChunkAsync(uploadId, offset, context.Request.ContentLength,
                    context.Request.Body, context.RequestAborted);
                return (StatusCodes.Status200OK, status);
            }));

        app.MapPost("/v1/uploads/{uploadId}/complete", context =>
            HandleAsync(context, authorize, async () =>
            {
                var status = await store.CompleteAsync(context.Request.RouteValues["uploadId"] as string,
                    context.RequestAborted);
                return (StatusCodes.Status200OK, status);
            }));

        app.MapDelete("/v1/uploads/{uploadId}", context =>
            HandleAsync(context, authorize, async () =>
            {
                var status = await store.CancelAsync(context.Request.RouteValues["uploadId"] as string,
                    context.RequestAborted);
                return (StatusCodes.Status200OK, status);
            }));
    }

    private static void EnableOffers(WebApplication app, ShareStore store, Func<string, bool> authorize)
    {
        app.Lifetime.ApplicationStopped.Register(store.Dispose);
        app.MapGet("/v1/offers", async context =>
            await HandleOfferAsync(context, authorize, async () =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                await context.Response.WriteAsJsonAsync(new { offers = store.GetOffers() }, OfferJson,
                    context.RequestAborted);
            }));

        app.MapGet("/v1/offers/{offerId}", async context =>
            await HandleOfferAsync(context, authorize, async () =>
            {
                var offer = store.GetOffer(context.Request.RouteValues["offerId"] as string);
                context.Response.StatusCode = StatusCodes.Status200OK;
                await context.Response.WriteAsJsonAsync(offer, OfferJson, context.RequestAborted);
            }));

        app.MapGet("/v1/offers/{offerId}/chunks/{offset}", async context =>
            await HandleOfferAsync(context, authorize, async () =>
            {
                var bytes = await store.ReadChunkAsync(
                    context.Request.RouteValues["offerId"] as string,
                    context.Request.RouteValues["offset"] as string ?? string.Empty,
                    context.RequestAborted);
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/octet-stream";
                context.Response.ContentLength = bytes.Length;
                await context.Response.Body.WriteAsync(bytes, context.RequestAborted);
            }));
    }

    private static async Task HandleOfferAsync(HttpContext context, Func<string, bool> authorize,
        Func<Task> handler)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!IsAuthorized(context.Request.Headers.Authorization, authorize))
        {
            await WriteOfferErrorAsync(context, StatusCodes.Status401Unauthorized, "unauthorized");
            return;
        }

        try
        {
            await handler();
        }
        catch (ShareException error)
        {
            await WriteOfferErrorAsync(context, error.StatusCode, error.Code);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            await WriteOfferErrorAsync(context, StatusCodes.Status500InternalServerError, "share_read_failed");
        }
    }

    private static Task WriteOfferErrorAsync(HttpContext context, int statusCode, string code)
    {
        context.Response.StatusCode = statusCode;
        return context.Response.WriteAsJsonAsync(new { code }, OfferJson, context.RequestAborted);
    }

    private static async Task HandleAsync(HttpContext context, Func<string, bool> authorize,
        Func<Task<(int StatusCode, UploadStatus Status)>> handler)
    {
        if (!IsAuthorized(context.Request.Headers.Authorization, authorize))
        {
            await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, "unauthorized");
            return;
        }

        try
        {
            var (statusCode, status) = await handler();
            context.Response.StatusCode = statusCode;
            await context.Response.WriteAsJsonAsync(status, UploadJson, context.RequestAborted);
        }
        catch (UploadException error)
        {
            await WriteErrorAsync(context, error.StatusCode, error.Code);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            await WriteErrorAsync(context, StatusCodes.Status500InternalServerError, "storage_write_failed");
        }
    }

    private static bool IsAuthorized(string? authorization, Func<string, bool> authorize)
    {
        if (authorization is null || authorization.Length <= 7 ||
            !authorization.AsSpan(0, 7).Equals("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return authorize(authorization[7..]);
    }

    private static Task WriteErrorAsync(HttpContext context, int statusCode, string code)
    {
        context.Response.StatusCode = statusCode;
        return context.Response.WriteAsJsonAsync(new UploadError(code), UploadJson, context.RequestAborted);
    }

    private sealed record UploadCreateRequest(string? RequestId, string? FileName, long? Size, string? Sha256);

    private sealed record UploadError(string Code);
    private sealed record PairRequest(string? Token);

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
