using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace HongChuangLink.Core;

public sealed class ProbeIdentity : IDisposable
{
    private ProbeIdentity(X509Certificate2 authority, X509Certificate2 serverCertificate)
    {
        Authority = authority;
        ServerCertificate = serverCertificate;
    }

    public X509Certificate2 Authority { get; }
    public X509Certificate2 ServerCertificate { get; }
    public string CaDerBase64 => Convert.ToBase64String(Authority.RawData);

    public string ServerPublicKeyPin =>
        Convert.ToBase64String(SHA256.HashData(ServerCertificate.PublicKey.ExportSubjectPublicKeyInfo()));

    public static ProbeIdentity Create(IPAddress certificateAddress) => Create(certificateAddress, compact: false);

    public static ProbeIdentity CreateForPairing(IPAddress certificateAddress) => Create(certificateAddress, compact: true);

    private static ProbeIdentity Create(IPAddress certificateAddress, bool compact)
    {
        var now = DateTimeOffset.UtcNow;
        using var authorityRsa = compact ? null : RSA.Create(2048);
        using var authorityEc = compact ? ECDsa.Create(ECCurve.NamedCurves.nistP256) : null;
        var authorityRequest = authorityEc is not null
            ? new CertificateRequest("CN=HongChuang-Link Pairing CA", authorityEc, HashAlgorithmName.SHA256)
            : new CertificateRequest("CN=HongChuang-Link M0 Test CA", authorityRsa!, HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
        authorityRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, critical: true));
        authorityRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, critical: true));
        authorityRequest.CertificateExtensions.Add(
            new X509SubjectKeyIdentifierExtension(authorityRequest.PublicKey, critical: false));

        using var authority = authorityRequest.CreateSelfSigned(now.AddMinutes(-5), now.AddDays(1));
        using var serverRsa = compact ? null : RSA.Create(2048);
        using var serverEc = compact ? ECDsa.Create(ECCurve.NamedCurves.nistP256) : null;
        var serverRequest = serverEc is not null
            ? new CertificateRequest($"CN={certificateAddress}", serverEc, HashAlgorithmName.SHA256)
            : new CertificateRequest($"CN={certificateAddress}", serverRsa!, HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
        serverRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, critical: true));
        serverRequest.CertificateExtensions.Add(
            new X509KeyUsageExtension(
                compact ? X509KeyUsageFlags.DigitalSignature :
                    X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, critical: true));
        serverRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, critical: false));
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(certificateAddress);
        serverRequest.CertificateExtensions.Add(names.Build());

        using var server = serverRequest.Create(authority, now.AddMinutes(-5), now.AddHours(12),
            RandomNumberGenerator.GetBytes(16));
        if (!OperatingSystem.IsWindows())
        {
            return new ProbeIdentity(X509CertificateLoader.LoadCertificate(authority.RawData),
                serverEc is not null ? server.CopyWithPrivateKey(serverEc) : server.CopyWithPrivateKey(serverRsa!));
        }

        // Schannel needs a key container during the handshake. The imported key is tied to certificate disposal.
        using var withKey = serverEc is not null ? server.CopyWithPrivateKey(serverEc) : server.CopyWithPrivateKey(serverRsa!);
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var pfx = withKey.Export(X509ContentType.Pfx, password);
        try
        {
            return new ProbeIdentity(X509CertificateLoader.LoadCertificate(authority.RawData),
                X509CertificateLoader.LoadPkcs12(pfx, password, X509KeyStorageFlags.UserKeySet));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pfx);
        }
    }

    public void Dispose()
    {
        ServerCertificate.Dispose();
        Authority.Dispose();
    }
}
