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

if (args is not ["--host", var host, "--port", var portText] ||
    !IPAddress.TryParse(host, out var address) ||
    address.AddressFamily != AddressFamily.InterNetwork ||
    address.GetAddressBytes()[0] is 0 or >= 224 ||
    !int.TryParse(portText, out var port) || port is < 1 or > 65535)
{
    PrintUsage();
    return 2;
}

try
{
    using var identity = ProbeIdentity.Create(address);
    await using var app = ProbeHost.Build(address, port, identity.ServerCertificate);
    await app.StartAsync();
    Console.WriteLine($"M0 probe listening on https://{address}:{port}");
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

static void PrintUsage() => Console.WriteLine("Usage: HongChuangLink.Probe --host <unicast IPv4> --port <1-65535>");
