using System.Windows;
using FitnessClub.Desktop.ViewModels;

namespace FitnessClub.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        var vm = new MainViewModel();
        DataContext = vm;
        Loaded += async (_, _) => await vm.InitAsync();
    }
}
