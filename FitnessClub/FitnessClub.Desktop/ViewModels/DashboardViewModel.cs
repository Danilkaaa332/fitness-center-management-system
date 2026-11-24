using FitnessClub.Contracts;
using FitnessClub.Desktop.Services;

namespace FitnessClub.Desktop.ViewModels;

public class DashboardViewModel(ApiClient api) : PageViewModel(api)
{
    private SummaryReportDto? _summary;
    public SummaryReportDto? Summary { get => _summary; private set => Set(ref _summary, value); }

    public string Today => DateTime.Today.ToString("dddd, d MMMM yyyy");

    public override Task LoadAsync() => RunAsync(async () => Summary = await Api.GetSummaryAsync());
}
