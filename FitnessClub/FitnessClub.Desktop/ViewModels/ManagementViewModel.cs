using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using FitnessClub.Contracts;
using FitnessClub.Desktop.Services;

namespace FitnessClub.Desktop.ViewModels;

public class ManagementViewModel : PageViewModel
{
    private TariffDto? _tariff;
    private StaffDto? _employee;
    private AuditEventDto? _audit;
    private string _name = "", _days = "30", _price = "", _login = "", _role = StaffRoles.Reception;
    private bool _active = true, _enabled = true, _more;

    public ManagementViewModel(ApiClient api) : base(api)
    {
        NewTariffCommand = new AsyncCommand(() => { Tariff = null; FillTariff(null); return Task.CompletedTask; });
        SaveTariffCommand = new AsyncCommand(SaveTariffAsync);
        MoreCommand = new AsyncCommand(() => RunAsync(() => LoadAuditAsync(false)), () => _more);
        ReloadAuditCommand = new AsyncCommand(() => RunAsync(() => LoadAuditAsync(true)));
    }
    public ObservableCollection<TariffDto> Tariffs { get; } = new();
    public ObservableCollection<StaffDto> Employees { get; } = new();
    public ObservableCollection<AuditEventDto> Events { get; } = new();
    public TariffDto? Tariff { get => _tariff; set { if (Set(ref _tariff, value)) FillTariff(value); } }
    public StaffDto? Employee { get => _employee; set { if (Set(ref _employee, value)) FillEmployee(value); } }
    public AuditEventDto? Audit
    {
        get => _audit;
        set
        {
            if (!Set(ref _audit, value)) return;
            Raise(nameof(AuditBeforeText));
            Raise(nameof(AuditAfterText));
            Raise(nameof(AuditBeforeIds));
            Raise(nameof(AuditAfterIds));
        }
    }
    public string AuditBeforeText => FormatAudit(Audit?.Before);
    public string AuditAfterText => FormatAudit(Audit?.After);
    public string AuditBeforeIds => FormatAudit(Audit?.Before, identifiers: true);
    public string AuditAfterIds => FormatAudit(Audit?.After, identifiers: true);

    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
    private static readonly (string Key, string Label)[] AuditFields =
    {
        ("full_name", "ФИО"), ("phone", "Телефон"), ("birth_date", "Дата рождения"),
        ("login", "Логин"), ("role", "Роль"), ("enabled", "Доступ разрешён"),
        ("name", "Название"), ("type", "Тип абонемента"), ("duration_days", "Срок, дней"),
        ("start_date", "Дата начала"), ("end_date", "Дата окончания"),
        ("price", "Цена"), ("status", "Статус"), ("previous_status", "Предыдущий статус"),
        ("sold_at", "Дата продажи"), ("active", "Доступен для продажи"),
        ("archived_at", "Дата отправки в архив"), ("visit_date", "Дата посещения"),
        ("amount", "Сумма возврата"), ("reason", "Причина возврата"), ("returned_at", "Дата возврата")
    };
    private static readonly (string Key, string Label)[] AuditIdentifiers =
    {
        ("id", "Идентификатор записи"), ("customer_id", "Идентификатор клиента"),
        ("membership_id", "Идентификатор абонемента"), ("tariff_id", "Идентификатор тарифа")
    };

    private string FormatAudit(string? json, bool identifiers = false)
    {
        if (Audit is null) return "Выберите действие в журнале.";
        if (string.IsNullOrWhiteSpace(json)) return "Записи нет.";
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Null) return "Записи нет.";
            if (root.ValueKind != JsonValueKind.Object) return "Не удалось прочитать данные записи.";
            var lines = new List<string>();
            foreach (var (key, label) in identifiers ? AuditIdentifiers : AuditFields)
            {
                if (root.TryGetProperty(key, out var value))
                    lines.Add($"{label}: {FormatAuditValue(key, value)}");
            }
            if (!identifiers)
            {
                foreach (var property in root.EnumerateObject())
                {
                    if (AuditFields.Any(f => f.Key == property.Name) ||
                        AuditIdentifiers.Any(f => f.Key == property.Name) ||
                        property.Name is "password_hash" or "password" or "session_version" or "request_id" or "version") continue;
                    lines.Add($"{property.Name}: {FormatAuditValue(property.Name, property.Value)}");
                }
            }
            return lines.Count == 0 ? "Нет данных." : string.Join(Environment.NewLine, lines);
        }
        catch (JsonException)
        {
            return "Не удалось прочитать данные записи.";
        }
    }

    private string FormatAuditValue(string key, JsonElement value)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return "Не указано";
        if (value.ValueKind == JsonValueKind.True) return "Да";
        if (value.ValueKind == JsonValueKind.False) return "Нет";
        if ((key is "price" or "amount") && value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var money))
            return $"{money.ToString("N2", Russian)} ₽";
        var text = value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : value.ToString();
        if (key is "status" or "previous_status")
            return text switch
            {
                "Active" => "Активен",
                "Blocked" => Audit?.Entity == "memberships" ? "Отменён" : "Заблокирован",
                "Frozen" => "Заморожен",
                "Registered" => "Отмечено",
                "Cancelled" => "Отменено",
                _ => text
            };
        if (key == "role")
            return text switch { "Admin" => "Администратор", "Reception" => "Рецепция", _ => text };
        if ((key is "birth_date" or "start_date" or "end_date") &&
            DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date.ToString("dd.MM.yyyy", Russian);
        if ((key is "sold_at" or "archived_at" or "returned_at") &&
            DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp))
            return timestamp.ToOffset(TimeSpan.FromHours(3)).ToString("dd.MM.yyyy HH:mm:ss zzz", Russian);
        if (key == "visit_date" && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var visit))
            return visit.ToString("dd.MM.yyyy HH:mm:ss", Russian);
        return text;
    }
    public string Name { get => _name; set => Set(ref _name, value); }
    public string Days { get => _days; set => Set(ref _days, value); }
    public string Price { get => _price; set => Set(ref _price, value); }
    public bool Active { get => _active; set => Set(ref _active, value); }
    public string Login { get => _login; set => Set(ref _login, value); }
    public string Role { get => _role; set => Set(ref _role, value); }
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    public AsyncCommand NewTariffCommand { get; }
    public AsyncCommand SaveTariffCommand { get; }
    public AsyncCommand MoreCommand { get; }
    public AsyncCommand ReloadAuditCommand { get; }

    private void FillTariff(TariffDto? row)
    {
        Name = row?.Name ?? ""; Days = (row?.DurationDays ?? 30).ToString();
        Price = row?.Price.ToString("0.00", CultureInfo.CurrentCulture) ?? ""; Active = row?.Active ?? true;
    }
    private void FillEmployee(StaffDto? row)
    {
        Login = row?.Login ?? ""; Role = row?.Role ?? StaffRoles.Reception; Enabled = row?.Enabled ?? true;
    }
    public void NewEmployee() { Employee = null; FillEmployee(null); }
    protected override async Task LoadCoreAsync()
    {
        var tariffs = await Api.TariffsAsync();
        var staff = await Api.EmployeesAsync();
        Tariffs.Clear(); foreach (var t in tariffs) Tariffs.Add(t);
        Employees.Clear(); foreach (var s in staff) Employees.Add(s);
        await LoadAuditAsync(true);
    }
    private Task SaveTariffAsync() => RunAsync(async () =>
    {
        if (!int.TryParse(Days, out var days) || !decimal.TryParse(Price, out var price))
            throw new ApiException("Введите срок в днях и цену в рублях.");
        await Api.SaveTariffAsync(Tariff?.Id, new TariffRequest(Name, days, price, Active, Tariff?.Version));
        Tariff = null; FillTariff(null);
        await RefreshAfterAsync("Тариф сохранён. Ранее проданные абонементы сохранили свои условия.");
    });
    public Task SaveEmployeeAsync(string password) => RunAsync(async () =>
    {
        await Api.SaveStaffAsync(Employee?.Id, new StaffRequest(Login, Role, Enabled, string.IsNullOrEmpty(password) ? null : password, Employee?.Version));
        NewEmployee();
        await RefreshAfterAsync("Учётная запись сохранена.");
    });
    private async Task LoadAuditAsync(bool first)
    {
        var page = await Api.AuditAsync(first || Events.Count == 0 ? null : Events[^1].Id);
        if (first) Events.Clear();
        foreach (var row in page) Events.Add(row);
        _more = page.Count == 50;
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }
}
