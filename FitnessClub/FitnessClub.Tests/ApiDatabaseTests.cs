using System.Net;
using System.Net.Http.Json;
using System.Text;
using FitnessClub.Contracts;

namespace FitnessClub.Tests;

public class ApiDatabaseTests
{
    private const string Customers = "/api/customers", Members = "/api/memberships", Visits = "/api/visits";
    private static Task<HttpResponseMessage> Post(HttpClient client, string path, string json) =>
        client.PostAsync(path, new StringContent(json, Encoding.UTF8, "application/json"));

    [PostgresFact]
    public async Task ReversibleActions_RestoreTheSameCustomerAndMembershipWithoutAnotherSale()
    {
        await using var app = await PostgresTestHost.StartAsync();
        var c = await app.Customer();
        var path = $"{Customers}/{c.Id}";
        (await app.Admin.DeleteAsync(path)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await app.Admin.GetAsync(path)).StatusCode);
        Assert.Empty((await app.Admin.GetFromJsonAsync<List<CustomerDto>>(Customers))!);
        Assert.Equal(c.Id, Assert.Single((await app.Admin.GetFromJsonAsync<List<CustomerDto>>(Customers + "/archived"))!).Id);
        Assert.Equal(0, (await app.Admin.GetFromJsonAsync<SummaryReportDto>("/api/reports/summary"))!.CustomersTotal);
        var restored = await (await app.Admin.PostAsync(path + "/restore", null)).Content.ReadFromJsonAsync<CustomerDto>();
        Assert.Equal(c.Id, restored!.Id);
        Assert.True(restored.Version > c.Version);
        var sale = await app.Sale(c.Id);
        var m = (await (await app.Admin.PostAsJsonAsync(Members, sale)).Content.ReadFromJsonAsync<MembershipDto>())!;
        (await app.Admin.PostAsync($"{Members}/{m.Id}/cancel", null)).EnsureSuccessStatusCode();
        Assert.Equal(MembershipStatuses.Blocked, (await app.Admin.GetFromJsonAsync<MembershipDto>($"{Members}/{m.Id}"))!.Status);
        (await app.Admin.PostAsync($"{Members}/{m.Id}/restore", null)).EnsureSuccessStatusCode();
        Assert.Equal(m, await app.Admin.GetFromJsonAsync<MembershipDto>($"{Members}/{m.Id}"));
        Assert.Equal(m.Price, (await app.Admin.GetFromJsonAsync<SummaryReportDto>("/api/reports/summary"))!.RevenueTotal);
        await using (var source = Npgsql.NpgsqlDataSource.Create(app.Connection))
        {
            await using var freeze = source.CreateCommand("UPDATE memberships SET status='Frozen' WHERE id=$1");
            freeze.Parameters.AddWithValue(m.Id);
            await freeze.ExecuteNonQueryAsync();
        }
        (await app.Admin.PostAsync($"{Members}/{m.Id}/restore", null)).EnsureSuccessStatusCode();
        Assert.Equal(MembershipStatuses.Active, (await app.Admin.GetFromJsonAsync<MembershipDto>($"{Members}/{m.Id}"))!.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await app.Admin.DeleteAsync(path)).StatusCode);
    }

    [PostgresFact]
    public async Task Sale_ReplaysConcurrentRequestsAndKeepsTermsAndRevenueAfterCancellation()
    {
        await using var app = await PostgresTestHost.StartAsync();
        var c = await app.Customer();
        var sale = await app.Sale(c.Id);
        var responses = await Task.WhenAll(app.Admin.PostAsJsonAsync(Members, sale), app.Admin.PostAsJsonAsync(Members, sale));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        var membership = (await responses[0].Content.ReadFromJsonAsync<MembershipDto>())!;
        var same = await responses[1].Content.ReadFromJsonAsync<MembershipDto>();
        Assert.Equal(membership.Id, same!.Id);
        var url = responses.Single(r => r.StatusCode == HttpStatusCode.Created).Headers.Location!;
        Assert.Equal(membership, await app.Admin.GetFromJsonAsync<MembershipDto>(url));
        Assert.Equal(HttpStatusCode.Conflict, (await app.Admin.PostAsJsonAsync(Members, sale with { StartDate = ClubRules.Today })).StatusCode);

        (await app.Admin.PutAsJsonAsync($"/api/tariffs/{sale.TariffId}", new TariffRequest("Новый тариф", 20, 4200, true, (await app.Admin.GetFromJsonAsync<TariffDto>($"/api/tariffs/{sale.TariffId}"))!.Version))).EnsureSuccessStatusCode();
        Assert.Equal(3500m, (await app.Admin.GetFromJsonAsync<MembershipDto>(url))!.Price);
        var stale = await app.Admin.PostAsJsonAsync(Members, sale with { RequestId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var newer = await app.Admin.PostAsJsonAsync(Members, sale with { RequestId = Guid.NewGuid(), ExpectedPrice = 4200m, ExpectedDays = 20, ExpectedName = "Новый тариф" });
        newer.EnsureSuccessStatusCode();
        Assert.Equal(4200m, (await newer.Content.ReadFromJsonAsync<MembershipDto>())!.Price);
        (await app.Admin.PostAsync($"{Members}/{membership.Id}/cancel", null)).EnsureSuccessStatusCode();
        var reportPath = FormattableString.Invariant($"/api/reports/period?from={ClubRules.Today:yyyy-MM-dd}&to={ClubRules.Today:yyyy-MM-dd}");
        var report = await app.Admin.GetFromJsonAsync<PeriodReportDto>(reportPath);
        Assert.Equal(2, report!.MembershipsSold); Assert.Equal(7700m, report.NetRevenue);
        var refund = new RefundRequest(Guid.NewGuid(), 600m, "Частичный возврат");
        var refunds = $"{Members}/{membership.Id}/refunds";
        (await app.Admin.PostAsJsonAsync(refunds, refund)).EnsureSuccessStatusCode();
        (await app.Admin.PostAsJsonAsync(refunds, refund)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await app.Admin.PostAsJsonAsync(refunds, refund with { RequestId = Guid.NewGuid(), Amount = 3000 })).StatusCode);
        report = await app.Admin.GetFromJsonAsync<PeriodReportDto>(reportPath);
        Assert.Equal(600m, report!.Refunds); Assert.Equal(7100m, report.NetRevenue);
        Assert.Equal(7100m, (await app.Admin.GetFromJsonAsync<SummaryReportDto>("/api/reports/summary"))!.RevenueTotal);
    }

    [PostgresFact]
    public async Task Visit_ValidatesAndSupportsAtomicCorrectionCancellationAndReregistration()
    {
        await using var app = await PostgresTestHost.StartAsync();
        var c = await app.Customer();
        var sale = await app.Sale(c.Id);
        var member = (await (await app.Admin.PostAsJsonAsync(Members, sale)).Content.ReadFromJsonAsync<MembershipDto>())!;
        var input = new RegisterVisitRequest(c.Id, member.Id, ClubRules.Today.AddDays(-1));
        Assert.Equal(HttpStatusCode.BadRequest, (await app.Admin.PostAsJsonAsync(Visits, input with { VisitDate = ClubRules.Today.AddDays(1) })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Admin.PostAsJsonAsync(Visits, input with { MembershipId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.Admin.PostAsJsonAsync(Visits, input with { CustomerId = Guid.Empty })).StatusCode);
        var first = await app.Admin.PostAsJsonAsync(Visits, input);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var path = first.Headers.Location!.ToString();
        Assert.Equal(input.VisitDate, (await app.Admin.GetFromJsonAsync<VisitDto>(path))!.VisitDate);
        var duplicate = await app.Admin.PostAsJsonAsync(Visits, input);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        (await app.Admin.PostAsJsonAsync(Visits, input with { VisitDate = ClubRules.Today })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await app.Admin.PutAsJsonAsync(path, input with { VisitDate = ClubRules.Today, Version = 1 })).StatusCode);
        Assert.Equal(input.VisitDate, (await app.Admin.GetFromJsonAsync<VisitDto>(path))!.VisitDate);
        (await app.Admin.PutAsJsonAsync(path, input with { VisitDate = ClubRules.Today.AddDays(-2), Version = 1 })).EnsureSuccessStatusCode();
        (await app.Admin.PostAsync(path + "/cancel", null)).EnsureSuccessStatusCode();
        Assert.Equal(VisitStatuses.Cancelled, (await app.Admin.GetFromJsonAsync<VisitDto>(path))!.Status);
        (await app.Admin.PostAsJsonAsync(Visits, input with { VisitDate = ClubRules.Today.AddDays(-2), Version = 1 })).EnsureSuccessStatusCode();
        Assert.Equal(2, (await app.Admin.GetFromJsonAsync<SummaryReportDto>("/api/reports/summary"))!.VisitsTotal);
        (await app.Admin.PutAsJsonAsync($"{Customers}/{c.Id}/status", new CustomerStatusRequest(true))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await app.Admin.PostAsJsonAsync(Members, sale with { RequestId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await app.Admin.PostAsJsonAsync(Visits, input)).StatusCode);
        (await app.Admin.PutAsJsonAsync($"{Customers}/{c.Id}/status", new CustomerStatusRequest(false))).EnsureSuccessStatusCode();
        (await app.Admin.PostAsJsonAsync(Visits, input)).EnsureSuccessStatusCode();
    }

    [PostgresFact]
    public async Task Reception_UsesOwnAccountAndAuditKeepsOldAndNewValues()
    {
        await using var app = await PostgresTestHost.StartAsync();
        using var reception = app.Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await reception.GetAsync(Customers)).StatusCode);
        var password = Guid.NewGuid().ToString("N");
        var request = new StaffRequest("desk", StaffRoles.Reception, true, password);
        var employee = await (await app.Admin.PostAsJsonAsync("/api/employees", request)).Content.ReadFromJsonAsync<StaffDto>();
        (await reception.PostAsJsonAsync("/api/auth/login", new LoginRequest("desk", password))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await reception.GetAsync("/api/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reception.PostAsJsonAsync("/api/tariffs", new TariffRequest("Тест", 30, 10, true))).StatusCode);
        Assert.Null((await reception.GetFromJsonAsync<SummaryReportDto>("/api/reports/summary"))!.RevenueTotal);
        var c = await app.Customer();
        Assert.Equal(c, Assert.Single((await reception.GetFromJsonAsync<List<CustomerDto>>(Customers))!));
        (await reception.PutAsJsonAsync($"{Customers}/{c.Id}", new CreateCustomerRequest(c.FullName, "70001112233", c.BirthDate, Version: c.Version))).EnsureSuccessStatusCode();
        Assert.Equal("70001112233", (await app.Admin.GetFromJsonAsync<CustomerDto>($"{Customers}/{c.Id}"))!.Phone);
        using var reopened = app.Client();
        (await reopened.PostAsJsonAsync("/api/auth/login", new LoginRequest("desk", password))).EnsureSuccessStatusCode();
        Assert.Equal(c.Id, Assert.Single((await reopened.GetFromJsonAsync<List<CustomerDto>>(Customers))!).Id);
        var events = await app.Admin.GetFromJsonAsync<List<AuditEventDto>>("/api/audit");
        var changed = Assert.Single(events!, e => e.EntityId == c.Id && e.Action == "UPDATE");
        Assert.Equal("desk", changed.Employee); Assert.Contains(c.Phone, changed.Before); Assert.Contains("70001112233", changed.After);
        Assert.DoesNotContain(events!, e => (e.After ?? "").Contains("password_hash") || (e.After ?? "").Contains(password));
        (await app.Admin.PutAsJsonAsync($"/api/employees/{employee!.Id}", request with { Password = null, Version = employee!.Version })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await reception.GetAsync(Customers)).StatusCode);
        var newPassword = Guid.NewGuid().ToString("N");
        (await app.Admin.PutAsJsonAsync($"/api/employees/{employee.Id}", request with { Password = newPassword, Version = employee!.Version })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await reception.GetAsync(Customers)).StatusCode);
        var passwordEvents = await app.Admin.GetFromJsonAsync<List<AuditEventDto>>("/api/audit");
        Assert.Single(passwordEvents!, e => e.EntityId == employee.Id && e.Action == "PASSWORD_CHANGE");
        Assert.DoesNotContain(passwordEvents!, e => (e.After ?? "").Contains(newPassword));
        (await reception.PostAsJsonAsync("/api/auth/login", new LoginRequest("desk", newPassword))).EnsureSuccessStatusCode();
        (await app.Admin.PutAsJsonAsync($"/api/employees/{employee.Id}", request with { Enabled = false, Password = null, Version = (await app.Admin.GetFromJsonAsync<StaffDto>($"/api/employees/{employee.Id}"))!.Version })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await reception.GetAsync(Customers)).StatusCode);
        var admin = await app.Admin.GetFromJsonAsync<StaffDto>("/api/auth/me");
        Assert.Equal(HttpStatusCode.Conflict, (await app.Admin.PutAsJsonAsync($"/api/employees/{admin!.Id}",
            new StaffRequest("admin", StaffRoles.Reception, true, null, admin.Version))).StatusCode);
    }
    [PostgresFact]
    public async Task CustomerReplay_VersionAndChronology_AreEnforced()
    {
        await using var app = await PostgresTestHost.StartAsync();
        var input = new CreateCustomerRequest("Клиент", "+79001234567", new DateTime(2010, 6, 1), Guid.NewGuid());
        var responses = await Task.WhenAll(app.Admin.PostAsJsonAsync(Customers, input), app.Admin.PostAsJsonAsync(Customers, input));
        foreach (var response in responses) response.EnsureSuccessStatusCode();
        var c = (await responses[0].Content.ReadFromJsonAsync<CustomerDto>())!;
        Assert.Equal(c.Id, (await responses[1].Content.ReadFromJsonAsync<CustomerDto>())!.Id);
        Assert.Single((await app.Admin.GetFromJsonAsync<List<CustomerDto>>(Customers))!);
        var other = await app.Admin.PostAsJsonAsync(Customers, input with { RequestId = Guid.NewGuid(), FullName = "Другой клиент" });
        other.EnsureSuccessStatusCode();
        var path = $"{Customers}/{c.Id}";
        (await app.Admin.PutAsJsonAsync(path, input with { Phone = "+79001234568", Version = c.Version })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await app.Admin.PutAsJsonAsync(path, input with { FullName = "Старая форма", Version = c.Version })).StatusCode);
        var updated = (await app.Admin.GetFromJsonAsync<CustomerDto>(path))!;
        Assert.Equal("+79001234568", updated.Phone);
        var sale = await app.Sale(c.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.Admin.PostAsJsonAsync(Members, sale with { StartDate = new DateTime(2010, 4, 1) })).StatusCode);
        var result = await app.Admin.PostAsJsonAsync(Members, sale);
        result.EnsureSuccessStatusCode();
        var member = (await result.Content.ReadFromJsonAsync<MembershipDto>())!;
        Assert.Equal(29, (member.EndDate - member.StartDate).Days);
        Assert.Equal(HttpStatusCode.Conflict, (await app.Admin.PutAsJsonAsync(path, input with { BirthDate = ClubRules.Today, Version = updated.Version })).StatusCode);
    }
    [PostgresFact]
    public async Task InitialAdminSetup_RequiresSecretAndWorksOnlyOnce()
    {
        await using var app = await PostgresTestHost.StartAsync(setup: true);
        using var client = app.Client();
        var token = app.TemporaryPassword;
        const string status = "/api/auth/setup/status";
        const string setup = "/api/auth/setup";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(status, new AdminSetupStatusRequest("wrong"))).StatusCode);
        var pending = await client.PostAsJsonAsync(status, new AdminSetupStatusRequest(token));
        Assert.Equal("admin", (await pending.Content.ReadFromJsonAsync<AdminSetupStatus>())!.Login);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(setup, new AdminSetupRequest(token, "short"))).StatusCode);
        var password = Guid.NewGuid().ToString("N");
        var other = Guid.NewGuid().ToString("N");
        var attempts = await Task.WhenAll(client.PostAsJsonAsync(setup, new AdminSetupRequest(token, password)),
            client.PostAsJsonAsync(setup, new AdminSetupRequest(token, other)));
        Assert.Single(attempts.Where(x => x.StatusCode == HttpStatusCode.OK));
        Assert.Single(attempts.Where(x => x.StatusCode == HttpStatusCode.Conflict));
        var chosen = attempts[0].IsSuccessStatusCode ? password : other;
        var completed = await client.PostAsJsonAsync(status, new AdminSetupStatusRequest(token));
        Assert.Null((await completed.Content.ReadFromJsonAsync<AdminSetupStatus>())!.Login);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", token))).StatusCode);
        (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", chosen))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Admin.GetAsync("/api/auth/me")).StatusCode);
    }

    [PostgresFact]
    public async Task InitialAdminSetup_DoesNotResetAnExistingCustomPassword()
    {
        await using var app = await PostgresTestHost.StartAsync(setup: true);
        var staff = (await app.Admin.GetFromJsonAsync<StaffDto>("/api/auth/me"))!;
        var custom = Guid.NewGuid().ToString("N");
        (await app.Admin.PutAsJsonAsync($"/api/employees/{staff.Id}", new StaffRequest(staff.Login, staff.Role, true, custom, staff.Version))).EnsureSuccessStatusCode();
        using var client = app.Client();
        var token = app.TemporaryPassword;
        var status = await client.PostAsJsonAsync("/api/auth/setup/status", new AdminSetupStatusRequest(token));
        Assert.Null((await status.Content.ReadFromJsonAsync<AdminSetupStatus>())!.Login);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/auth/setup", new AdminSetupRequest(token, Guid.NewGuid().ToString("N")))).StatusCode);
        (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", custom))).EnsureSuccessStatusCode();
    }

    [PostgresFact]
    public async Task FullRefund_CancelsMembershipAndPreventsRestoration()
    {
        await using var app = await PostgresTestHost.StartAsync();
        var c = await app.Customer();
        var sale = await app.Sale(c.Id);
        var response = await app.Admin.PostAsJsonAsync(Members, sale);
        response.EnsureSuccessStatusCode();
        var m = (await response.Content.ReadFromJsonAsync<MembershipDto>())!;
        var path = $"{Members}/{m.Id}";
        var refund = new RefundRequest(Guid.NewGuid(), m.Price, "Полный возврат");
        (await app.Admin.PostAsJsonAsync(path + "/refunds", refund)).EnsureSuccessStatusCode();
        (await app.Admin.PostAsJsonAsync(path + "/refunds", refund)).EnsureSuccessStatusCode();
        Assert.Equal(MembershipStatuses.Blocked, (await app.Admin.GetFromJsonAsync<MembershipDto>(path))!.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await app.Admin.PostAsync(path + "/restore", null)).StatusCode);
        Assert.Equal(0m, (await app.Admin.GetFromJsonAsync<SummaryReportDto>("/api/reports/summary"))!.RevenueTotal);
        (await app.Admin.DeleteAsync($"{Customers}/{c.Id}")).EnsureSuccessStatusCode();
        Assert.NotNull(await app.Admin.GetFromJsonAsync<MembershipDto>(path));
    }

    [PostgresFact]
    public async Task StaleTariffEmployeeAndVisitEdits_AreRejected()
    {
        await using var app = await PostgresTestHost.StartAsync();
        var c = await app.Customer();
        var sale = await app.Sale(c.Id);
        var path = $"/api/tariffs/{sale.TariffId}";
        var tariff = (await app.Admin.GetFromJsonAsync<TariffDto>(path))!;
        var update = new TariffRequest(tariff.Name, tariff.DurationDays, tariff.Price + 100, true, tariff.Version);
        (await app.Admin.PutAsJsonAsync(path, update)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await app.Admin.PutAsJsonAsync(path, update with { Name = "Старая форма" })).StatusCode);
        var employeeResponse = await app.Admin.PostAsJsonAsync("/api/employees", new StaffRequest("other", StaffRoles.Reception, true, Guid.NewGuid().ToString("N")));
        employeeResponse.EnsureSuccessStatusCode();
        var employee = (await employeeResponse.Content.ReadFromJsonAsync<StaffDto>())!;
        var staffPath = $"/api/employees/{employee.Id}";
        var staffEdit = new StaffRequest(employee.Login, employee.Role, false, null, employee.Version);
        (await app.Admin.PutAsJsonAsync(staffPath, staffEdit)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await app.Admin.PutAsJsonAsync(staffPath, staffEdit with { Enabled = true })).StatusCode);
        var freshSale = await app.Sale(c.Id);
        var sold = await app.Admin.PostAsJsonAsync(Members, freshSale);
        sold.EnsureSuccessStatusCode();
        var m = (await sold.Content.ReadFromJsonAsync<MembershipDto>())!;
        var request = new RegisterVisitRequest(c.Id, m.Id, ClubRules.Today.AddDays(-1));
        var marked = await app.Admin.PostAsJsonAsync(Visits, request);
        marked.EnsureSuccessStatusCode();
        var visit = (await marked.Content.ReadFromJsonAsync<VisitDto>())!;
        var visitPath = $"{Visits}/{visit.Id}";
        (await app.Admin.PutAsJsonAsync(visitPath, request with { VisitDate = ClubRules.Today, Version = visit.Version })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await app.Admin.PutAsJsonAsync(visitPath, request with { Version = visit.Version })).StatusCode);
    }
}
