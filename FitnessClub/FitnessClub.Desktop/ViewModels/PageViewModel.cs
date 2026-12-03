using FitnessClub.Desktop.Services;

namespace FitnessClub.Desktop.ViewModels;

public abstract class PageViewModel : ViewModelBase
{
    protected readonly ApiClient Api;
    private string _message = string.Empty;
    private bool _isError;

    protected PageViewModel(ApiClient api) => Api = api;

    public string Message { get => _message; private set { Set(ref _message, value); Raise(nameof(HasMessage)); } }
    public bool IsError { get => _isError; private set => Set(ref _isError, value); }
    public bool HasMessage => !string.IsNullOrEmpty(Message);

    public bool IsAdmin => Api.IsAdmin;
    private bool _isBusy;
    public bool IsBusy { get => _isBusy; private set => Set(ref _isBusy, value); }
    public bool IsIdle => !IsBusy;
    public Task LoadAsync() => RunAsync(LoadCoreAsync);
    protected abstract Task LoadCoreAsync();

    protected async Task RefreshAfterAsync(string success)
    {
        try { await LoadCoreAsync(); }
        catch (Exception ex) { Fail(ex.Message); }
        if (IsError) Fail($"{success} Данные на экране не обновлены. {Message}");
        else Info(success);
    }

    protected static bool Confirm(string message) =>
        System.Windows.MessageBox.Show(message, "Подтверждение", System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Question, System.Windows.MessageBoxResult.No) == System.Windows.MessageBoxResult.Yes;


    protected void Info(string text) { IsError = false; Message = text; }
    protected void Fail(string text) { IsError = true; Message = text; }
    protected void Clear() { IsError = false; Message = string.Empty; }

    protected async Task RunAsync(Func<Task> action)
    {
        if (IsBusy) return;
        IsBusy = true; Raise(nameof(IsIdle));
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        try { Clear(); await action(); }
        catch (ApiException ex) { Fail(ex.Message); }
        catch (Exception ex) { Fail($"Ошибка: {ex.Message}"); }
        finally { IsBusy = false; Raise(nameof(IsIdle)); System.Windows.Input.CommandManager.InvalidateRequerySuggested(); }
    }
}
