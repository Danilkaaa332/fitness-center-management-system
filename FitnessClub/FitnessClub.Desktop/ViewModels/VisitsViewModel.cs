using System.Collections.ObjectModel;
using FitnessClub.Contracts;
using FitnessClub.Desktop.Services;

namespace FitnessClub.Desktop.ViewModels;

public record VisitRow(string Customer, string Membership, DateTime VisitDate, string Status);

public class VisitsViewModel : PageViewModel
{
    private CustomerDto? _customer;
    private MembershipDto? _membership;
    private DateTime? _date = DateTime.Today;
    private List<MembershipDto> _allMemberships = new();

    public VisitsViewModel(ApiClient api) : base(api)
    {
        RegisterCommand = new AsyncCommand(RegisterAsync, () => Customer is not null && Membership is not null);
    }

    public ObservableCollection<VisitRow> Items { get; } = new();
    public ObservableCollection<CustomerDto> Customers { get; } = new();
    public ObservableCollection<MembershipDto> CustomerMemberships { get; } = new();

    public CustomerDto? Customer
    {
        get => _customer;
        set
        {
            if (!Set(ref _customer, value)) return;
            CustomerMemberships.Clear();
            if (value is not null)
                foreach (var m in _allMemberships.Where(m => m.CustomerId == value.Id)) CustomerMemberships.Add(m);
            Membership = CustomerMemberships.FirstOrDefault();
        }
    }

    public MembershipDto? Membership { get => _membership; set => Set(ref _membership, value); }
    public DateTime? Date { get => _date; set => Set(ref _date, value); }

    public AsyncCommand RegisterCommand { get; }

    public override Task LoadAsync() => RunAsync(async () =>
    {
        var customers = await Api.GetCustomersAsync();
        _allMemberships = await Api.GetMembershipsAsync();
        var visits = await Api.GetVisitsAsync();
        var names = customers.ToDictionary(c => c.Id, c => c.FullName);
        var types = _allMemberships.ToDictionary(m => m.Id, m => m.Type);

        Customers.Clear();
        foreach (var c in customers) Customers.Add(c);
        Items.Clear();
        foreach (var v in visits)
            Items.Add(new VisitRow(names.GetValueOrDefault(v.CustomerId, "—"), types.GetValueOrDefault(v.MembershipId, "—"),
                v.VisitDate, v.Status == VisitStatuses.Registered ? "Отмечено" : "Отменено"));
    });

    private async Task RegisterAsync()
    {
        await RunAsync(async () =>
        {
            if (Customer is null || Membership is null) return;
            await Api.RegisterVisitAsync(new RegisterVisitRequest(Customer.Id, Membership.Id, Date ?? DateTime.Today));
            var name = Customer.FullName;
            await LoadAsync();
            Info($"Посещение отмечено: {name}.");
        });
    }
}
