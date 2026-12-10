using System.Net;
using System.Net.Http.Json;
using FitnessClub.Contracts;
using FitnessClub.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace FitnessClub.Tests;

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {

        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FITNESS_TEST_POSTGRES")))
        {
            Skip = "Не задана FITNESS_TEST_POSTGRES. Для запуска PostgreSQL-интеграционных тестов " +
                   "поднимите отдельную БД командой FitnessClub/Start-TestDatabase.cmd и выберите FitnessClub.runsettings в Visual Studio.";
        }
    }
}

internal sealed class PostgresTestHost : IAsyncDisposable
{
    private static int _customerSequence;
    private readonly string _base;
    private readonly string _schema = "club_test_" + Guid.NewGuid().ToString("N");
    private readonly string _password = Guid.NewGuid().ToString("N");
    private readonly Factory _factory;
    public string Connection { get; }
    public HttpClient Admin { get; private set; } = null!;

    public string TemporaryPassword => _password;

    private PostgresTestHost(bool setup)
    {
        _base = Environment.GetEnvironmentVariable("FITNESS_TEST_POSTGRES") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(_base))
            throw new InvalidOperationException("Не задан FITNESS_TEST_POSTGRES. Запустите FitnessClub/Start-TestDatabase.cmd и выберите FitnessClub.runsettings в Visual Studio.");
        Connection = new NpgsqlConnectionStringBuilder(_base) { SearchPath = _schema, Pooling = false }.ConnectionString;
        _factory = new Factory(Connection, _password, setup);
    }

    private sealed class Factory(string connection, string password, bool setup) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");

            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:FitnessClub"] = connection,
                    ["FITNESS_ADMIN_PASSWORD"] = password,
                    ["FITNESS_LOCAL_ADMIN_SETUP"] = setup ? "1" : "0"
                });
            });
        }
    }

    public HttpClient Client() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
    public static async Task<PostgresTestHost> StartAsync(bool legacy = false, bool setup = false)
    {
        var host = new PostgresTestHost(setup);
        await UsingSql(host._base, "CREATE SCHEMA " + host._schema);
        try
        {
            if (legacy) await host.SeedOldVersion();
            host.Admin = host.Client();
            var response = await host.Admin.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", host._password));
            response.EnsureSuccessStatusCode();
            return host;
        }
        catch { await host.DisposeAsync(); throw; }
    }

    private static async Task UsingSql(string connection, string sql)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, db);
        await cmd.ExecuteNonQueryAsync();
    }
    private async Task SeedOldVersion()
    {
        var assembly = typeof(DatabaseSetup).Assembly;
        var name = assembly.GetManifestResourceNames().Single(s => s.EndsWith("001_initial.sql", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        await UsingSql(Connection, await reader.ReadToEndAsync());
        await using var db = new NpgsqlConnection(Connection);
        await db.OpenAsync();
        await using var history = new NpgsqlCommand("""
            CREATE TABLE schema_migrations(version text PRIMARY KEY, applied_at timestamptz NOT NULL DEFAULT now());
            """, db);
        await history.ExecuteNonQueryAsync();
        await using var version = new NpgsqlCommand("INSERT INTO schema_migrations(version) VALUES($1)", db);
        version.Parameters.AddWithValue(name);
        await version.ExecuteNonQueryAsync();
        await UsingSql(Connection, """
            WITH c AS (INSERT INTO customers VALUES(gen_random_uuid(),'До обновления','не указан','1980-03-02') RETURNING id),
            m AS (INSERT INTO memberships SELECT gen_random_uuid(),id,'Старый тариф','2020-01-01','2020-01-31',700,'Blocked'
                  FROM c RETURNING id,customer_id)
            INSERT INTO visits SELECT gen_random_uuid(),customer_id,id,'2020-01-07 17:30:00','Registered' FROM m;
            """);
    }
    public async ValueTask DisposeAsync()
    {
        Admin?.Dispose();
        try { await _factory.DisposeAsync(); }
        finally { await UsingSql(_base, "DROP SCHEMA " + _schema + " CASCADE"); }
    }

    public async Task<CustomerDto> Customer()
    {

        var sequence = Interlocked.Increment(ref _customerSequence);
        var phone = "+7900" + sequence.ToString("D7");
        var response = await Admin.PostAsJsonAsync("/api/customers", new CreateCustomerRequest("Тестовый клиент " + sequence, phone, new DateTime(1999, 2, 3), Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var customer = (await response.Content.ReadFromJsonAsync<CustomerDto>())!;
        Assert.Equal($"/api/customers/{customer.Id}", response.Headers.Location!.ToString());
        return customer;
    }
    public async Task<SellMembershipRequest> Sale(Guid customer)
    {
        var tariffs = await Admin.GetFromJsonAsync<List<TariffDto>>("/api/tariffs");
        var tariff = tariffs!.Single(t => t.DurationDays == 30);
        return new(Guid.NewGuid(), customer, tariff.Id, ClubRules.Today.AddDays(-5), tariff.Price, tariff.DurationDays, tariff.Name);
    }

    public async Task<MembershipDto> ActiveMembership(Guid customer, DateTime? startDate = null)
    {
        var sale = await Sale(customer);
        if (startDate.HasValue) sale = sale with { StartDate = startDate.Value.Date };
        var response = await Admin.PostAsJsonAsync("/api/memberships", sale);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<MembershipDto>())!;
    }
}
