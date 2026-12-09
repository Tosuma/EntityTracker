using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace EntityTracker.Wpf.Views;

public partial class HelpView : UserControl
{
    public HelpView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                HelpTopicList.SelectedIndex = 0;
                HelpArticleScrollViewer.ScrollToTop();
            }
        };
    }

    private void OnInlineParagraphLoaded(object sender, RoutedEventArgs e)
    {
        var paragraph = (TextBlock)sender;
        // Read the complete sentence, including the text inside each embedded element.
        string text = string.Concat(paragraph.Inlines.Select(inline => inline switch
        {
            Run run => run.Text,
            InlineUIContainer { Child: ContentControl { Content: string code } } => code,
            _ => string.Empty
        }));
        AutomationProperties.SetName(paragraph, text);
    }

    private void OnTopicSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        HelpArticleScrollViewer?.ScrollToTop();

    private void OnTopicPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None)
            return;

        switch (e.Key)
        {
            case Key.PageUp:
                HelpArticleScrollViewer.PageUp();
                break;
            case Key.PageDown:
                HelpArticleScrollViewer.PageDown();
                break;
            default:
                return;
        }

        e.Handled = true;
    }
}
