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

    public abstract Task LoadAsync();

    protected void Info(string text) { IsError = false; Message = text; }
    protected void Fail(string text) { IsError = true; Message = text; }
    protected void Clear() { IsError = false; Message = string.Empty; }

    protected async Task RunAsync(Func<Task> action)
    {
        try { Clear(); await action(); }
        catch (ApiException ex) { Fail(ex.Message); }
        catch (Exception ex) { Fail($"Ошибка: {ex.Message}"); }
    }
}
