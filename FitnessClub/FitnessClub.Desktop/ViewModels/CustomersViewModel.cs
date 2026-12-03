using System.Collections.ObjectModel;
using FitnessClub.Contracts;
using FitnessClub.Desktop.Services;

namespace FitnessClub.Desktop.ViewModels;

public class CustomersViewModel : PageViewModel
{
    private string _search = "", _fullName = "", _phone = "";
    private CustomerDto? _selected;
    private readonly PendingOperations _pending;
    private DateTime? _birthDate;
    private bool _archived;

    public CustomersViewModel(ApiClient api) : base(api)
    {
        _pending = new PendingOperations(api);
        SearchCommand = new AsyncCommand(LoadAsync);
        SaveCommand = new AsyncCommand(SaveAsync, () => !Archived);
        DeleteCommand = new AsyncCommand(DeleteAsync, () => !Archived && Selected != null);
        StatusCommand = new AsyncCommand(ChangeStatusAsync, () => !Archived && IsAdmin && Selected != null);
        NewCommand = new AsyncCommand(() => { ResetForm(); return Task.CompletedTask; }, () => !Archived);
        ArchiveCommand = new AsyncCommand(SwitchArchiveAsync);
        RestoreCommand = new AsyncCommand(RestoreAsync, () => Archived && Selected != null);
    }

    public ObservableCollection<CustomerDto> Items { get; } = new();
    public string Search { get => _search; set => Set(ref _search, value); }
    public string FullName { get => _fullName; set => Set(ref _fullName, value); }
    public string Phone { get => _phone; set => Set(ref _phone, value); }
    public DateTime? BirthDate { get => _birthDate; set => Set(ref _birthDate, value); }
    public CustomerDto? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            Fill(value);
            Raise(nameof(FormTitle));
            Raise(nameof(StatusAction));
        }
    }

    private void Fill(CustomerDto? c)
    {
        FullName = c?.FullName ?? "";
        Phone = c?.Phone ?? "";
        BirthDate = c?.BirthDate;
    }
    private void ResetForm() { Selected = null; Fill(null); }
    public string FormTitle => Archived ? "Карточка в архиве" : Selected == null ? "Новый клиент" : "Редактирование клиента";
    public string StatusAction => Selected?.Status == CustomerStatuses.Blocked ? "Разблокировать" : "Заблокировать";
    public bool Archived => _archived;
    public bool CanEdit => !_archived;
    public string ArchiveAction => Archived ? "К клиентам" : "Архив";
    public AsyncCommand ArchiveCommand { get; }
    public AsyncCommand RestoreCommand { get; }
    public AsyncCommand SearchCommand { get; }
    public AsyncCommand SaveCommand { get; }
    public AsyncCommand DeleteCommand { get; }
    public AsyncCommand StatusCommand { get; }
    public AsyncCommand NewCommand { get; }

    protected override async Task LoadCoreAsync()
    {
        var archive = Archived;
        var list = archive ? await Api.GetArchivedAsync(Search) : await Api.GetCustomersAsync(Search);
        if (archive != Archived) return;
        var selected = Selected?.Id;
        Items.Clear();
        foreach (var c in list) Items.Add(c);
        if (selected.HasValue) { Selected = list.FirstOrDefault(c => c.Id == selected); if (Selected == null) Fill(null); }
    }
    private Task SaveAsync() => RunAsync(async () =>
    {
        if (BirthDate is not { } date) throw new ApiException("Укажите дату рождения.");
        var request = new CreateCustomerRequest(FullName, Phone, date);
        var editing = Selected;
        if (editing == null)
        {
            var operation = "customer:" + System.Text.Json.JsonSerializer.Serialize(request with { FullName = request.FullName.Trim(), Phone = request.Phone.Trim(), BirthDate = request.BirthDate.Date });
            var key = _pending.Get(operation);
            await Api.CreateCustomerAsync(request with { RequestId = key });
            _pending.Complete(operation, key);
        }
        else
        {
            try { await Api.UpdateCustomerAsync(editing.Id, request with { Version = editing.Version }); }
            catch (ApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Conflict)
            {
                await LoadCoreAsync();
                throw;
            }
        }
        ResetForm();
        await RefreshAfterAsync(editing == null ? "Клиент добавлен." : "Изменения сохранены.");
    });

    private Task DeleteAsync() => RunAsync(async () =>
    {
        if (Selected is not { } c || !Confirm($"Перенести карточку «{c.FullName}» в архив?")) return;
        await Api.DeleteCustomerAsync(c.Id);
        ResetForm();
        await RefreshAfterAsync("Карточка перенесена в архив.");
    });

    private Task SwitchArchiveAsync() => RunAsync(async () =>
    {
        _archived = !_archived;
        ResetForm();
        Items.Clear();
        Search = "";
        Raise(nameof(Archived)); Raise(nameof(CanEdit)); Raise(nameof(ArchiveAction)); Raise(nameof(FormTitle));
        await LoadCoreAsync();
    });
    private Task RestoreAsync() => RunAsync(async () =>
    {
        if (!Archived || Selected is not { } c) return;
        await Api.RestoreCustomerAsync(c.Id);
        ResetForm();
        await RefreshAfterAsync("Карточка возвращена в список клиентов.");
    });

    private Task ChangeStatusAsync() => RunAsync(async () =>
    {
        if (Selected is not { } c || !Confirm($"{StatusAction} клиента «{c.FullName}»?")) return;
        await Api.SetBlocked(c.Id, c.Status != CustomerStatuses.Blocked);
        await RefreshAfterAsync("Статус клиента изменён.");
    });
}
