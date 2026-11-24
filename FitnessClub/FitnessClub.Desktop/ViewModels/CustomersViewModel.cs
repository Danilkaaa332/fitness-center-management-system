using System.Collections.ObjectModel;
using FitnessClub.Contracts;
using FitnessClub.Desktop.Services;

namespace FitnessClub.Desktop.ViewModels;

public class CustomersViewModel : PageViewModel
{
    private string _search = string.Empty;
    private CustomerDto? _selected;
    private string _fullName = string.Empty;
    private string _phone = string.Empty;
    private DateTime? _birthDate = new DateTime(2000, 1, 1);

    public CustomersViewModel(ApiClient api) : base(api)
    {
        SearchCommand = new AsyncCommand(LoadAsync);
        SaveCommand = new AsyncCommand(SaveAsync);
        DeleteCommand = new AsyncCommand(DeleteAsync, () => Selected is not null);
        NewCommand = new AsyncCommand(() => { ResetForm(); return Task.CompletedTask; });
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
            if (value is not null)
            {
                FullName = value.FullName;
                Phone = value.Phone;
                BirthDate = value.BirthDate;
            }
            Raise(nameof(FormTitle));
        }
    }

    public string FormTitle => Selected is null ? "Новый клиент" : "Редактирование клиента";

    public AsyncCommand SearchCommand { get; }
    public AsyncCommand SaveCommand { get; }
    public AsyncCommand DeleteCommand { get; }
    public AsyncCommand NewCommand { get; }

    public override Task LoadAsync() => RunAsync(async () =>
    {
        var list = await Api.GetCustomersAsync(Search);
        Items.Clear();
        foreach (var c in list) Items.Add(c);
    });

    private Task SaveAsync() => RunAsync(async () =>
    {
        var request = new CreateCustomerRequest(FullName, Phone, BirthDate ?? DateTime.Today);
        if (Selected is null)
        {
            await Api.CreateCustomerAsync(request);
            Info("Клиент добавлен.");
        }
        else
        {
            await Api.UpdateCustomerAsync(Selected.Id, request);
            Info("Изменения сохранены.");
        }
        var msg = Message;
        ResetForm();
        await LoadAsync();
        Info(msg);
    });

    private Task DeleteAsync() => RunAsync(async () =>
    {
        if (Selected is null) return;
        await Api.DeleteCustomerAsync(Selected.Id);
        ResetForm();
        await LoadAsync();
        Info("Клиент удалён.");
    });

    private void ResetForm()
    {
        _selected = null;
        Raise(nameof(Selected));
        Raise(nameof(FormTitle));
        FullName = string.Empty;
        Phone = string.Empty;
        BirthDate = new DateTime(2000, 1, 1);
    }
}
