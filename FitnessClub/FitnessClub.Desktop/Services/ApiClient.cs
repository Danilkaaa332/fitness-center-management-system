using System.Net.Http;
using System.Net.Http.Json;
using FitnessClub.Contracts;

namespace FitnessClub.Desktop.Services;

public class ApiException(string message) : Exception(message);

public class ApiClient
{
    private record ErrorBody(string Code, string Message);

    private readonly HttpClient _http;

    public ApiClient()
    {
        var url = Environment.GetEnvironmentVariable("FITNESS_API_URL") ?? "http://localhost:5080";
        _http = new HttpClient { BaseAddress = new Uri(url), Timeout = TimeSpan.FromSeconds(10) };
    }

    public Task<List<CustomerDto>> GetCustomersAsync(string? query = null) =>
        GetAsync<List<CustomerDto>>($"api/customers?q={Uri.EscapeDataString(query ?? string.Empty)}");

    public Task<CustomerDto> CreateCustomerAsync(CreateCustomerRequest r) => SendAsync<CustomerDto>(HttpMethod.Post, "api/customers", r);

    public Task<CustomerDto> UpdateCustomerAsync(Guid id, CreateCustomerRequest r) => SendAsync<CustomerDto>(HttpMethod.Put, $"api/customers/{id}", r);

    public Task DeleteCustomerAsync(Guid id) => SendAsync<object>(HttpMethod.Delete, $"api/customers/{id}", null);

    public Task<List<MembershipDto>> GetMembershipsAsync() => GetAsync<List<MembershipDto>>("api/memberships");

    public Task<MembershipDto> CreateMembershipAsync(CreateMembershipRequest r) => SendAsync<MembershipDto>(HttpMethod.Post, "api/memberships", r);

    public Task CancelMembershipAsync(Guid id) => SendAsync<object>(HttpMethod.Post, $"api/memberships/{id}/cancel", null);

    public Task<List<VisitDto>> GetVisitsAsync() => GetAsync<List<VisitDto>>("api/visits");

    public Task<VisitDto> RegisterVisitAsync(RegisterVisitRequest r) => SendAsync<VisitDto>(HttpMethod.Post, "api/visits", r);

    public Task<SummaryReportDto> GetSummaryAsync() => GetAsync<SummaryReportDto>("api/reports/summary");

    private async Task<T> GetAsync<T>(string url) => await SendAsync<T>(HttpMethod.Get, url, null);

    private async Task<T> SendAsync<T>(HttpMethod method, string url, object? body)
    {
        try
        {
            using var request = new HttpRequestMessage(method, url);
            if (body is not null) request.Content = JsonContent.Create(body);
            using var response = await _http.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var error = await TryReadErrorAsync(response);
                throw new ApiException(error ?? $"Сервер вернул код {(int)response.StatusCode}.");
            }

            if (typeof(T) == typeof(object) || response.Content.Headers.ContentLength == 0)
                return default!;
            return (await response.Content.ReadFromJsonAsync<T>())!;
        }
        catch (HttpRequestException)
        {
            throw new ApiException($"Не удалось подключиться к серверу ({_http.BaseAddress}). Запустите FitnessClub.Api.");
        }
        catch (TaskCanceledException)
        {
            throw new ApiException("Сервер не ответил вовремя.");
        }
    }

    private static async Task<string?> TryReadErrorAsync(HttpResponseMessage response)
    {
        try { return (await response.Content.ReadFromJsonAsync<ErrorBody>())?.Message; }
        catch { return null; }
    }
}
