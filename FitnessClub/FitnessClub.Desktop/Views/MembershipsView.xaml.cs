using System.Windows.Controls;

namespace FitnessClub.Desktop.Views;

public partial class MembershipsView : UserControl
{
    public MembershipsView()
    {
        InitializeComponent();
        MembershipGrid.RowHeight = double.NaN;
    }
}
