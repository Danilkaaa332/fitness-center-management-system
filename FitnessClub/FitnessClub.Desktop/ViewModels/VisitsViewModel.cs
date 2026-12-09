using System.Collections.ObjectModel;
using FitnessClub.Contracts;
using FitnessClub.Desktop.Services;

namespace FitnessClub.Desktop.ViewModels;

public record VisitRow(VisitDto Visit, string Customer, string Membership)
{
    public DateTime VisitDate => Visit.VisitDate;
    public string Status => Visit.Status == VisitStatuses.Registered ? "Отмечено" : "Отменено";
}
public class VisitsViewModel : PageViewModel
{
    private CustomerDto? _customer;
    private MembershipDto? _membership;
    private DateTime? _date = ClubRules.Today;
    private List<MembershipDto> _allMemberships = [];
    private VisitRow? _selected;
    private Guid? _editing;
    private TimeSpan _visitTime;

    public VisitsViewModel(ApiClient api) : base(api)
    {
        RegisterCommand = new AsyncCommand(RegisterAsync, () => Customer != null && Membership != null && Date is { } d && d.Date <= Today);
        EditCommand = new AsyncCommand(() => { StartEdit(); return Task.CompletedTask; }, () => Selected?.Visit.Status == VisitStatuses.Registered);
        CancelCommand = new AsyncCommand(CancelAsync, () => Selected?.Visit.Status == VisitStatuses.Registered);
        NewCommand = new AsyncCommand(() => { Reset(); return Task.CompletedTask; });
    }
    public ObservableCollection<VisitRow> Items { get; } = new();
    public ObservableCollection<CustomerDto> Customers { get; } = new();
    public ObservableCollection<MembershipDto> CustomerMemberships { get; } = new();
    public DateTime Today => ClubRules.Today;
    public CustomerDto? Customer { get => _customer; set { if (Set(ref _customer, value)) Filter(); } }
    public DateTime? Date { get => _date; set { if (Set(ref _date, value)) Filter(); } }
    public MembershipDto? Membership { get => _membership; set => Set(ref _membership, value); }
    public VisitRow? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            if (_editing.HasValue && _editing != value?.Visit.Id) Reset();
        }
    }
    public string ActionText => _editing.HasValue ? "Сохранить исправление" : "Отметить посещение";
    public AsyncCommand RegisterCommand { get; }
    public AsyncCommand EditCommand { get; }
    public AsyncCommand CancelCommand { get; }
    public AsyncCommand NewCommand { get; }

    private void Filter()
    {
        var oldId = Membership?.Id;
        CustomerMemberships.Clear();
        if (Customer is { } c && Date is { } d && d.Date <= Today)
            foreach (var m in _allMemberships.Where(m => m.CustomerId == c.Id && ClubRules.Available(m, d)))
                CustomerMemberships.Add(m);
        Membership = CustomerMemberships.FirstOrDefault(m => m.Id == oldId) ?? CustomerMemberships.FirstOrDefault();
    }

    protected override async Task LoadCoreAsync()
    {
        if (_editing.HasValue) { Reset(); Selected = null; }
        var customers = await Api.GetCustomersAsync();
        var memberships = await Api.GetMembershipsAsync();
        var visits = await Api.GetVisitsAsync();
        var archived = await Api.GetArchivedAsync("");
        var names = customers.Concat(archived).GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First().FullName);
        var types = memberships.ToDictionary(m => m.Id, m => m.Type);
        if (_editing.HasValue) Reset();
        var customerId = Customer?.Id;
        _allMemberships = memberships;
        Customers.Clear();
        foreach (var c in customers.Where(c => c.Status == CustomerStatuses.Active)) Customers.Add(c);
        Customer = Customers.FirstOrDefault(c => c.Id == customerId);
        Filter();
        Items.Clear();
        foreach (var v in visits) Items.Add(new VisitRow(v, names.GetValueOrDefault(v.CustomerId, "—"), types.GetValueOrDefault(v.MembershipId, "—")));
        Selected = null;
    }

    private void StartEdit()
    {
        if (Selected is not { } row) return;
        _editing = row.Visit.Id;
        _visitTime = row.VisitDate.TimeOfDay;
        Date = row.VisitDate.Date;
        Customer = Customers.FirstOrDefault(c => c.Id == row.Visit.CustomerId);
        Membership = CustomerMemberships.FirstOrDefault(m => m.Id == row.Visit.MembershipId);
        Raise(nameof(ActionText));
        Info($"Исправление отметки клиента {row.Customer} за {row.VisitDate:dd.MM.yyyy}.");
    }

    private void Reset()
    {
        _editing = null;
        Customer = null;
        Date = Today;
        Raise(nameof(ActionText));
    }

    private Task RegisterAsync() => RunAsync(async () =>
    {
        if (Customer is null || Membership is null || Date is not { } date) return;
        var request = new RegisterVisitRequest(Customer.Id, Membership.Id, date);
        if (_editing is Guid id)
        {
            if (Selected is not { } original || original.Visit.Id != id) { Reset(); throw new ApiException("Выберите исходное посещение заново."); }
            if (!Confirm($"Исправить отметку клиента {original.Customer} за {original.VisitDate:dd.MM.yyyy}: новый клиент {Customer.FullName}, дата {date:dd.MM.yyyy}?")) return;
            await Api.EditVisitAsync(id, request with { VisitDate = date.Date.Add(_visitTime), Version = original.Visit.Version });
            Reset();
            await RefreshAfterAsync("Исправление сохранено.");
        }
        else
        {
            await Api.RegisterVisitAsync(request);
            var name = Customer?.FullName;
            await RefreshAfterAsync($"Посещение отмечено: {name}.");
        }
    });
    private Task CancelAsync() => RunAsync(async () =>
    {
        if (Selected is not { } row || !Confirm($"Отменить посещение клиента {row.Customer} за {row.VisitDate:dd.MM.yyyy}?")) return;
        await Api.CancelVisitAsync(row.Visit.Id, row.Visit.Version);
        if (_editing == row.Visit.Id) Reset();
        await RefreshAfterAsync("Посещение отменено. Запись сохранена в истории.");
    });
}
