using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using HongChuangLink.Core;
using HongChuangLink.Host;

using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
var token = cancellation.Token;
using var identity = ProbeIdentity.Create(IPAddress.Loopback);
using var mismatched = ProbeIdentity.Create(IPAddress.Parse("127.0.0.2"));
var controlProbeCount = 0;
await using var host = ProbeHost.Build(IPAddress.Loopback, 0, identity.ServerCertificate,
    () => Interlocked.Increment(ref controlProbeCount));
await using var wrongAddressHost = ProbeHost.Build(IPAddress.Loopback, 0, mismatched.ServerCertificate);
await host.StartAsync(token);
await wrongAddressHost.StartAsync(token);

var origin = new Uri(host.Urls.Single());
var wrongAddress = new Uri(wrongAddressHost.Urls.Single());
using var trusted = new HttpClient(CreateHandler(identity.Authority));
using var untrusted = new HttpClient(CreateHandler(mismatched.Authority));
using var trustedWrongAddress = new HttpClient(CreateHandler(mismatched.Authority));

using var uploadsDisabled = await trusted.GetAsync(new Uri(origin, "/v1/uploads/AAAAAAAAAAAAAAAAAAAAAA"), token);
Require(uploadsDisabled.StatusCode == HttpStatusCode.NotFound, "uploads disabled without configuration");
using var pairingDisabled = await trusted.PostAsJsonAsync(new Uri(origin, "/v1/pair"), new { token = "unused" }, token);
Require(pairingDisabled.StatusCode == HttpStatusCode.NotFound, "pairing disabled in diagnostics mode");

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

var probe = Encoding.UTF8.GetBytes("HongChuang-Link M0 WSS probe");
using (var socket = new ClientWebSocket())
{
    await socket.ConnectAsync(WebSocketUri(origin), wsTransport, token);
    await socket.SendAsync(Encoding.UTF8.GetBytes("HongChuang"), WebSocketMessageType.Text, false, token);
    await socket.SendAsync(Encoding.UTF8.GetBytes("-Link"), WebSocketMessageType.Text, true, token);
    await RequireEchoAsync(socket, Encoding.UTF8.GetBytes("HongChuang-Link"), token);
    Require(Volatile.Read(ref controlProbeCount) == 0, "generic text does not register a receipt");

    // The exact fixture is a fragment of a different message, so it must not count.
    var suffix = Encoding.UTF8.GetBytes(" extra");
    await socket.SendAsync(probe, WebSocketMessageType.Text, false, token);
    await socket.SendAsync(suffix, WebSocketMessageType.Text, true, token);
    await RequireEchoAsync(socket, [.. probe, .. suffix], token);
    Require(Volatile.Read(ref controlProbeCount) == 0, "fixture prefix does not register a receipt");

    var split = probe.Length / 2;
    await socket.SendAsync(probe.AsMemory(0, split), WebSocketMessageType.Text, false, token);
    await socket.SendAsync(probe.AsMemory(split), WebSocketMessageType.Text, true, token);
    await RequireEchoAsync(socket, probe, token);
    Require(Volatile.Read(ref controlProbeCount) == 1, "fragmented control probe registers one receipt");

    var maxMessage = Encoding.UTF8.GetBytes(new string('a', 4096));
    await socket.SendAsync(maxMessage, WebSocketMessageType.Text, true, token);
    await RequireEchoAsync(socket, maxMessage, token);
    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, token);
}
await RequireCloseAsync(origin, wsTransport, new byte[4097], WebSocketMessageType.Text,
    WebSocketCloseStatus.MessageTooBig, token);
await RequireCloseAsync(origin, wsTransport, probe, WebSocketMessageType.Binary,
    WebSocketCloseStatus.InvalidMessageType, token);
Require(Volatile.Read(ref controlProbeCount) == 1, "rejected inputs do not register a receipt");

await using var throwingHost = ProbeHost.Build(IPAddress.Loopback, 0, identity.ServerCertificate,
    () => throw new InvalidOperationException("observer"));
await throwingHost.StartAsync(token);
var throwingOrigin = new Uri(throwingHost.Urls.Single());
using (var socket = new ClientWebSocket())
{
    await socket.ConnectAsync(WebSocketUri(throwingOrigin), wsTransport, token);
    await socket.SendAsync(probe, WebSocketMessageType.Text, true, token);
    await RequireEchoAsync(socket, probe, token);
    var after = Encoding.UTF8.GetBytes("after");
    await socket.SendAsync(after, WebSocketMessageType.Text, true, token);
    await RequireEchoAsync(socket, after, token);
    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, token);
}
await throwingHost.StopAsync(token);

using var idle = new ClientWebSocket();
await idle.ConnectAsync(WebSocketUri(origin), wsTransport, token);
using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(token);
shutdown.CancelAfter(TimeSpan.FromSeconds(3));
await host.StopAsync(shutdown.Token);
Require(!shutdown.IsCancellationRequested, "shutdown with idle WebSocket");
await wrongAddressHost.StopAsync(token);
Console.WriteLine("PASS: HTTPS health, WSS fragmented echo, control probe receipt, TLS rejection, message limits, and host shutdown.");

await RunUploadTestsAsync(trusted, identity.ServerCertificate, token);
Console.WriteLine("PASS: Resumable upload authentication, validation, chunks, idempotency, conflicts, restart recovery, integrity, completion, and cancellation.");

await RunPairingTestsAsync(token);
Console.WriteLine("PASS: Session pairing, invitation expiry and replay rejection, authenticated upload, reverse offers, chunk downloads, and inbox contents.");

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

static async Task RunPairingTestsAsync(CancellationToken token)
{
    var root = Directory.CreateTempSubdirectory("hcl-pair-").FullName;
    try
    {
        var clock = new PairingTestClock();
        var pairing = new PairingSession(clock);
        var shareStore = new ShareStore();
        using var identity = ProbeIdentity.CreateForPairing(IPAddress.Loopback);
        await using var app = ProbeHost.BuildForPairing(IPAddress.Loopback, 0, identity.ServerCertificate, pairing,
            root, shareStore);
        await app.StartAsync(token);
        var origin = new Uri(app.Urls.Single());
        var pairUri = new Uri(origin, "/v1/pair");
        using var client = new HttpClient(CreateHandler(identity.Authority));

        var anonymousOffers = await SendAsync(client,
            new HttpRequestMessage(HttpMethod.Get, new Uri(origin, "/v1/offers")), token);
        Require(anonymousOffers.Status == HttpStatusCode.Unauthorized && Code(anonymousOffers.Body) == "unauthorized",
            "offers require the paired device credential");

        string Issue()
        {
            var json = pairing.Issue(origin.GetLeftPart(UriPartial.Authority),
                identity.CaDerBase64, identity.ServerPublicKeyPin)!;
            using var document = JsonDocument.Parse(json);
            var payload = document.RootElement;
            Require(payload.EnumerateObject().Count() == 5 && payload.GetProperty("version").GetInt32() == 1 &&
                payload.GetProperty("baseUrl").GetString() == origin.GetLeftPart(UriPartial.Authority) &&
                payload.GetProperty("caDer").GetString() == identity.CaDerBase64 &&
                payload.GetProperty("spkiSha256").GetString() == identity.ServerPublicKeyPin, "QR payload schema");
            return payload.GetProperty("token").GetString()!;
        }

        Task<(HttpStatusCode Status, string Body)> Redeem(string invitation) =>
            SendAsync(client, new HttpRequestMessage(HttpMethod.Post, pairUri)
            {
                Content = JsonContent.Create(new { token = invitation })
            }, token);

        var expired = Issue();
        clock.Advance(PairingSession.InvitationLifetime);
        Require((await Redeem(expired)).Status == HttpStatusCode.Forbidden, "expired invitation");
        var closed = Issue();
        pairing.CloseInvitation();
        Require((await Redeem(closed)).Status == HttpStatusCode.Forbidden, "dismissed invitation");
        var replaced = Issue();
        var current = Issue();
        Require((await Redeem(replaced)).Status == HttpStatusCode.Forbidden, "refreshed invitation");
        using var tooLarge = await client.PostAsJsonAsync(pairUri, new { token = new string('a', 1100) }, token);
        Require(tooLarge.StatusCode == HttpStatusCode.RequestEntityTooLarge, "pair request body limit");

        var outcomes = await Task.WhenAll(Redeem(current), Redeem(current));
        Require(outcomes.Count(result => result.Status == HttpStatusCode.Created) == 1 &&
            outcomes.Count(result => result.Status == HttpStatusCode.Forbidden) == 1 && pairing.IsPaired,
            "invitation consumed once even with concurrent requests");
        var success = outcomes.Single(result => result.Status == HttpStatusCode.Created).Body;
        var deviceId = Field(success, "deviceId")!;
        var credential = Field(success, "credential")!;
        Require(deviceId.Length == 22 && "AQgw".Contains(deviceId[^1]) &&
            credential.Length == 43 && "AEIMQUYcgkosw048".Contains(credential[^1]),
            "canonical Base64URL identifiers for HarmonyOS parser");
        var savedAsset = JsonSerializer.SerializeToUtf8Bytes(new
        {
            address = "223.255.255.255", port = "65535", caDer = identity.CaDerBase64,
            pin = identity.ServerPublicKeyPin, deviceId, credential
        });
        Require(savedAsset.Length <= 1024, "QR trust and credential fit HarmonyOS Asset");

        var emptyOffers = await SendAsync(client, Authorized(HttpMethod.Get, new Uri(origin, "/v1/offers"), credential), token);
        using (var emptyDocument = JsonDocument.Parse(emptyOffers.Body))
        {
            Require(emptyOffers.Status == HttpStatusCode.OK &&
                emptyDocument.RootElement.GetProperty("offers").GetArrayLength() == 0,
                "paired offer list is empty before a share is published");
        }
        var missingOffer = await SendAsync(client, Authorized(HttpMethod.Get,
            new Uri(origin, "/v1/offers/AAAAAAAAAAAAAAAAAAAAAA"), credential), token);
        Require(missingOffer.Status == HttpStatusCode.NotFound && Code(missingOffer.Body) == "offer_not_found",
            "unknown offer returns not found");

        var sourcePath = Path.Combine(root, "reverse-transfer.bin");
        var sourceBytes = new byte[ShareStore.ChunkSize + 37];
        new Random(2026).NextBytes(sourceBytes);
        await File.WriteAllBytesAsync(sourcePath, sourceBytes, token);
        var published = await shareStore.PublishAsync(sourcePath, token);
        Require(published.State == "active" && published.FileName == Path.GetFileName(sourcePath) &&
            published.Size == sourceBytes.Length && published.Sha256 == Sha256(sourceBytes) &&
            published.ChunkSize == ShareStore.ChunkSize, "selected file is published with its verified metadata");
        var firstOfferId = published.OfferId!;

        using (var offersCache = await client.SendAsync(Authorized(HttpMethod.Get,
            new Uri(origin, "/v1/offers"), credential), token))
        {
            Require(offersCache.StatusCode == HttpStatusCode.OK && offersCache.Headers.CacheControl?.NoStore == true,
                "offer list disables caching");
        }
        using (var detailsCache = await client.SendAsync(Authorized(HttpMethod.Get,
            new Uri(origin, $"/v1/offers/{firstOfferId}"), credential), token))
        {
            Require(detailsCache.StatusCode == HttpStatusCode.OK && detailsCache.Headers.CacheControl?.NoStore == true,
                "offer details disable caching");
        }
        using (var chunkCache = await client.SendAsync(Authorized(HttpMethod.Get,
            new Uri(origin, $"/v1/offers/{firstOfferId}/chunks/0"), credential), token))
        {
            Require(chunkCache.StatusCode == HttpStatusCode.OK && chunkCache.Headers.CacheControl?.NoStore == true,
                "offer chunk disables caching");
        }

        try
        {
            await shareStore.PublishAsync(Path.Combine(root, "missing-source.bin"), token);
            throw new InvalidOperationException("Failed: missing publish path is rejected");
        }
        catch (ShareException error) when (error.StatusCode == 400 && error.Code == "invalid_file")
        {
        }
        Require(shareStore.GetStatus() is { State: "active" } status && status.OfferId == firstOfferId,
            "rejected publish keeps the original offer active");

        var listedOffers = await SendAsync(client, Authorized(HttpMethod.Get, new Uri(origin, "/v1/offers"), credential), token);
        using (var document = JsonDocument.Parse(listedOffers.Body))
        {
            var offers = document.RootElement.GetProperty("offers");
            Require(listedOffers.Status == HttpStatusCode.OK && offers.GetArrayLength() == 1 &&
                offers[0].GetProperty("offerId").GetString() == firstOfferId &&
                offers[0].GetProperty("sha256").GetString() == Sha256(sourceBytes) &&
                !listedOffers.Body.Contains(sourcePath, StringComparison.OrdinalIgnoreCase),
                "offer list contains only public metadata and no local path");
        }

        var unauthorizedOffer = await SendAsync(client,
            new HttpRequestMessage(HttpMethod.Get, new Uri(origin, $"/v1/offers/{firstOfferId}")), token);
        Require(unauthorizedOffer.Status == HttpStatusCode.Unauthorized && Code(unauthorizedOffer.Body) == "unauthorized",
            "offer metadata rejects an unpaired request");
        var wrongCredentialOffer = await SendAsync(client, Authorized(HttpMethod.Get,
            new Uri(origin, $"/v1/offers/{firstOfferId}"), credential + "x"), token);
        Require(wrongCredentialOffer.Status == HttpStatusCode.Unauthorized &&
            Code(wrongCredentialOffer.Body) == "unauthorized", "offer route rejects an incorrect bearer credential");
        var offerDetails = await SendAsync(client, Authorized(HttpMethod.Get,
            new Uri(origin, $"/v1/offers/{firstOfferId}"), credential), token);
        using (var detailsDocument = JsonDocument.Parse(offerDetails.Body))
        {
            var details = detailsDocument.RootElement;
            Require(offerDetails.Status == HttpStatusCode.OK &&
                details.GetProperty("offerId").GetString() == firstOfferId &&
                details.GetProperty("fileName").GetString() == Path.GetFileName(sourcePath) &&
                details.GetProperty("size").GetInt64() == sourceBytes.Length &&
                details.GetProperty("sha256").GetString() == Sha256(sourceBytes) &&
                details.GetProperty("chunkSize").GetInt32() == ShareStore.ChunkSize &&
                !offerDetails.Body.Contains(sourcePath, StringComparison.OrdinalIgnoreCase),
                "paired device reads complete offer metadata without the local path");
        }

        using (var blockResponse = await client.SendAsync(Authorized(HttpMethod.Get,
            new Uri(origin, $"/v1/offers/{firstOfferId}/chunks/0"), credential), token))
        {
            var blockBytes = await blockResponse.Content.ReadAsByteArrayAsync(token);
            Require(blockResponse.StatusCode == HttpStatusCode.OK &&
                blockBytes.AsSpan().SequenceEqual(sourceBytes.AsSpan(0, ShareStore.ChunkSize)),
                "first share block matches the selected file");
        }
        using (var lastBlockResponse = await client.SendAsync(Authorized(HttpMethod.Get,
            new Uri(origin, $"/v1/offers/{firstOfferId}/chunks/{ShareStore.ChunkSize}"), credential), token))
        {
            var lastBlockBytes = await lastBlockResponse.Content.ReadAsByteArrayAsync(token);
            Require(lastBlockResponse.StatusCode == HttpStatusCode.OK &&
                lastBlockBytes.AsSpan().SequenceEqual(sourceBytes.AsSpan(ShareStore.ChunkSize)),
                "final share block matches the selected file");
        }

        var unaligned = await SendAsync(client, Authorized(HttpMethod.Get,
            new Uri(origin, $"/v1/offers/{firstOfferId}/chunks/1"), credential), token);
        var negativeOffset = await SendAsync(client, Authorized(HttpMethod.Get,
            new Uri(origin, $"/v1/offers/{firstOfferId}/chunks/-1"), credential), token);
        var pastEnd = await SendAsync(client, Authorized(HttpMethod.Get,
            new Uri(origin, $"/v1/offers/{firstOfferId}/chunks/{sourceBytes.Length}"), credential), token);
        var malformedOffset = await SendAsync(client, Authorized(HttpMethod.Get,
            new Uri(origin, $"/v1/offers/{firstOfferId}/chunks/nope"), credential), token);
        Require(unaligned.Status == HttpStatusCode.RequestedRangeNotSatisfiable && Code(unaligned.Body) == "invalid_offset" &&
            negativeOffset.Status == HttpStatusCode.BadRequest && Code(negativeOffset.Body) == "invalid_offset" &&
            pastEnd.Status == HttpStatusCode.RequestedRangeNotSatisfiable && Code(pastEnd.Body) == "invalid_offset" &&
            malformedOffset.Status == HttpStatusCode.BadRequest && Code(malformedOffset.Body) == "invalid_offset",
            "share chunks reject unaligned, out-of-range, and malformed offsets");

        var replacementPath = Path.Combine(root, "replacement.txt");
        var replacementBytes = "replacement share"u8.ToArray();
        await File.WriteAllBytesAsync(replacementPath, replacementBytes, token);
        var replacement = await shareStore.PublishAsync(replacementPath, token);
        var retiredByReplacement = await SendAsync(client, Authorized(HttpMethod.Get,
            new Uri(origin, $"/v1/offers/{firstOfferId}"), credential), token);
        Require(replacement.OfferId != firstOfferId && retiredByReplacement.Status == HttpStatusCode.Gone &&
            Code(retiredByReplacement.Body) == "offer_gone", "replacement retires the previous offer");
        var retiredChunkByReplacement = await SendAsync(client, Authorized(HttpMethod.Get,
            new Uri(origin, $"/v1/offers/{firstOfferId}/chunks/0"), credential), token);
        Require(retiredChunkByReplacement.Status == HttpStatusCode.Gone &&
            Code(retiredChunkByReplacement.Body) == "offer_gone", "replacement retires previous offer chunks");

        var cancelStatus = await shareStore.CancelAsync(token);
        var retiredByCancel = await SendAsync(client, Authorized(HttpMethod.Get,
            new Uri(origin, $"/v1/offers/{replacement.OfferId}"), credential), token);
        var retiredChunkByCancel = await SendAsync(client, Authorized(HttpMethod.Get,
            new Uri(origin, $"/v1/offers/{replacement.OfferId}/chunks/0"), credential), token);
        Require(cancelStatus.State == "none" && retiredByCancel.Status == HttpStatusCode.Gone &&
            Code(retiredByCancel.Body) == "offer_gone" && retiredChunkByCancel.Status == HttpStatusCode.Gone &&
            Code(retiredChunkByCancel.Body) == "offer_gone" && shareStore.GetStatus().State == "none",
            "cancel clears status and retires the active offer chunks");
        var offersAfterCancel = await SendAsync(client, Authorized(HttpMethod.Get, new Uri(origin, "/v1/offers"), credential), token);
        using (var afterCancelDocument = JsonDocument.Parse(offersAfterCancel.Body))
        {
            Require(offersAfterCancel.Status == HttpStatusCode.OK &&
                afterCancelDocument.RootElement.GetProperty("offers").GetArrayLength() == 0,
                "cancel returns an empty offer list");
        }
        await shareStore.CancelAsync(token);

        var invalidatedPath = Path.Combine(root, "invalidated.txt");
        await File.WriteAllBytesAsync(invalidatedPath, "source invalidation"u8.ToArray(), token);
        var invalidated = await shareStore.PublishAsync(invalidatedPath, token);
        File.Delete(invalidatedPath);
        var invalidatedResponse = await SendAsync(client, Authorized(HttpMethod.Get,
            new Uri(origin, $"/v1/offers/{invalidated.OfferId}"), credential), token);
        Require(invalidatedResponse.Status == HttpStatusCode.Gone && Code(invalidatedResponse.Body) == "offer_gone" &&
            !invalidatedResponse.Body.Contains(invalidatedPath, StringComparison.OrdinalIgnoreCase) &&
            shareStore.GetStatus().State == "none", "source invalidation retires the offer without exposing the local path");

        var mutatedPath = Path.Combine(root, "mutated.txt");
        var mutatedBytes = "source content mutation"u8.ToArray();
        await File.WriteAllBytesAsync(mutatedPath, mutatedBytes, token);
        var mutated = await shareStore.PublishAsync(mutatedPath, token);
        var recordedLastWriteUtc = File.GetLastWriteTimeUtc(mutatedPath);
        var recordedLength = new FileInfo(mutatedPath).Length;
        var mutatedReplacementBytes = new byte[mutatedBytes.Length];
        Array.Fill(mutatedReplacementBytes, (byte)'X');
        await File.WriteAllBytesAsync(mutatedPath, mutatedReplacementBytes, token);
        File.SetLastWriteTimeUtc(mutatedPath, recordedLastWriteUtc);
        Require(new FileInfo(mutatedPath).Length == recordedLength, "mutated source keeps its recorded length");
        var mutatedChunk = await SendAsync(client, Authorized(HttpMethod.Get,
            new Uri(origin, $"/v1/offers/{mutated.OfferId}/chunks/0"), credential), token);
        Require(mutatedChunk.Status == HttpStatusCode.Gone && Code(mutatedChunk.Body) == "offer_gone",
            "source content mutation retires the offer on chunk request");
        var offersAfterMutation = await SendAsync(client, Authorized(HttpMethod.Get, new Uri(origin, "/v1/offers"), credential), token);
        using (var afterMutationDocument = JsonDocument.Parse(offersAfterMutation.Body))
        {
            Require(offersAfterMutation.Status == HttpStatusCode.OK &&
                afterMutationDocument.RootElement.GetProperty("offers").GetArrayLength() == 0,
                "source content mutation leaves an empty offer list");
        }

        var bytes = "HongChuang-Link integration fixture"u8.ToArray();
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        const string fileName = "pairing-integration.txt";
        const string requestId = "AAAAAAAAAAAAAAAAAAAAAA";
        var rejected = await CreateAsync(client, origin, current, requestId, fileName, bytes.Length, hash, token);
        Require(rejected.Status == HttpStatusCode.Unauthorized, "invitation is not an upload credential");
        var created = await CreateAsync(client, origin, credential, requestId, fileName, bytes.Length, hash, token);
        Require(created.Status == HttpStatusCode.Created, "paired create");
        var uploadId = Field(created.Body, "uploadId")!;
        var chunk = await PutChunkAsync(client, origin, credential, uploadId, 0, bytes, 0, bytes.Length, token);
        Require(chunk.Status == HttpStatusCode.OK, "paired chunk");
        var complete = await SendAsync(client, Authorized(HttpMethod.Post,
            new Uri(origin, $"/v1/uploads/{uploadId}/complete"), credential), token);
        Require(Field(complete.Body, "state") == "completed", "paired completion");
        var inbox = Directory.GetFiles(Path.Combine(root, "inbox"));
        Require(inbox.Length == 1 && File.ReadAllBytes(inbox[0]).SequenceEqual(bytes), "verified file in shared inbox");

        var shutdownPath = Path.Combine(root, "shutdown-share.txt");
        await File.WriteAllBytesAsync(shutdownPath, "host shutdown share"u8.ToArray(), token);
        var shutdownShare = await shareStore.PublishAsync(shutdownPath, token);
        Require(shutdownShare.State == "active", "active share is published before host shutdown");

        await app.StopAsync(token);
        Require(shareStore.GetStatus().State == "none", "host stop invalidates its active share");
        try
        {
            shareStore.GetOffer(shutdownShare.OfferId);
            throw new InvalidOperationException("Failed: host shutdown retires the active offer");
        }
        catch (ShareException error) when (error.StatusCode == 410 && error.Code == "offer_gone")
        {
        }
    }
    finally
    {
        Directory.Delete(root, recursive: true);
    }
}

static async Task RunUploadTestsAsync(HttpClient client, X509Certificate2 certificate, CancellationToken token)
{
    var root = Path.Combine(Path.GetTempPath(), "hcl-upload-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    var bearer = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    var multi = new byte[3 * 1024 * 1024 + 7];
    new Random(1234).NextBytes(multi);
    var multiSha = Sha256(multi);
    const string multiName = "multi.bin";
    string multiId;
    string multiRequestId;

    try
    {
        Uri origin;
        await using (var host = ProbeHost.Build(IPAddress.Loopback, 0, certificate, null, bearer, root))
        {
            await host.StartAsync(token);
            origin = new Uri(host.Urls.Single());

            var anonymous = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get,
                new Uri(origin, "/v1/uploads/AAAAAAAAAAAAAAAAAAAAAA")), token);
            Require(anonymous.Status == HttpStatusCode.Unauthorized && Code(anonymous.Body) == "unauthorized",
                "upload unauthorized");
            var wrongToken = await SendAsync(client, Authorized(HttpMethod.Get,
                new Uri(origin, "/v1/uploads/AAAAAAAAAAAAAAAAAAAAAA"), bearer + "x"), token);
            Require(wrongToken.Status == HttpStatusCode.Unauthorized && Code(wrongToken.Body) == "unauthorized",
                "upload wrong bearer token");

            await RequireRejectedAsync(client, origin, bearer, "bad/name.bin", 10, Sha256([1, 2, 3]), token);
            await RequireRejectedAsync(client, origin, bearer, "CON .txt", 10, Sha256([1, 2, 3]), token);
            await RequireRejectedAsync(client, origin, bearer, new string('a', 256), 10, Sha256([1, 2, 3]), token);
            await RequireRejectedAsync(client, origin, bearer, "name.bin", -1, Sha256([1, 2, 3]), token);
            await RequireRejectedAsync(client, origin, bearer, "name.bin", 10, "ABC", token);
            await RequireRejectedAsync(client, origin, bearer, "name.bin", 9 * 1024L * 1024 * 1024, Sha256([1]), token);
            var badRequest = await SendAsync(client, Authorized(HttpMethod.Post, new Uri(origin, "/v1/uploads"), bearer,
                JsonBody(new { requestId = "short", fileName = "name.bin", size = 10, sha256 = Sha256([1]) })), token);
            Require(badRequest.Status == HttpStatusCode.BadRequest && Code(badRequest.Body) == "invalid_request_id",
                "upload invalid request id");

            multiRequestId = RequestId();
            var created = await CreateAsync(client, origin, bearer, multiRequestId, multiName, multi.Length, multiSha, token);
            Require(created.Status == HttpStatusCode.Created, "upload created");
            multiId = Field(created.Body, "uploadId")!;
            Require(Field(created.Body, "state") == "receiving" && Field(created.Body, "chunkSize") == "1048576" &&
                Field(created.Body, "committedOffset") == "0", "upload initial status");

            var repeat = await CreateAsync(client, origin, bearer, multiRequestId, multiName, multi.Length,
                multiSha, token);
            Require(repeat.Status == HttpStatusCode.OK && Field(repeat.Body, "uploadId") == multiId,
                "upload idempotent create");

            var conflict = await CreateAsync(client, origin, bearer, multiRequestId, "other.bin",
                multi.Length, multiSha, token);
            Require(conflict.Status == HttpStatusCode.Conflict && Code(conflict.Body) == "upload_request_conflict",
                "upload request conflict");

            var busy = await CreateAsync(client, origin, bearer, RequestId(), "second.bin", 4, Sha256([4]), token);
            Require(busy.Status == HttpStatusCode.Conflict && Code(busy.Body) == "upload_in_progress",
                "upload single active transfer");

            var concurrent = await Task.WhenAll(
                PutChunkAsync(client, origin, bearer, multiId, 0, multi, 0, 1024 * 1024, token),
                PutChunkAsync(client, origin, bearer, multiId, 0, multi, 0, 1024 * 1024, token));
            Require(concurrent.Count(result => result.Status == HttpStatusCode.OK) == 1 &&
                concurrent.Count(result => result.Status == HttpStatusCode.Conflict && Code(result.Body) == "offset_conflict") == 1,
                "concurrent duplicate chunks commit once");

            var replay = await PutChunkAsync(client, origin, bearer, multiId, 0, multi, 0, 1024 * 1024, token);
            Require(replay.Status == HttpStatusCode.Conflict && Code(replay.Body) == "offset_conflict",
                "upload stale offset rejected");

            var shortChunk = await PutChunkAsync(client, origin, bearer, multiId, 1024 * 1024, multi, 0, 100, token);
            Require(shortChunk.Status == HttpStatusCode.Conflict, "upload body length rejected");

            var reconciling = await SendAsync(client, Authorized(HttpMethod.Get,
                new Uri(origin, $"/v1/uploads/{multiId}"), bearer), token);
            Require(reconciling.Status == HttpStatusCode.OK && Field(reconciling.Body, "committedOffset") == "1048576",
                "upload status reconciliation");

            if (OperatingSystem.IsWindows())
            {
                var metadataPath = Path.Combine(root, "uploads", multiId, "meta.json");
                using (new FileStream(metadataPath, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    var persistenceFailure = await PutChunkAsync(client, origin, bearer, multiId, 1024 * 1024,
                        multi, 1024 * 1024, 1024 * 1024, token);
                    Require(persistenceFailure.Status == HttpStatusCode.InternalServerError &&
                        Code(persistenceFailure.Body) == "storage_write_failed",
                        $"metadata persistence failure response ({(int)persistenceFailure.Status} {persistenceFailure.Body})");
                }

                var unchanged = await SendAsync(client, Authorized(HttpMethod.Get,
                    new Uri(origin, $"/v1/uploads/{multiId}"), bearer), token);
                Require(Field(unchanged.Body, "committedOffset") == "1048576",
                    "metadata persistence failure keeps committed offset");
            }

            var retriedChunk = await PutChunkAsync(client, origin, bearer, multiId, 1024 * 1024, multi,
                1024 * 1024, 1024 * 1024, token);
            Require(retriedChunk.Status == HttpStatusCode.OK && Field(retriedChunk.Body, "committedOffset") == "2097152",
                "retry after metadata failure");
        }

        var dataPart = Path.Combine(root, "uploads", multiId, "data.part");
        await using (var tail = new FileStream(dataPart, FileMode.Append, FileAccess.Write, FileShare.None))
        {
            await tail.WriteAsync(new byte[300], token);
        }

        Require(new FileInfo(dataPart).Length == 2 * 1024 * 1024 + 300, "uncommitted tail present");

        await using (var host = ProbeHost.Build(IPAddress.Loopback, 0, certificate, null, bearer, root))
        {
            await host.StartAsync(token);
            var restarted = new Uri(host.Urls.Single());

            var recovered = await SendAsync(client, Authorized(HttpMethod.Get,
                new Uri(restarted, $"/v1/uploads/{multiId}"), bearer), token);
            Require(recovered.Status == HttpStatusCode.OK && Field(recovered.Body, "state") == "receiving" &&
                Field(recovered.Body, "committedOffset") == "2097152", "restart status recovery");
            Require(new FileInfo(dataPart).Length == 2 * 1024 * 1024, "restart truncates uncommitted tail");
            var idempotentAfterRestart = await CreateAsync(client, restarted, bearer, multiRequestId, multiName,
                multi.Length, multiSha, token);
            Require(idempotentAfterRestart.Status == HttpStatusCode.OK &&
                Field(idempotentAfterRestart.Body, "uploadId") == multiId &&
                Field(idempotentAfterRestart.Body, "committedOffset") == "2097152",
                "idempotent create after restart");

            var offset = 2 * 1024 * 1024;
            while (offset < multi.Length)
            {
                var length = Math.Min(1024 * 1024, multi.Length - offset);
                var chunk = await PutChunkAsync(client, restarted, bearer, multiId, offset, multi, offset, length, token);
                Require(chunk.Status == HttpStatusCode.OK &&
                    Field(chunk.Body, "committedOffset") == (offset + length).ToString(),
                    $"upload chunk at {offset}");
                offset += length;
            }

            var completed = await SendAsync(client, Authorized(HttpMethod.Post,
                new Uri(restarted, $"/v1/uploads/{multiId}/complete"), bearer), token);
            Require(completed.Status == HttpStatusCode.OK && Field(completed.Body, "state") == "completed" &&
                Field(completed.Body, "fileName") == multiName, "upload completion");
            Require(File.ReadAllBytes(Path.Combine(root, "inbox", multiName)).AsSpan().SequenceEqual(multi),
                "upload final content");

            var single = new byte[1000];
            new Random(7).NextBytes(single);
            var singleCreated = await CreateAsync(client, restarted, bearer, RequestId(), "single.bin", single.Length,
                Sha256(single), token);
            var singleId = Field(singleCreated.Body, "uploadId")!;
            var singleChunk = await PutChunkAsync(client, restarted, bearer, singleId, 0, single, 0, single.Length, token);
            Require(singleChunk.Status == HttpStatusCode.OK, "upload single chunk");
            var singleDone = await SendAsync(client, Authorized(HttpMethod.Post,
                new Uri(restarted, $"/v1/uploads/{singleId}/complete"), bearer), token);
            Require(singleDone.Status == HttpStatusCode.OK && Field(singleDone.Body, "state") == "completed",
                "upload single chunk completion");

            var emptyCreated = await CreateAsync(client, restarted, bearer, RequestId(), "empty.bin", 0,
                Sha256([]), token);
            var emptyId = Field(emptyCreated.Body, "uploadId")!;
            var emptyDone = await SendAsync(client, Authorized(HttpMethod.Post,
                new Uri(restarted, $"/v1/uploads/{emptyId}/complete"), bearer), token);
            Require(emptyDone.Status == HttpStatusCode.OK && Field(emptyDone.Body, "committedOffset") == "0" &&
                new FileInfo(Path.Combine(root, "inbox", "empty.bin")).Length == 0,
                "zero-byte upload completion");

            var duplicateNameData = new byte[] { 2, 4, 6 };
            var duplicateNameCreated = await CreateAsync(client, restarted, bearer, RequestId(), multiName,
                duplicateNameData.Length, Sha256(duplicateNameData), token);
            var duplicateNameId = Field(duplicateNameCreated.Body, "uploadId")!;
            await PutChunkAsync(client, restarted, bearer, duplicateNameId, 0, duplicateNameData, 0,
                duplicateNameData.Length, token);
            var duplicateNameDone = await SendAsync(client, Authorized(HttpMethod.Post,
                new Uri(restarted, $"/v1/uploads/{duplicateNameId}/complete"), bearer), token);
            Require(duplicateNameDone.Status == HttpStatusCode.OK && Field(duplicateNameDone.Body, "fileName") == "multi (1).bin" &&
                File.ReadAllBytes(Path.Combine(root, "inbox", "multi (1).bin")).AsSpan().SequenceEqual(duplicateNameData),
                "duplicate filename is preserved with a unique destination");

            var cancelCreated = await CreateAsync(client, restarted, bearer, RequestId(), "cancel.bin", 10,
                Sha256(new byte[10]), token);
            var cancelId = Field(cancelCreated.Body, "uploadId")!;
            var cancelled = await SendAsync(client, Authorized(HttpMethod.Delete,
                new Uri(restarted, $"/v1/uploads/{cancelId}"), bearer), token);
            Require(cancelled.Status == HttpStatusCode.OK && Field(cancelled.Body, "state") == "cancelled",
                "upload cancel");
            Require(!File.Exists(Path.Combine(root, "uploads", cancelId, "data.part")),
                "upload cancel removes partial data");
            var cancelAgain = await SendAsync(client, Authorized(HttpMethod.Delete,
                new Uri(restarted, $"/v1/uploads/{cancelId}"), bearer), token);
            Require(cancelAgain.Status == HttpStatusCode.OK && Field(cancelAgain.Body, "state") == "cancelled",
                "upload cancel idempotent");
            var cancelCompleted = await SendAsync(client, Authorized(HttpMethod.Delete,
                new Uri(restarted, $"/v1/uploads/{multiId}"), bearer), token);
            Require(cancelCompleted.Status == HttpStatusCode.Conflict && Code(cancelCompleted.Body) == "upload_completed",
                "upload cancel completed rejected");

            var good = new byte[500];
            var bad = new byte[500];
            new Random(9).NextBytes(good);
            new Random(10).NextBytes(bad);
            var integrityCreated = await CreateAsync(client, restarted, bearer, RequestId(), "integrity.bin", good.Length,
                Sha256(good), token);
            var integrityId = Field(integrityCreated.Body, "uploadId")!;
            await PutChunkAsync(client, restarted, bearer, integrityId, 0, bad, 0, bad.Length, token);
            var integrity = await SendAsync(client, Authorized(HttpMethod.Post,
                new Uri(restarted, $"/v1/uploads/{integrityId}/complete"), bearer), token);
            Require(integrity.Status == HttpStatusCode.UnprocessableEntity &&
                Code(integrity.Body) == "integrity_check_failed", "upload integrity mismatch");
            var failed = await SendAsync(client, Authorized(HttpMethod.Get,
                new Uri(restarted, $"/v1/uploads/{integrityId}"), bearer), token);
            Require(Field(failed.Body, "state") == "failed", "upload integrity marks failed");
            Require(!File.Exists(Path.Combine(root, "uploads", integrityId, "data.part")),
                "integrity failure removes untrusted data");
        }

        await using (var recoveredHost = ProbeHost.Build(IPAddress.Loopback, 0, certificate, null, bearer, root))
        {
            await recoveredHost.StartAsync(token);
            var recoveredOrigin = new Uri(recoveredHost.Urls.Single());
            var completedAgain = await SendAsync(client, Authorized(HttpMethod.Get,
                new Uri(recoveredOrigin, $"/v1/uploads/{multiId}"), bearer), token);
            Require(completedAgain.Status == HttpStatusCode.OK &&
                Field(completedAgain.Body, "state") == "completed" &&
                Field(completedAgain.Body, "fileName") == multiName,
                "completed upload survives restart");
        }
    }
    finally
    {
        try
        {
            Directory.Delete(root, true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }
}

static async Task RequireRejectedAsync(HttpClient client, Uri origin, string bearer, string fileName, long size,
    string sha256, CancellationToken token)
{
    var invalid = await SendAsync(client, Authorized(HttpMethod.Post, new Uri(origin, "/v1/uploads"), bearer,
        JsonBody(new { requestId = RequestId(), fileName, size, sha256 })), token);
    Require(invalid.Status == HttpStatusCode.BadRequest &&
        Code(invalid.Body) is "invalid_filename" or "invalid_size" or "invalid_sha256", "upload invalid metadata");
}

static Task<(HttpStatusCode Status, string Body)> CreateAsync(HttpClient client, Uri origin, string bearer,
    string requestId, string fileName, long size, string sha256, CancellationToken token) =>
    SendAsync(client, Authorized(HttpMethod.Post, new Uri(origin, "/v1/uploads"), bearer,
        JsonBody(new { requestId, fileName, size, sha256 })), token);

static Task<(HttpStatusCode Status, string Body)> PutChunkAsync(HttpClient client, Uri origin, string bearer,
    string uploadId, long offset, byte[] data, int start, int length, CancellationToken token)
{
    var content = new ByteArrayContent(data, start, length);
    content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
    return SendAsync(client, Authorized(HttpMethod.Put,
        new Uri(origin, $"/v1/uploads/{uploadId}/chunks/{offset}"), bearer, content), token);
}

static HttpRequestMessage Authorized(HttpMethod method, Uri uri, string bearer, HttpContent? content = null)
{
    var request = new HttpRequestMessage(method, uri);
    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
    if (content is not null)
    {
        request.Content = content;
    }

    return request;
}

static StringContent JsonBody(object value) =>
    new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");

static async Task<(HttpStatusCode Status, string Body)> SendAsync(HttpClient client, HttpRequestMessage request,
    CancellationToken token)
{
    using (request)
    using (var response = await client.SendAsync(request, token))
    {
        return (response.StatusCode, await response.Content.ReadAsStringAsync(token));
    }
}

static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

static string RequestId() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16))
    .TrimEnd('=').Replace('+', '-').Replace('/', '_');

static string? Field(string json, string name)
{
    using var document = JsonDocument.Parse(json);
    return document.RootElement.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null
        ? value.ValueKind == JsonValueKind.Number ? value.GetRawText() : value.GetString()
        : null;
}

static string? Code(string json) => Field(json, "code");

sealed class PairingTestClock : TimeProvider
{
    private long _timestamp;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _timestamp;
    public void Advance(TimeSpan elapsed) => _timestamp += elapsed.Ticks;
}
