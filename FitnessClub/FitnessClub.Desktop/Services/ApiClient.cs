using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using FitnessClub.Contracts;

namespace FitnessClub.Desktop.Services;

public class ApiException(string message, HttpStatusCode? statusCode = null) : Exception(message)
{
    public HttpStatusCode? StatusCode { get; } = statusCode;
}

public sealed class ApiClient : IDisposable
{
    private record ErrorBody(string Code, string Message);
    private readonly HttpClient _http;
    public Uri Address => _http.BaseAddress!;
    public StaffDto? Staff { get; private set; }
    public bool IsAdmin => Staff?.Role == StaffRoles.Admin;
    public event Action? SessionExpired;

    public ApiClient()
    {
        var connection = ServerConnection.Load();
        _http = new HttpClient(connection.CreateHandler())
        { BaseAddress = connection.Address, Timeout = TimeSpan.FromSeconds(10) };
    }

    public Task<AdminSetupStatus> GetAdminSetupAsync(string token) =>
        Send<AdminSetupStatus>(HttpMethod.Post, "api/auth/setup/status", new AdminSetupStatusRequest(token));
    public Task<AdminSetupStatus> CompleteAdminSetupAsync(string token, string password) =>
        Send<AdminSetupStatus>(HttpMethod.Post, "api/auth/setup", new AdminSetupRequest(token, password));

    public async Task<StaffDto> LoginAsync(string login, string password)
    {
        var staff = await Send<StaffDto>(HttpMethod.Post, "api/auth/login", new LoginRequest(login, password));
        if (staff.DatabaseId == Guid.Empty) throw new ApiException("Версия сервера устарела. Обновите клиент и сервер вместе.");
        return Staff = staff;
    }
    public Task LogoutAsync() => Send<object>(HttpMethod.Post, "api/auth/logout");
    public Task<List<CustomerDto>> GetCustomersAsync(string? query = null) => Get<List<CustomerDto>>($"api/customers?q={Uri.EscapeDataString(query ?? "")}");
    public Task<List<CustomerDto>> GetArchivedAsync(string query) => Get<List<CustomerDto>>($"api/customers/archived?q={Uri.EscapeDataString(query)}");
    public Task<CustomerDto> RestoreCustomerAsync(Guid id) => Send<CustomerDto>(HttpMethod.Post, $"api/customers/{id}/restore");
    public Task<MembershipDto> RestoreMembershipAsync(Guid id) => Send<MembershipDto>(HttpMethod.Post, $"api/memberships/{id}/restore");
    public Task<CustomerDto> CreateCustomerAsync(CreateCustomerRequest r) => Send<CustomerDto>(HttpMethod.Post, "api/customers", r);
    public Task<CustomerDto> UpdateCustomerAsync(Guid id, CreateCustomerRequest r) => Send<CustomerDto>(HttpMethod.Put, $"api/customers/{id}", r);
    public Task DeleteCustomerAsync(Guid id) => Send<object>(HttpMethod.Delete, $"api/customers/{id}");
    public Task<CustomerDto> SetBlocked(Guid id, bool blocked) => Send<CustomerDto>(HttpMethod.Put, $"api/customers/{id}/status", new CustomerStatusRequest(blocked));
    public Task<List<MembershipDto>> GetMembershipsAsync() => Get<List<MembershipDto>>("api/memberships");
    public Task<MembershipDto> CreateMembershipAsync(SellMembershipRequest r) => Send<MembershipDto>(HttpMethod.Post, "api/memberships", r);
    public Task CancelMembershipAsync(Guid id) => Send<object>(HttpMethod.Post, $"api/memberships/{id}/cancel");
    public Task RefundAsync(Guid id, RefundRequest r) => Send<object>(HttpMethod.Post, $"api/memberships/{id}/refunds", r);
    public Task<List<VisitDto>> GetVisitsAsync() => Get<List<VisitDto>>("api/visits");
    public Task<VisitDto> RegisterVisitAsync(RegisterVisitRequest r) => Send<VisitDto>(HttpMethod.Post, "api/visits", r);
    public Task<VisitDto> EditVisitAsync(Guid id, RegisterVisitRequest r) => Send<VisitDto>(HttpMethod.Put, $"api/visits/{id}", r);
    public Task CancelVisitAsync(Guid id, long version) => Send<object>(HttpMethod.Post, $"api/visits/{id}/cancel?version={version}");
    public Task<List<WorkoutDto>> GetWorkoutsAsync(Guid? customerId = null) => Get<List<WorkoutDto>>(
        customerId.HasValue ? $"api/workouts?customerId={customerId}" : "api/workouts");
    public Task<WorkoutDto> CreateWorkoutAsync(WorkoutRequest r) => Send<WorkoutDto>(HttpMethod.Post, "api/workouts", r);
    public Task<WorkoutDto> UpdateWorkoutAsync(Guid id, WorkoutRequest r) => Send<WorkoutDto>(HttpMethod.Put, $"api/workouts/{id}", r);
    public Task CancelWorkoutAsync(Guid id, long version) => Send<object>(HttpMethod.Post, $"api/workouts/{id}/cancel?version={version}");
    public Task CompleteWorkoutAsync(Guid id, long version) => Send<object>(HttpMethod.Post, $"api/workouts/{id}/complete?version={version}");
    public Task<SummaryReportDto> GetSummaryAsync() => Get<SummaryReportDto>("api/reports/summary");
    public Task<PeriodReportDto> PeriodAsync(DateTime from, DateTime to) => Get<PeriodReportDto>(
        FormattableString.Invariant($"api/reports/period?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}"));
    public Task<List<TariffDto>> TariffsAsync() => Get<List<TariffDto>>("api/tariffs");
    public Task<TariffDto> SaveTariffAsync(Guid? id, TariffRequest r) => id.HasValue
        ? Send<TariffDto>(HttpMethod.Put, $"api/tariffs/{id}", r) : Send<TariffDto>(HttpMethod.Post, "api/tariffs", r);
    public Task<List<StaffDto>> EmployeesAsync() => Get<List<StaffDto>>("api/employees");
    public Task<StaffDto> SaveStaffAsync(Guid? id, StaffRequest r) => id.HasValue
        ? Send<StaffDto>(HttpMethod.Put, $"api/employees/{id}", r) : Send<StaffDto>(HttpMethod.Post, "api/employees", r);
    public Task<List<AuditEventDto>> AuditAsync(long? before = null) => Get<List<AuditEventDto>>(
        before.HasValue ? $"api/audit?before={before}&limit=50" : "api/audit?limit=50");

    private Task<T> Get<T>(string url) => Send<T>(HttpMethod.Get, url);
    private async Task<T> Send<T>(HttpMethod method, string url, object? body = null)
    {
        try
        {
            using var request = new HttpRequestMessage(method, url);
            if (body != null) request.Content = JsonContent.Create(body);
            using var response = await _http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode == HttpStatusCode.Unauthorized && Staff != null && url != "api/auth/login")
                {
                    Staff = null;
                    SessionExpired?.Invoke();
                }
                ErrorBody? error = null;
                try { error = await response.Content.ReadFromJsonAsync<ErrorBody>(); }
                catch (System.Text.Json.JsonException) { }
                throw new ApiException(error?.Message ?? $"Сервер вернул код {(int)response.StatusCode}.", response.StatusCode);
            }
            if (typeof(T) == typeof(object)) return default!;
            return (await response.Content.ReadFromJsonAsync<T>()) ?? throw new ApiException("Сервер отправил пустой ответ.");
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.SecureConnectionError)
        { throw new ApiException("Не удалось подтвердить сертификат общего сервера. Получите актуальный файл подключения у администратора."); }
        catch (HttpRequestException) { throw new ApiException($"Не удалось подключиться к {Address}. Проверьте, включён ли сервер и доступна ли сеть клуба."); }
        catch (TaskCanceledException) { throw new ApiException("Сервер не ответил вовремя. Проверьте соединение и повторите операцию."); }
    }
    public void Dispose() => _http.Dispose();
}
