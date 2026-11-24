using System.Collections.ObjectModel;
using FitnessClub.Contracts;
using FitnessClub.Desktop.Services;

namespace FitnessClub.Desktop.ViewModels;

public record MembershipRow(Guid Id, string Customer, string Type, DateTime StartDate, DateTime EndDate, decimal Price, string Status)
{
    public string StatusText => Status switch
    {
        MembershipStatuses.Active when EndDate.Date < DateTime.Today => "Истёк",
        MembershipStatuses.Active => "Активен",
        MembershipStatuses.Blocked => "Отменён",
        MembershipStatuses.Frozen => "Заморожен",
        _ => Status
    };
}

public record MembershipTemplate(string Name, int Days, decimal Price)
{
    public override string ToString() => $"{Name} — {Days} дн., {Price:N0} руб.";
}

public class MembershipsViewModel : PageViewModel
{
    private CustomerDto? _customer;
    private MembershipTemplate? _template;
    private DateTime? _start = DateTime.Today;
    private MembershipRow? _selected;

    public MembershipsViewModel(ApiClient api) : base(api)
    {
        Templates = new[]
        {
            new MembershipTemplate("Разовое посещение", 1, 500m),
            new MembershipTemplate("Месячный безлимит", 30, 3500m),
            new MembershipTemplate("Квартальный", 90, 9000m),
            new MembershipTemplate("Годовой с бассейном", 365, 24000m),
        };
        _template = Templates[1];
        CreateCommand = new AsyncCommand(CreateAsync, () => Customer is not null && Template is not null);
        CancelCommand = new AsyncCommand(CancelAsync, () => Selected is not null);
    }

    public ObservableCollection<MembershipRow> Items { get; } = new();
    public ObservableCollection<CustomerDto> Customers { get; } = new();
    public MembershipTemplate[] Templates { get; }

    public CustomerDto? Customer { get => _customer; set => Set(ref _customer, value); }
    public MembershipTemplate? Template { get => _template; set { Set(ref _template, value); Raise(nameof(EndPreview)); } }
    public DateTime? Start { get => _start; set { Set(ref _start, value); Raise(nameof(EndPreview)); } }
    public MembershipRow? Selected { get => _selected; set => Set(ref _selected, value); }

    public string EndPreview => Template is null || Start is null
        ? "—"
        : Start.Value.AddDays(Template.Days).ToString("dd.MM.yyyy");

    public AsyncCommand CreateCommand { get; }
    public AsyncCommand CancelCommand { get; }

    public override Task LoadAsync() => RunAsync(async () =>
    {
        var customers = await Api.GetCustomersAsync();
        var memberships = await Api.GetMembershipsAsync();
        var names = customers.ToDictionary(c => c.Id, c => c.FullName);

        Customers.Clear();
        foreach (var c in customers) Customers.Add(c);
        Items.Clear();
        foreach (var m in memberships)
            Items.Add(new MembershipRow(m.Id, names.GetValueOrDefault(m.CustomerId, "—"), m.Type, m.StartDate, m.EndDate, m.Price, m.Status));
    });

    private Task CreateAsync() => RunAsync(async () =>
    {
        if (Customer is null || Template is null) return;
        var name = Customer.FullName;
        await Api.CreateMembershipAsync(new CreateMembershipRequest(
            Customer.Id, Template.Name, Start ?? DateTime.Today, Template.Days, Template.Price));
        await LoadAsync();
        Info($"Абонемент оформлен для {name}.");
    });

    private Task CancelAsync() => RunAsync(async () =>
    {
        if (Selected is null) return;
        await Api.CancelMembershipAsync(Selected.Id);
        await LoadAsync();
        Info("Абонемент отменён.");
    });
}
