using FitnessClub.Desktop.Services;

namespace FitnessClub.Desktop.ViewModels;

public class MainViewModel : ViewModelBase
{
    private PageViewModel _current;
    private readonly PageViewModel[] _pages;

    public MainViewModel(ApiClient api)
    {
        IsAdmin = api.IsAdmin;
        Login = api.Staff!.Login;
        Dashboard = new DashboardViewModel(api);
        Customers = new CustomersViewModel(api);
        Memberships = new MembershipsViewModel(api);
        Visits = new VisitsViewModel(api);
        Workouts = new WorkoutsViewModel(api);
        _pages = IsAdmin ? [Dashboard, Customers, Memberships, Visits, Workouts, new ManagementViewModel(api)] : [Dashboard, Customers, Memberships, Visits, Workouts];
        _current = Dashboard;
        RefreshCommand = new AsyncCommand(() => Current.LoadAsync(), () => !Current.IsBusy);
        NavigateCommand = new AsyncCommand(async p =>
        {
            if (p is string s && int.TryParse(s, out var i) && i >= 0 && i < _pages.Length)
            {
                Current = _pages[i];
                await Current.LoadAsync();
            }
        }, _ => !Current.IsBusy);
    }

    public bool IsAdmin { get; }
    public string Login { get; }
    public DashboardViewModel Dashboard { get; }
    public CustomersViewModel Customers { get; }
    public MembershipsViewModel Memberships { get; }
    public VisitsViewModel Visits { get; }
    public WorkoutsViewModel Workouts { get; }

    public PageViewModel Current { get => _current; private set => Set(ref _current, value); }

    public AsyncCommand NavigateCommand { get; }
    public AsyncCommand RefreshCommand { get; }

    public Task InitAsync() => Current.LoadAsync();
}
