using System.Text.Json;
using Npgsql;

namespace FitnessClub.Api;

internal static class DatabaseProbe
{
    public static int Run(ServerSettings settings)
    {
        try
        {
            var options = new NpgsqlConnectionStringBuilder(settings.ConnectionString())
            { Timeout = 3, CommandTimeout = 5, Pooling = false };
            using var db = new NpgsqlConnection(options.ConnectionString);
            db.Open();
            using var tables = new NpgsqlCommand("""
                SELECT to_regclass('customers') IS NOT NULL AND to_regclass('memberships') IS NOT NULL
                       AND to_regclass('visits') IS NOT NULL
                """, db);
            if (!(bool)tables.ExecuteScalar()!)
            {
                Console.WriteLine("""{"state":"NoClubTables"}""");
                return 0;
            }
            var identity = DatabaseIdentity(db);
            using var counts = new NpgsqlCommand("""
                SELECT (SELECT count(*) FROM customers), (SELECT count(*) FROM memberships), (SELECT count(*) FROM visits)
                """, db);
            long customers, memberships, visits;
            using (var r = counts.ExecuteReader())
            {
                r.Read();
                customers = r.GetInt64(0);
                memberships = r.GetInt64(1);
                visits = r.GetInt64(2);
            }
            using var workoutTable = new NpgsqlCommand("SELECT to_regclass('workouts') IS NOT NULL", db);
            var hasWorkouts = (bool)workoutTable.ExecuteScalar()!;
            long workouts = 0;
            if (hasWorkouts)
            {
                using var workoutCount = new NpgsqlCommand("SELECT count(*) FROM workouts", db);
                workouts = (long)workoutCount.ExecuteScalar()!;
            }
            Console.WriteLine(JsonSerializer.Serialize(new
            { state = "Ready", customers, memberships, visits, workouts, identity }));
            return 0;
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or ArgumentException or TimeoutException)
        {
            Console.WriteLine("""{"state":"Unavailable"}""");
            return 2;
        }
    }

    public static string? DatabaseIdentity(NpgsqlConnection db)
    {
        using var exists = new NpgsqlCommand("SELECT to_regclass('club_instance') IS NOT NULL", db);
        if ((bool)exists.ExecuteScalar()!)
        {
            using var instance = new NpgsqlCommand("SELECT id::text FROM club_instance", db);
            return instance.ExecuteScalar() as string;
        }
        using var id = new NpgsqlCommand("""
            SELECT system_identifier::text || '/' || (SELECT oid::text FROM pg_database WHERE datname = current_database()) || '/' || current_schema()
            FROM pg_catalog.pg_control_system()
            """, db);
        try { return id.ExecuteScalar() as string; }
        catch (PostgresException ex) when (ex.SqlState is "42501" or "42883")
        {
            return null;
        }
    }
}
