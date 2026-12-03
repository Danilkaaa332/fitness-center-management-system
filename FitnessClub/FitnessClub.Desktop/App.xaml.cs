using System.Globalization;
using FitnessClub.Desktop.Services;
using FitnessClub.Desktop.Views;
using System.Windows;
using System.Windows.Markup;

namespace FitnessClub.Desktop;

public partial class App : Application
{
    public App()
    {
        var ru = new CultureInfo("ru-RU");
        CultureInfo.DefaultThreadCurrentCulture = ru;
        CultureInfo.DefaultThreadCurrentUICulture = ru;
        Thread.CurrentThread.CurrentCulture = ru;
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(ru.IetfLanguageTag)));

        DispatcherUnhandledException += (_, e) =>
        {
            MessageBox.Show(e.Exception.Message, "Непредвиденная ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        StartSession();
    }

    private void StartSession()
    {
        ApiClient api;
        try { api = new ApiClient(); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException or System.IO.InvalidDataException)
        {
            MessageBox.Show(ex.Message, "Подключение к FitnessClub", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown();
            return;
        }
        var login = new LoginWindow(api);
        if (login.ShowDialog() != true) { api.Dispose(); Shutdown(); return; }
        var window = new MainWindow(api);
        MainWindow = window;
        window.Closed += (_, _) =>
        {
            api.Dispose();
            if (window.Relogin) Dispatcher.BeginInvoke(StartSession);
            else Shutdown();
        };
        window.Show();
    }
}
