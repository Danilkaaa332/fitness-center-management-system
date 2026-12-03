using Npgsql;

namespace FitnessClub.Api;

internal sealed class ServerSettings
{
    private readonly IConfiguration _configuration;
    private readonly Dictionary<string, string> _file = new(StringComparer.OrdinalIgnoreCase);

    public ServerSettings(IConfiguration configuration, string contentRoot)
    {
        _configuration = configuration;
        var root = SolutionDirectory(contentRoot) ?? SolutionDirectory(AppContext.BaseDirectory);
        if (root != null)
        {
            var path = Path.Combine(root, ".env");
            if (File.Exists(path)) ReadFile(path);
        }
    }

    private static string? SolutionDirectory(string start)
    {
        for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "FitnessClub.sln"))) return dir.FullName;
        return null;
    }

    private void ReadFile(string path)
    {
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var equals = line.IndexOf('=');
            if (equals < 1) continue;
            var value = line[(equals + 1)..].Trim();
            if (value.Length >= 2 && value[0] == value[^1] && value[0] is '\'' or '"') value = value[1..^1];
            _file[line[..equals].Trim()] = value;
        }
    }

    public string? Get(string name) => _configuration[name] ?? _file.GetValueOrDefault(name);

    public string? Secret(string name)
    {
        var path = Get(name + "_FILE");
        return string.IsNullOrWhiteSpace(path) ? Get(name) : File.ReadAllText(path).TrimEnd('\r', '\n');
    }

    public string ConnectionString()
    {
        var selectedExport = Environment.GetEnvironmentVariable("FITNESS_EXPORT_SELECTED") == "1";
        string? Value(string name) => selectedExport ? Environment.GetEnvironmentVariable(name) : Get(name);
        var explicitConnection = _configuration.GetConnectionString("FitnessClub");
        if (!selectedExport && !string.IsNullOrWhiteSpace(explicitConnection)) return explicitConnection;
        var password = selectedExport ? Environment.GetEnvironmentVariable("POSTGRES_PASSWORD") : Secret("POSTGRES_PASSWORD");
        var localCredentials = string.Equals(Value("FITNESS_LOCAL_DB_AUTH"), "1", StringComparison.Ordinal);
        if (string.IsNullOrWhiteSpace(password) && !localCredentials)
            throw new InvalidOperationException("Укажите POSTGRES_PASSWORD в FitnessClub/.env или ConnectionStrings__FitnessClub.");
        if (!int.TryParse(Value("POSTGRES_PORT") ?? "5432", out var port) || port is < 1 or > 65535)
            throw new InvalidOperationException("Проверьте POSTGRES_PORT в настройках FitnessClub.");
        return new NpgsqlConnectionStringBuilder
        {
            Host = Value("POSTGRES_HOST") ?? "localhost",
            Port = port,
            Database = Value("POSTGRES_DB") ?? "fitnessclub",
            Username = Value("POSTGRES_USER") ?? "fitnessclub",
            Password = string.IsNullOrEmpty(password) ? null : password
        }.ConnectionString;
    }
}
