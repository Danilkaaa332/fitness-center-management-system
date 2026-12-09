using System.Net.Http.Json;
using FitnessClub.Contracts;
using FitnessClub.Persistence;
using Npgsql;

namespace FitnessClub.Tests;

public class SnapshotTests
{
    [PostgresFact]
    public async Task Copy_PreservesRecordsAndAuditAndKeepsSubsequentLocalChanges()
    {
        await using var app = await PostgresTestHost.StartAsync();
        var customer = await app.Customer();
        var sale = await app.Sale(customer.Id);
        (await app.Admin.PostAsJsonAsync("/api/memberships", sale)).EnsureSuccessStatusCode();
        var workoutResponse = await app.Admin.PostAsJsonAsync("/api/workouts",
            new WorkoutRequest(customer.Id, "Кардио", ClubRules.Today.AddDays(2).AddHours(11), "Переносимая тренировка"));
        workoutResponse.EnsureSuccessStatusCode();
        var workout = (await workoutResponse.Content.ReadFromJsonAsync<WorkoutDto>())!;
        await WithCopy(app, async (source, file) =>
        {
            var text = await File.ReadAllTextAsync(file);
            Assert.DoesNotContain("password_hash", text);
            Assert.Contains("workouts", text);
            DatabaseSetup.Initialize(source, file, () => "local-hash");
            Assert.Equal(customer.Id, await Scalar(source, "SELECT id FROM customers"));
            Assert.Equal(customer.Id, await Scalar(source, "SELECT customer_id FROM memberships"));
            Assert.Equal(workout.Id, await Scalar(source, "SELECT id FROM workouts"));
            Assert.Equal("Кардио", await Scalar(source, "SELECT workout_type FROM workouts"));
            Assert.Equal("local-hash", await Scalar(source, "SELECT password_hash FROM employees WHERE login='admin'"));
            await using var original = NpgsqlDataSource.Create(app.Connection);
            Assert.Equal(await Scalar(original, "SELECT max(id) FROM audit_events"), await Scalar(source, "SELECT max(id) FROM audit_events"));
            Assert.NotEqual(await Scalar(original, "SELECT id FROM club_instance"), await Scalar(source, "SELECT id FROM club_instance"));
            var oldMax = (long)(await Scalar(source, "SELECT max(id) FROM audit_events"))!;
            await using (var edit = source.CreateCommand("UPDATE customers SET phone='70000000077'")) await edit.ExecuteNonQueryAsync();
            Assert.True((long)(await Scalar(source, "SELECT max(id) FROM audit_events"))! > oldMax);
            File.Delete(file);
            DatabaseSetup.Initialize(source, file, () => throw new Exception("Repeated import"));
            Assert.Equal("70000000077", await Scalar(source, "SELECT phone FROM customers"));
        });
    }

    private static async Task<object?> Scalar(NpgsqlDataSource source, string sql)
    {
        await using var query = source.CreateCommand(sql);
        return await query.ExecuteScalarAsync();
    }

    private static async Task WithCopy(PostgresTestHost app, Func<NpgsqlDataSource, string, Task> check)
    {
        var schema = "copy_test_" + Guid.NewGuid().ToString("N");
        var dir = Directory.CreateTempSubdirectory("club-copy-");
        await using var existing = NpgsqlDataSource.Create(app.Connection);
        try
        {
            await using (var create = existing.CreateCommand($"CREATE SCHEMA {schema}")) await create.ExecuteNonQueryAsync();
            var options = new NpgsqlConnectionStringBuilder(app.Connection) { SearchPath = schema, Pooling = false };
            await using var destination = NpgsqlDataSource.Create(options.ConnectionString);
            var file = Path.Combine(dir.FullName, "club.jsonl");
            ClubSnapshot.Export(app.Connection, file);
            await check(destination, file);
        }
        finally
        {
            await using var drop = existing.CreateCommand($"DROP SCHEMA IF EXISTS {schema} CASCADE");
            await drop.ExecuteNonQueryAsync();
            dir.Delete(recursive: true);
        }
    }
}
