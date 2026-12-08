using System.Windows.Controls;

namespace EntityTracker.Wpf.Views;

public partial class HelpView : UserControl
{
    public HelpView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
                HelpTopicList.SelectedIndex = 0;
        };
    }
}
