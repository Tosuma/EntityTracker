using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;

using EntityTracker.Application;

namespace EntityTracker.Wpf.Controls;

/// <summary>Displays exact entity names inline while exposing the complete sentence for automation.</summary>
public sealed class EntityNameTextBlock : TextBlock
{
    public static readonly DependencyProperty EntityTextProperty = DependencyProperty.Register(
        nameof(EntityText), typeof(EntityNameText), typeof(EntityNameTextBlock), new PropertyMetadata(null, RefreshText));

    public static readonly DependencyProperty TrailingNoteProperty = DependencyProperty.Register(
        nameof(TrailingNote), typeof(string), typeof(EntityNameTextBlock), new PropertyMetadata(string.Empty, RefreshText));

    public EntityNameText? EntityText
    {
        get => (EntityNameText?)GetValue(EntityTextProperty);
        set => SetValue(EntityTextProperty, value);
    }

    public string TrailingNote
    {
        get => (string)GetValue(TrailingNoteProperty);
        set => SetValue(TrailingNoteProperty, value);
    }

    private static void RefreshText(DependencyObject target, DependencyPropertyChangedEventArgs args) =>
        ((EntityNameTextBlock)target).RenderInlines();

    private void RenderInlines()
    {
        Inlines.Clear();
        if (EntityText is { } text)
        {
            foreach (EntityNameTextPart part in text.Parts)
            {
                if (!part.IsEntityName)
                {
                    Inlines.Add(new Run(part.Text));
                    continue;
                }

                ContentControl code = new() { Content = part.Text };
                code.SetResourceReference(StyleProperty, "InlineCodeStyle");
                Inlines.Add(new InlineUIContainer(code) { BaselineAlignment = BaselineAlignment.Center });
            }
        }

        if (!string.IsNullOrEmpty(TrailingNote))
        {
            Run note = new(TrailingNote);
            note.SetResourceReference(TextElement.ForegroundProperty, "Brush.Text.Secondary");
            Inlines.Add(note);
        }

        AutomationProperties.SetName(this, (EntityText?.PlainText ?? string.Empty) + TrailingNote);
    }
}
