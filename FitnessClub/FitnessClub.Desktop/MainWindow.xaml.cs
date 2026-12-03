using System.Windows;
using FitnessClub.Desktop.Services;
using FitnessClub.Desktop.ViewModels;

namespace FitnessClub.Desktop;

public partial class MainWindow : Window
{
    private readonly ApiClient _api;
    public bool Relogin { get; private set; }

    public MainWindow(ApiClient api)
    {
        InitializeComponent();
        _api = api;
        var vm = new MainViewModel(api);
        DataContext = vm;
        Loaded += async (_, _) => await vm.InitAsync();
        _api.SessionExpired += OnExpired;
        Closed += (_, _) => _api.SessionExpired -= OnExpired;
    }
    private void OnExpired() => Dispatcher.BeginInvoke(() => { if (IsVisible) { Relogin = true; Close(); } });
    private async void Logout_Click(object sender, RoutedEventArgs e)
    {
        try { await _api.LogoutAsync(); } catch (ApiException) { }
        if (IsVisible) { Relogin = true; Close(); }
    }
}
