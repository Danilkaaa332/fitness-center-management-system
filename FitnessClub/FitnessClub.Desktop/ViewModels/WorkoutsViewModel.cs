using System.Collections.ObjectModel;
using FitnessClub.Contracts;
using FitnessClub.Desktop.Services;

namespace FitnessClub.Desktop.ViewModels;

public sealed record WorkoutRow(WorkoutDto Workout, string CustomerName)
{
    public DateTime ScheduledAt => Workout.ScheduledAt;
    public string WorkoutType => Workout.WorkoutType;
    public string StatusText => Workout.Status switch
    {
        WorkoutStatuses.Scheduled => "Запланирована",
        WorkoutStatuses.Completed => "Проведена",
        WorkoutStatuses.Cancelled => "Отменена",
        _ => Workout.Status
    };
}

public sealed class WorkoutsViewModel : PageViewModel
{
    private CustomerDto? _customer;
    private WorkoutRow? _selected;
    private string? _workoutType;
    private DateTime? _date = ClubRules.Today;
    private string _time = "09:00";
    private string? _editingNotes;
    private Guid? _editingId;
    private long? _editingVersion;

    public WorkoutsViewModel(ApiClient api) : base(api)
    {
        SaveCommand = new AsyncCommand(SaveAsync, CanSave);
        EditCommand = new AsyncCommand(EditAsync, () => Selected?.Workout.Status == WorkoutStatuses.Scheduled);
        CompleteCommand = new AsyncCommand(CompleteAsync, () => Selected?.Workout.Status == WorkoutStatuses.Scheduled);
        CancelCommand = new AsyncCommand(CancelAsync, () => Selected?.Workout.Status == WorkoutStatuses.Scheduled);
        NewCommand = new AsyncCommand(() => { Reset(); return Task.CompletedTask; });
    }

    public ObservableCollection<WorkoutRow> Items { get; } = new();
    public ObservableCollection<CustomerDto> Customers { get; } = new();

    // Фиксированный перечень исключает произвольные и неодинаково написанные виды тренировок.
    public ObservableCollection<string> WorkoutTypes { get; } = new(new[]
    {
        "Силовая",
        "Кардио",
        "Функциональная",
        "Йога",
        "Пилатес",
        "Растяжка",
        "Круговая"
    });

    public CustomerDto? Customer
    {
        get => _customer;
        set { if (Set(ref _customer, value)) InvalidateCommands(); }
    }

    public WorkoutRow? Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value)) InvalidateCommands(); }
    }

    public string? WorkoutType
    {
        get => _workoutType;
        set { if (Set(ref _workoutType, value)) InvalidateCommands(); }
    }

    public DateTime? Date
    {
        get => _date;
        set { if (Set(ref _date, value)) InvalidateCommands(); }
    }

    public string Time
    {
        get => _time;
        set { if (Set(ref _time, value)) InvalidateCommands(); }
    }

    public bool IsEditing => _editingId.HasValue;
    public string SaveText => IsEditing ? "Сохранить изменения" : "Запланировать тренировку";
    public AsyncCommand SaveCommand { get; }
    public AsyncCommand EditCommand { get; }
    public AsyncCommand CompleteCommand { get; }
    public AsyncCommand CancelCommand { get; }
    public AsyncCommand NewCommand { get; }

    protected override async Task LoadCoreAsync()
    {
        var selectedCustomerId = Customer?.Id;
        var customers = await Api.GetCustomersAsync();
        var archived = await Api.GetArchivedAsync(string.Empty);
        var workouts = await Api.GetWorkoutsAsync();
        var names = customers.Concat(archived).GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First().FullName);

        Customers.Clear();
        foreach (var customer in customers.Where(c => c.Status == CustomerStatuses.Active))
            Customers.Add(customer);
        Customer = Customers.FirstOrDefault(c => c.Id == selectedCustomerId);

        Items.Clear();
        foreach (var workout in workouts)
            Items.Add(new WorkoutRow(workout, names.GetValueOrDefault(workout.CustomerId, "Клиент в архиве")));

        if (_editingId.HasValue) Reset();
    }

    private bool CanSave() => Customer is not null
        && WorkoutTypes.Contains(WorkoutType ?? string.Empty)
        && Date is not null
        && TimeSpan.TryParse(Time, out var time)
        && time >= TimeSpan.Zero && time < TimeSpan.FromDays(1);

    private Task SaveAsync() => RunAsync(async () =>
    {
        if (Customer is null || string.IsNullOrWhiteSpace(WorkoutType)
            || !WorkoutTypes.Contains(WorkoutType)
            || Date is not { } date || !TimeSpan.TryParse(Time, out var time))
            throw new ApiException("Укажите клиента, вид тренировки, дату и время.");

        var scheduledAt = DateTime.SpecifyKind(date.Date.Add(time), DateTimeKind.Unspecified);
        var request = new WorkoutRequest(Customer.Id, WorkoutType, scheduledAt, _editingNotes,
            _editingId.HasValue ? _editingVersion : null);

        if (_editingId is Guid id)
        {
            await Api.UpdateWorkoutAsync(id, request);
            Reset();
            await RefreshAfterAsync("Изменения тренировки сохранены.");
        }
        else
        {
            await Api.CreateWorkoutAsync(request);
            var name = Customer.FullName;
            Reset();
            await RefreshAfterAsync($"Тренировка для клиента {name} запланирована.");
        }
    });

    private Task EditAsync()
    {
        if (Selected is not { Workout.Status: WorkoutStatuses.Scheduled } row)
            return Task.CompletedTask;
        _editingId = row.Workout.Id;
        _editingVersion = row.Workout.Version;
        _editingNotes = row.Workout.Notes; // Сохраняем старое примечание, хотя поле больше не показывается в интерфейсе.
        Customer = Customers.FirstOrDefault(c => c.Id == row.Workout.CustomerId);
        if (!WorkoutTypes.Contains(row.Workout.WorkoutType))
            WorkoutTypes.Add(row.Workout.WorkoutType); // Поддержка ранее сохранённых пользовательских значений.
        WorkoutType = row.Workout.WorkoutType;
        Date = row.Workout.ScheduledAt.Date;
        Time = row.Workout.ScheduledAt.ToString("HH:mm");
        Raise(nameof(IsEditing));
        Raise(nameof(SaveText));
        Info("Изменение запланированной тренировки. Сохранение проверит версию записи.");
        return Task.CompletedTask;
    }

    private Task CompleteAsync() => RunAsync(async () =>
    {
        if (Selected is not { } row) return;
        if (!Confirm($"Отметить тренировку «{row.Workout.WorkoutType}» для клиента {row.CustomerName} как проведённую?")) return;
        await Api.CompleteWorkoutAsync(row.Workout.Id, row.Workout.Version);
        Reset();
        await RefreshAfterAsync("Тренировка отмечена как проведённая.");
    });

    private Task CancelAsync() => RunAsync(async () =>
    {
        if (Selected is not { } row) return;
        if (!Confirm($"Отменить тренировку «{row.Workout.WorkoutType}» для клиента {row.CustomerName}?")) return;
        await Api.CancelWorkoutAsync(row.Workout.Id, row.Workout.Version);
        Reset();
        await RefreshAfterAsync("Тренировка отменена.");
    });

    private void Reset()
    {
        _editingId = null;
        _editingVersion = null;
        _editingNotes = null;
        Selected = null;
        Customer = null;
        WorkoutType = null;
        Date = ClubRules.Today;
        Time = "09:00";
        Raise(nameof(IsEditing));
        Raise(nameof(SaveText));
        InvalidateCommands();
    }

    private void InvalidateCommands()
    {
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }
}
