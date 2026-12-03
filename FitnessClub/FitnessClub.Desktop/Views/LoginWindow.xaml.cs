using System.Windows;
using FitnessClub.Desktop.Services;

namespace FitnessClub.Desktop.Views;

public partial class LoginWindow : Window
{
    private readonly ApiClient _api;
    private string? _setupToken;
    private bool _setupChecked;
    private bool _setup;
    private bool _busy;

    public LoginWindow(ApiClient api)
    {
        InitializeComponent();
        _api = api;
        var local = Environment.GetEnvironmentVariable("FITNESS_LOCAL_API_URL");
        if (_api.Address.IsLoopback && Uri.TryCreate(local, UriKind.Absolute, out var address) && address == _api.Address)
            _setupToken = Environment.GetEnvironmentVariable("FITNESS_ADMIN_SETUP_TOKEN");
        Environment.SetEnvironmentVariable("FITNESS_ADMIN_SETUP_TOKEN", null);
        _setupChecked = string.IsNullOrEmpty(_setupToken);
        if (!_setupChecked) { Fields.IsEnabled = false; Submit.IsEnabled = false; }
        Loaded += async (_, _) =>
        {
            if (!_setupChecked) await CheckSetupAsync();
            else Login.Focus();
        };
    }

    private void ShowLogin()
    {
        _setup = false;
        _setupToken = null;
        Heading.Text = "Вход сотрудника";
        Title = "FitnessClub · Вход";
        SetupHint.Visibility = ConfirmPanel.Visibility = Visibility.Collapsed;
        Login.IsReadOnly = false;
        ConfirmSecret.Clear();
        Submit.Content = "Войти";
    }

    private async Task CheckSetupAsync()
    {
        _busy = true;
        Fields.IsEnabled = Submit.IsEnabled = false;
        Feedback.Text = "Проверка первоначальной настройки…";
        try
        {
            var status = await _api.GetAdminSetupAsync(_setupToken!);
            if (!IsVisible) return;
            _setupChecked = true;
            Feedback.Text = "";
            if (status.Login is { } login)
            {
                _setup = true;
                Title = "FitnessClub · Первоначальная настройка";
                Heading.Text = "Первоначальная настройка";
                SetupHint.Visibility = ConfirmPanel.Visibility = Visibility.Visible;
                Login.Text = login;
                Login.IsReadOnly = true;
                Submit.Content = "Сохранить и войти";
            }
            else ShowLogin();
        }
        catch (Exception ex)
        {
            Feedback.Text = ex.Message;
            Submit.Content = "Повторить проверку";
        }
        finally
        {
            _busy = false;
            Fields.IsEnabled = _setupChecked;
            Submit.IsEnabled = true;
            if (_setupChecked) { if (_setup) Secret.Focus(); else Login.Focus(); }
        }
    }

    private async void Submit_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!_setupChecked) { await CheckSetupAsync(); return; }
        _busy = true;
        Fields.IsEnabled = Submit.IsEnabled = false;
        Feedback.Text = "";
        try
        {
            var password = Secret.Password;
            if (_setup)
            {
                if (password.Length is < 12 or > 256 || string.IsNullOrWhiteSpace(password))
                    throw new ArgumentException("Пароль должен содержать от 12 до 256 символов.");
                if (password != ConfirmSecret.Password) throw new ArgumentException("Пароли не совпадают.");
                try
                {
                    var result = await _api.CompleteAdminSetupAsync(_setupToken!, password);
                    if (!IsVisible) return;
                    Login.Text = result.Login ?? Login.Text;
                    ShowLogin();
                }
                catch (ApiException)
                {
                    var status = await _api.GetAdminSetupAsync(_setupToken!);
                    if (status.Login is not null) throw;
                    ShowLogin();
                }
            }
            await _api.LoginAsync(Login.Text.Trim(), password);
            Secret.Clear();
            if (IsVisible) DialogResult = true;
        }
        catch (Exception ex) { Feedback.Text = ex.Message; }
        finally
        {
            _busy = false;
            Fields.IsEnabled = Submit.IsEnabled = true;
            if (IsVisible) { Secret.SelectAll(); Secret.Focus(); }
        }
    }
}
