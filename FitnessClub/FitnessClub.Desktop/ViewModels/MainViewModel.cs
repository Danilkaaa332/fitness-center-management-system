using FitnessClub.Desktop.Services;

namespace FitnessClub.Desktop.ViewModels;

public class MainViewModel : ViewModelBase
{
    private PageViewModel _current;
    private readonly PageViewModel[] _pages;

    public MainViewModel()
    {
        var api = new ApiClient();
        Dashboard = new DashboardViewModel(api);
        Customers = new CustomersViewModel(api);
        Memberships = new MembershipsViewModel(api);
        Visits = new VisitsViewModel(api);
        _pages = new PageViewModel[] { Dashboard, Customers, Memberships, Visits };
        _current = Dashboard;
        NavigateCommand = new AsyncCommand(async p =>
        {
            if (p is string s && int.TryParse(s, out var i) && i >= 0 && i < _pages.Length)
            {
                Current = _pages[i];
                await Current.LoadAsync();
            }
        });
    }

    public DashboardViewModel Dashboard { get; }
    public CustomersViewModel Customers { get; }
    public MembershipsViewModel Memberships { get; }
    public VisitsViewModel Visits { get; }

    public PageViewModel Current { get => _current; private set => Set(ref _current, value); }

    public AsyncCommand NavigateCommand { get; }

    public Task InitAsync() => Current.LoadAsync();
}
