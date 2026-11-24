using System.Reflection;
using Npgsql;

namespace FitnessClub.Persistence;

public static class DatabaseSetup
{
    public static void Initialize(NpgsqlDataSource source)
    {
        using var connection = source.OpenConnection();
        using var takeLock = new NpgsqlCommand("SELECT pg_advisory_lock(817241915)", connection);
        takeLock.ExecuteNonQuery();
        try
        {
            using var transaction = connection.BeginTransaction();
            using var history = new NpgsqlCommand("""
                CREATE TABLE IF NOT EXISTS schema_migrations (
                    version text PRIMARY KEY, applied_at timestamptz NOT NULL DEFAULT now());
                """, connection, transaction);
            history.ExecuteNonQuery();
            var assembly = typeof(DatabaseSetup).Assembly;
            foreach (var name in assembly.GetManifestResourceNames().Where(n => n.EndsWith(".sql")).Order())
            {
                using var exists = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM schema_migrations WHERE version = $1)", connection, transaction);
                exists.Parameters.AddWithValue(name);
                if ((bool)exists.ExecuteScalar()!) continue;
                using var stream = assembly.GetManifestResourceStream(name)!;
                using var reader = new StreamReader(stream);
                using var apply = new NpgsqlCommand(reader.ReadToEnd(), connection, transaction);
                apply.ExecuteNonQuery();
                using var record = new NpgsqlCommand("INSERT INTO schema_migrations(version) VALUES ($1)", connection, transaction);
                record.Parameters.AddWithValue(name);
                record.ExecuteNonQuery();
            }
            transaction.Commit();
        }
        finally
        {
            using var release = new NpgsqlCommand("SELECT pg_advisory_unlock(817241915)", connection);
            release.ExecuteNonQuery();
        }
    }
}
