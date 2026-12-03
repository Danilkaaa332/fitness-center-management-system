using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace FitnessClub.Api;

internal static class SharedEndpoint
{
    public static X509Certificate2? Configure(WebApplicationBuilder builder)
    {
        var directory = builder.Configuration["FITNESS_TLS_STORE"];
        if (string.IsNullOrWhiteSpace(directory)) return null;

        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "server.pfx");
        if (!File.Exists(path)) CreateCertificate(path);

        var storage = OperatingSystem.IsWindows() ? X509KeyStorageFlags.UserKeySet : X509KeyStorageFlags.EphemeralKeySet;
        var cert = X509CertificateLoader.LoadPkcs12FromFile(path, null, storage);
        if (!cert.HasPrivateKey || cert.NotAfter.ToUniversalTime() <= DateTime.UtcNow)
            throw new InvalidOperationException("Проверьте сертификат сервера в томе club_tls.");
        var fingerprint = cert.GetCertHashString(HashAlgorithmName.SHA256);
        File.WriteAllText(Path.Combine(directory, "server.sha256"), fingerprint);
        builder.WebHost.ConfigureKestrel(options =>
        {
            var localPort = builder.Configuration.GetValue("FITNESS_LOCAL_LISTEN_PORT", 8080);
            if (OperatingSystem.IsWindows()) options.Listen(IPAddress.Loopback, localPort);
            else options.ListenAnyIP(localPort);
            options.ListenAnyIP(builder.Configuration.GetValue("FITNESS_TLS_LISTEN_PORT", 8443), listen => listen.UseHttps(cert));
        });
        return cert;
    }

    private static void CreateCertificate(string path)
    {
        using var key = RSA.Create(3072);
        var request = new CertificateRequest("CN=FitnessClub", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());

        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
        var temporary = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                file.Write(cert.Export(X509ContentType.Pfx));
                file.Flush(true);
            }
            try { File.Move(temporary, path); }
            catch (IOException) when (File.Exists(path)) { }
        }
        finally { File.Delete(temporary); }
    }
}
