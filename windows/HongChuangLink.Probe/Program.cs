using System.Net;
using System.Net.Sockets;
using HongChuangLink.Core;
using HongChuangLink.Host;
using Microsoft.Extensions.Hosting;

if (args is ["--help"])
{
    PrintUsage();
    return 0;
}

if (args.Length is not (4 or 6) ||
    args[0] != "--host" ||
    args[2] != "--port" ||
    (args.Length == 6 && args[4] != "--certificate-ip") ||
    !IPAddress.TryParse(args[1], out var address) ||
    !IsUnicastIpv4(address) ||
    !int.TryParse(args[3], out var port) || port is < 1 or > 65535)
{
    PrintUsage();
    return 2;
}

var certificateAddress = address;
if (args.Length == 6)
{
    if (!IPAddress.TryParse(args[5], out var parsedCertificate) || !IsUnicastIpv4(parsedCertificate))
    {
        PrintUsage();
        return 2;
    }

    certificateAddress = parsedCertificate;
}

try
{
    using var identity = ProbeIdentity.Create(certificateAddress);
    await using var app = ProbeHost.Build(address, port, identity.ServerCertificate,
        () => Console.WriteLine("Received HongChuang-Link M0 WSS probe"));
    await app.StartAsync();
    Console.WriteLine($"M0 probe listening on https://{address}:{port}");
    if (!certificateAddress.Equals(address))
    {
        Console.WriteLine($"Certificate IP (SAN): {certificateAddress}");
    }
    Console.WriteLine($"CA DER (Base64): {identity.CaDerBase64}");
    Console.WriteLine($"Server public-key PIN: {identity.ServerPublicKeyPin}");
    await app.WaitForShutdownAsync();
    return 0;
}
catch (IOException error)
{
    Console.Error.WriteLine($"Cannot listen at {address}:{port}. {error.Message}");
    return 1;
}

static bool IsUnicastIpv4(IPAddress candidate) =>
    candidate.AddressFamily == AddressFamily.InterNetwork &&
    candidate.GetAddressBytes()[0] is > 0 and < 224;

static void PrintUsage() => Console.WriteLine("Usage: HongChuangLink.Probe --host <unicast IPv4> --port <1-65535> [--certificate-ip <unicast IPv4>]");
