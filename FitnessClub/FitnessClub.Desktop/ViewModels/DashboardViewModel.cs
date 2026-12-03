using FitnessClub.Contracts;
using FitnessClub.Desktop.Services;

namespace FitnessClub.Desktop.ViewModels;

public class DashboardViewModel : PageViewModel
{
    private SummaryReportDto? _summary;
    private PeriodReportDto? _period;
    private DateTime? _from = new DateTime(ClubRules.Today.Year, ClubRules.Today.Month, 1), _to = ClubRules.Today;
    public DashboardViewModel(ApiClient api) : base(api)
    {
        ReportCommand = new AsyncCommand(() => RunAsync(LoadPeriodAsync));
    }
    public string Today => ClubRules.Today.ToString("dddd, d MMMM yyyy");
    public SummaryReportDto? Summary { get => _summary; private set => Set(ref _summary, value); }
    public PeriodReportDto? Period { get => _period; private set => Set(ref _period, value); }
    public DateTime? From { get => _from; set { if (Set(ref _from, value)) Period = null; } }
    public DateTime? To { get => _to; set { if (Set(ref _to, value)) Period = null; } }
    public AsyncCommand ReportCommand { get; }
    protected override async Task LoadCoreAsync() { Summary = await Api.GetSummaryAsync(); await LoadPeriodAsync(); }
    private async Task LoadPeriodAsync()
    {
        if (From is not { } from || To is not { } to || from > to) throw new ApiException("Укажите обе даты в правильном порядке.");
        var result = await Api.PeriodAsync(from, to);
        if (From == from && To == to) Period = result;
    }
}
