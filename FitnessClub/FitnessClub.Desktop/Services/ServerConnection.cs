using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace FitnessClub.Desktop.Services;

internal sealed record ServerConnection(Uri Address, byte[]? CertificateHash = null)
{
    internal const string ProfileName = "FitnessClub.connection.json";

    public static ServerConnection Load()
    {
        var local = Environment.GetEnvironmentVariable("FITNESS_LOCAL_API_URL");
        if (!string.IsNullOrWhiteSpace(local))
        {
            var uri = ServerUri(local, requireHttps: false);
            if (!uri.IsLoopback) throw new InvalidDataException("Для автономного запуска требуется адрес на этом компьютере.");
            return new(uri);
        }
        var explicitProfile = Environment.GetEnvironmentVariable("FITNESS_CONNECTION_FILE");
        if (!string.IsNullOrWhiteSpace(explicitProfile)) return FromFile(explicitProfile);
        var besideClient = Path.Combine(AppContext.BaseDirectory, ProfileName);
        if (File.Exists(besideClient)) return FromFile(besideClient);
        var configured = Environment.GetEnvironmentVariable("FITNESS_API_URL") ?? "http://localhost:5080/";
        return new(ServerUri(configured, requireHttps: false));
    }

    private sealed record Profile(int Version, string? Server, string? Sha256);

    internal static ServerConnection FromFile(string path)
    {
        if (!File.Exists(path)) throw new InvalidDataException("Файл подключения не найден. Получите рабочее место с основного ПК.");
        var file = new FileInfo(path);
        if (file.Length > 8192) throw new InvalidDataException("Файл подключения превышает допустимый размер.");
        var profile = JsonSerializer.Deserialize<Profile>(File.ReadAllText(path), JsonSerializerOptions.Web);
        if (profile?.Version != 1 || profile.Sha256?.Length != 64 || !profile.Sha256.All(Uri.IsHexDigit))
            throw new InvalidDataException("Проверьте версию и отпечаток сертификата в файле подключения.");
        return new(ServerUri(profile.Server, requireHttps: true), Convert.FromHexString(profile.Sha256));
    }

    private static Uri ServerUri(string? address, bool requireHttps)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "https" && (requireHttps || uri.Scheme != "http")) ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 || (requireHttps && uri.AbsolutePath != "/"))
            throw new InvalidDataException("Укажите адрес сервера и порт. Файл рабочего места требует HTTPS.");
        return uri.AbsolutePath.EndsWith('/') ? uri : new Uri(uri.AbsoluteUri + "/");
    }

    internal HttpClientHandler CreateHandler()
    {
        var handler = new HttpClientHandler { CookieContainer = new CookieContainer(), AllowAutoRedirect = false };
        if (CertificateHash is { } expected)
        {
            handler.ServerCertificateCustomValidationCallback = (request, cert, _, _) =>
                request.RequestUri is { } target && target.Scheme == "https" &&
                target.Authority.Equals(Address.Authority, StringComparison.OrdinalIgnoreCase) && cert != null &&
                DateTime.UtcNow >= cert.NotBefore.ToUniversalTime() && DateTime.UtcNow <= cert.NotAfter.ToUniversalTime() &&
                CryptographicOperations.FixedTimeEquals(cert.GetCertHash(HashAlgorithmName.SHA256), expected);
        }
        return handler;
    }
}
