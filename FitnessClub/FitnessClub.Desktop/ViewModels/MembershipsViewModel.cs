using System.Collections.ObjectModel;
using System.Globalization;
using FitnessClub.Contracts;
using FitnessClub.Desktop.Services;

namespace FitnessClub.Desktop.ViewModels;

public record MembershipRow(Guid Id, string Customer, string Type, DateTime StartDate, DateTime EndDate, decimal Price, string Status)
{
    public string StatusText => Status switch
    {
        MembershipStatuses.Active when StartDate.Date > ClubRules.Today => "Ожидает начала",
        MembershipStatuses.Active when EndDate.Date < ClubRules.Today => "Истёк",
        MembershipStatuses.Active => "Активен",
        MembershipStatuses.Blocked => "Отменён",
        MembershipStatuses.Frozen => "Заморожен",
        _ => Status
    };
}
public class MembershipsViewModel : PageViewModel
{
    private readonly PendingOperations _pending;
    private CustomerDto? _customer;
    private TariffDto? _template;
    private DateTime? _start = ClubRules.Today;
    private MembershipRow? _selected;
    private string _refundAmount = "", _reason = "";

    public MembershipsViewModel(ApiClient api) : base(api)
    {
        _pending = new PendingOperations(api);
        CreateCommand = new AsyncCommand(CreateAsync, () => Customer != null && Template != null && Start != null);
        CancelCommand = new AsyncCommand(CancelAsync, () => Selected is { } m && m.Status != MembershipStatuses.Blocked);
        RestoreCommand = new AsyncCommand(RestoreAsync, () => Selected?.Status is MembershipStatuses.Blocked or MembershipStatuses.Frozen);
        RefundCommand = new AsyncCommand(RefundAsync, () => IsAdmin && Selected != null);
    }

    public ObservableCollection<MembershipRow> Items { get; } = new();
    public ObservableCollection<CustomerDto> Customers { get; } = new();
    public ObservableCollection<TariffDto> Templates { get; } = new();
    public CustomerDto? Customer { get => _customer; set => Set(ref _customer, value); }
    public TariffDto? Template { get => _template; set { Set(ref _template, value); Raise(nameof(EndPreview)); } }
    public DateTime? Start { get => _start; set { Set(ref _start, value); Raise(nameof(EndPreview)); } }
    public MembershipRow? Selected { get => _selected; set { var old = _selected?.Id; if (Set(ref _selected, value) && old != value?.Id) RefundAmount = Reason = ""; } }
    public string RefundAmount { get => _refundAmount; set => Set(ref _refundAmount, value); }
    public string Reason { get => _reason; set => Set(ref _reason, value); }
    public string EndPreview => Template == null || Start is not { } date || Template.DurationDays - 1 > (DateTime.MaxValue.Date - date.Date).Days
        ? "—" : ClubRules.EndDate(date, Template.DurationDays).ToString("dd.MM.yyyy");
    public AsyncCommand CreateCommand { get; }
    public AsyncCommand CancelCommand { get; }
    public AsyncCommand RestoreCommand { get; }
    public AsyncCommand RefundCommand { get; }

    protected override async Task LoadCoreAsync()
    {
        var customers = await Api.GetCustomersAsync();
        var memberships = await Api.GetMembershipsAsync();
        var tariffs = await Api.TariffsAsync();
        var archived = await Api.GetArchivedAsync("");
        var names = customers.Concat(archived).GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First().FullName);
        var tariffId = Template?.Id;
        var customerId = Customer?.Id;
        var memberId = Selected?.Id;
        Customers.Clear();
        foreach (var c in customers.Where(c => c.Status == CustomerStatuses.Active)) Customers.Add(c);
        Customer = Customers.FirstOrDefault(c => c.Id == customerId);
        Templates.Clear();
        foreach (var t in tariffs.Where(t => t.Active)) Templates.Add(t);
        Template = Templates.FirstOrDefault(t => t.Id == tariffId) ?? Templates.FirstOrDefault();
        Items.Clear();
        foreach (var m in memberships)
            Items.Add(new MembershipRow(m.Id, names.GetValueOrDefault(m.CustomerId, "—"), m.Type, m.StartDate, m.EndDate, m.Price, m.Status));
        Selected = Items.FirstOrDefault(m => m.Id == memberId);
    }

    private Task CreateAsync() => RunAsync(async () =>
    {
        if (Customer is not { } c || Template is not { } t || Start is not { } date) return;
        var operation = FormattableString.Invariant($"sale:{c.Id}:{t.Id}:{date:yyyy-MM-dd}");
        if (!Confirm($"Оформить «{t.Name}» для {c.FullName} за {t.Price:N2} ₽ на {t.DurationDays} дн., до {ClubRules.EndDate(date, t.DurationDays):dd.MM.yyyy} включительно?")) return;
        var end = ClubRules.EndDate(date, t.DurationDays);
        if ((await Api.GetMembershipsAsync()).Any(m => m.CustomerId == c.Id &&
            (m.Status is MembershipStatuses.Active or MembershipStatuses.Frozen) &&
            m.StartDate.Date <= end && m.EndDate.Date >= date.Date))
            throw new ApiException("Нельзя оформить абонемент: его срок пересекается с действующим или замороженным абонементом клиента. Выберите дату начала после окончания текущего периода.");
        var key = _pending.Get(operation);
        MembershipDto saved;
        try { saved = await Api.CreateMembershipAsync(new SellMembershipRequest(key, c.Id, t.Id, date, t.Price, t.DurationDays, t.Name)); }
        catch (ApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            await LoadCoreAsync();
            throw;
        }
        _pending.Complete(operation, key);
        Customer = null;
        await RefreshAfterAsync($"Абонемент оформлен для {c.FullName}: {saved.Type}, {saved.Price:N2} ₽, до {saved.EndDate:dd.MM.yyyy} включительно.");
    });
    private Task CancelAsync() => RunAsync(async () =>
    {
        if (Selected is not { } m || !Confirm($"Отменить абонемент «{m.Type}» клиента {m.Customer}? Возврат денег оформляется отдельно.")) return;
        await Api.CancelMembershipAsync(m.Id);
        await RefreshAfterAsync("Абонемент отменён.");
    });
    private Task RestoreAsync() => RunAsync(async () =>
    {
        if (Selected is not { } m || !Confirm($"{(m.Status == MembershipStatuses.Frozen ? "Разморозить" : "Восстановить")} абонемент «{m.Type}» клиента {m.Customer}? Даты и возвраты сохранятся.")) return;
        await Api.RestoreMembershipAsync(m.Id);
        await RefreshAfterAsync(m.Status == MembershipStatuses.Frozen ? "Абонемент разморожен." : "Отмена абонемента снята.");
    });

    private Task RefundAsync() => RunAsync(async () =>
    {
        if (Selected is not { } m) return;
        if (!decimal.TryParse(RefundAmount, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount) ||
            amount <= 0 || string.IsNullOrWhiteSpace(Reason)) throw new ApiException("Укажите сумму и причину возврата.");
        if (!Confirm($"Оформить возврат {amount:N2} ₽ для {m.Customer}, абонемент «{m.Type}» ({m.StartDate:dd.MM.yyyy} — {m.EndDate:dd.MM.yyyy})? При полном возврате абонемент будет отменён.")) return;
        var reason = Reason.Trim();
        var operation = FormattableString.Invariant($"refund:{m.Id}:{amount:G29}:{reason}");
        var key = _pending.Get(operation);
        await Api.RefundAsync(m.Id, new RefundRequest(key, amount, reason));
        _pending.Complete(operation, key);
        RefundAmount = Reason = "";
        await RefreshAfterAsync("Возврат зарегистрирован.");
    });
}
