using System.Windows;
using System.Windows.Controls;

using EntityTracker.Wpf.Services;

namespace EntityTracker.Wpf.Views;

/// <summary>The approval a sync asks for before it deletes items from the shared repository.</summary>
public partial class OutboundDeletionApprovalDialog : UserControl
{
    public OutboundDeletionApprovalDialog() => InitializeComponent();

    private InAppDialogs? Dialogs => DataContext as InAppDialogs;

    private void OnOpened(object? sender, EventArgs e) =>
        Dialog.InitialFocus = Dialogs?.DeletionApproval is { RequiresTypedCount: true } ? TypedCountTextBox : CancelButton;

    private void OnApprove(object sender, RoutedEventArgs e) => Dialogs?.AnswerDeletionApproval(true);

    private void OnCancel(object? sender, EventArgs e) => Dialogs?.AnswerDeletionApproval(false);
}
