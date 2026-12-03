using System.Reflection;
using Npgsql;

namespace FitnessClub.Persistence;

public static class DatabaseSetup
{
    public static void Initialize(NpgsqlDataSource source, string? snapshotFile = null, Func<string>? localAdminHash = null)
    {
        using var connection = source.OpenConnection();
        using var takeLock = new NpgsqlCommand("SELECT pg_advisory_lock(817241915)", connection);
        takeLock.ExecuteNonQuery();
        try
        {
            using var transaction = connection.BeginTransaction();
            var fresh = false;
            if (!string.IsNullOrWhiteSpace(snapshotFile))
            {
                using var inspect = new NpgsqlCommand("""
                    SELECT NOT EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
                        WHERE n.nspname=current_schema() AND c.relkind IN ('r','p','v','m','S','f'))
                    """, connection, transaction);
                fresh = (bool)inspect.ExecuteScalar()!;
            }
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
            if (fresh)
            {
                if (!File.Exists(snapshotFile)) throw new InvalidDataException("Нет указанного файла начальных данных. Верните каталог data из архива клуба.");
                ClubSnapshot.Import(snapshotFile!, connection, transaction,
                    localAdminHash ?? throw new InvalidOperationException("Не задан первоначальный пароль локальной копии."));
                Console.WriteLine("Загружен снимок FitnessClub: " + Path.GetFileName(snapshotFile));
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
