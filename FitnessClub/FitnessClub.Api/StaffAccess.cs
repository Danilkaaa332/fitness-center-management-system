using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using FitnessClub.Contracts;
using FitnessClub.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;

namespace FitnessClub.Api;

internal static class StaffAccess
{
    private const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;
    private static readonly PasswordHasher<string> Hasher = new();

    public static void Configure(IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddAuthentication(Scheme).AddCookie(options =>
        {
            options.Cookie.Name = "FitnessClub.Session";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = false;
            options.Events.OnRedirectToLogin = ctx => Deny(ctx.HttpContext, 401, "Войдите в систему.");
            options.Events.OnRedirectToAccessDenied = ctx => Deny(ctx.HttpContext, 403, "Недостаточно прав.");
            options.Events.OnValidatePrincipal = ctx =>
            {
                var db = ctx.HttpContext.RequestServices.GetRequiredService<PostgresFitnessRepository>();
                var account = Guid.TryParse(ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? db.GetAccount(id) : null;
                if (account is null || !account.Staff.Enabled || account.Staff.PasswordRequired ||
                    ctx.Principal?.FindFirstValue("version") != account.Version.ToString(CultureInfo.InvariantCulture))
                    ctx.RejectPrincipal();
                return Task.CompletedTask;
            };
        });
        services.AddAuthorizationBuilder().AddPolicy("Management", p => p.RequireRole(StaffRoles.Admin));
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
                ctx.Connection.RemoteIpAddress?.ToString() ?? "local",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });
    }

    private static Task Deny(HttpContext context, int status, string message)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new ErrorDto(status == 401 ? "LOGIN_REQUIRED" : "FORBIDDEN", message));
    }

    public static StaffDto? Current(ClaimsPrincipal? user) =>
        user?.Identity?.IsAuthenticated == true && Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? new StaffDto(id, user.Identity.Name!, user.FindFirstValue(ClaimTypes.Role)!, true) : null;

    public static string PasswordHash(string? password)
    {
        if (password is null || password.Length is < 12 or > 256 || string.IsNullOrWhiteSpace(password))
            throw new ArgumentException("Пароль должен содержать от 12 до 256 символов.");
        return Hasher.HashPassword("", password);
    }

    private static bool ValidSetupToken(string? configured, string? supplied) =>
        !string.IsNullOrEmpty(configured) && !string.IsNullOrEmpty(supplied) && supplied.Length <= 256 &&
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(configured), Encoding.UTF8.GetBytes(supplied));

    private static bool MatchesTemporaryPassword(string hash, string token) => !string.IsNullOrEmpty(hash) &&
        Hasher.VerifyHashedPassword("", hash, token) != PasswordVerificationResult.Failed;

    public static void Map(WebApplication app, RouteGroupBuilder api, string? setupToken = null)
    {
        if (!string.IsNullOrEmpty(setupToken))
        {
            app.MapPost("/api/auth/setup/status", IResult (AdminSetupStatusRequest r, PostgresFitnessRepository db) =>
            {
                if (!ValidSetupToken(setupToken, r.Token)) return Results.Unauthorized();
                return Results.Ok(new AdminSetupStatus(db.GetPendingAdmin(hash => MatchesTemporaryPassword(hash, setupToken))));
            }).RequireRateLimiting("login");
            app.MapPost("/api/auth/setup", IResult (AdminSetupRequest r, PostgresFitnessRepository db) =>
            {
                if (!ValidSetupToken(setupToken, r.Token)) return Results.Unauthorized();
                if (r.Password == setupToken) throw new ArgumentException("Придумайте новый пароль, отличный от временного.");
                var hash = PasswordHash(r.Password);
                return Results.Ok(new AdminSetupStatus(db.CompleteAdminSetup(old => MatchesTemporaryPassword(old, setupToken), hash)));
            }).RequireRateLimiting("login");
        }
        app.MapPost("/api/auth/login", async (HttpContext http, LoginRequest r, PostgresFitnessRepository db) =>
        {
            var account = string.IsNullOrWhiteSpace(r.Login) ? null : db.GetAccount(r.Login.Trim());
            if (account is null || !account.Staff.Enabled || string.IsNullOrEmpty(account.PasswordHash) || string.IsNullOrEmpty(r.Password) || r.Password.Length > 256 ||
                Hasher.VerifyHashedPassword("", account.PasswordHash, r.Password) == PasswordVerificationResult.Failed)
                return Results.Json(new ErrorDto("LOGIN_FAILED", "Неверный логин или пароль."), statusCode: 401);
            var user = account.Staff with { DatabaseId = db.DatabaseId() };
            var claims = new[] { new Claim(ClaimTypes.NameIdentifier,user.Id.ToString()),new Claim(ClaimTypes.Name,user.Login),
                new Claim(ClaimTypes.Role,user.Role),new Claim("version",account.Version.ToString(CultureInfo.InvariantCulture)) };
            await http.SignInAsync(Scheme, new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme)));
            return Results.Ok(user);
        }).AllowAnonymous().RequireRateLimiting("login");
        api.MapPost("/auth/logout", async (HttpContext http) => { await http.SignOutAsync(Scheme); return Results.NoContent(); });
        api.MapGet("/auth/me", (HttpContext http, PostgresFitnessRepository db) =>
            Current(http.User) is { } current && db.GetAccount(current.Id) is { } account
                ? Results.Ok(account.Staff with { DatabaseId = db.DatabaseId() }) : Results.Unauthorized());

        var staff = api.MapGroup("/employees").RequireAuthorization("Management");
        staff.MapGet("/", (PostgresFitnessRepository db) => db.GetEmployees());
        staff.MapGet("/{id:guid}", (Guid id, PostgresFitnessRepository db) => db.GetAccount(id)?.Staff is { } s ? Results.Ok(s) : Results.NotFound());
        staff.MapPost("/", (StaffRequest r, PostgresFitnessRepository db) =>
        {
            var employee = db.SaveEmployee(null, r, PasswordHash(r.Password));
            return Results.Created($"/api/employees/{employee.Id}", employee);
        });
        staff.MapPut("/{id:guid}", (Guid id, StaffRequest r, PostgresFitnessRepository db) =>
            db.SaveEmployee(id, r, string.IsNullOrEmpty(r.Password) ? null : PasswordHash(r.Password)));
        api.MapGet("/audit", (PostgresFitnessRepository db, long? before, int? limit) => db.Audit(before, limit ?? 50))
            .RequireAuthorization("Management");
    }
}
