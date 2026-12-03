using System.Windows;
using System.Windows.Controls;
using FitnessClub.Desktop.ViewModels;

namespace FitnessClub.Desktop.Views;

public partial class ManagementView : UserControl
{
    public ManagementView() => InitializeComponent();
    private void EmployeeChanged(object sender, SelectionChangedEventArgs e) => Password?.Clear();
    private void NewEmployee(object sender, RoutedEventArgs e)
    {
        Password.Clear();
        ((ManagementViewModel)DataContext).NewEmployee();
    }
    private async void SaveEmployee(object sender, RoutedEventArgs e)
    {
        SaveStaff.IsEnabled = false;
        try { await ((ManagementViewModel)DataContext).SaveEmployeeAsync(Password.Password); }
        finally { Password.Clear(); SaveStaff.IsEnabled = true; }
    }
}
