using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Libzora;

public partial class MainWindow
{
    // Metadata can contain embedded newlines/tabs. MaxLines alone hides the
    // next line without an ellipsis; flatten only the list's display binding.
    public static FuncValueConverter<string?, string?> LibrarySingleLineTextConverter { get; } =
        new(value => value is null ? null : Regex.Replace(value, @"\s+", " ").Trim());

    private void LibraryRowText_LayoutUpdated(object? sender, EventArgs e)
    {
        if (sender is not TextBlock text) return;

        // Read the arranged text layout, not a character limit or DesiredSize:
        // star columns change their available width when the window resizes.
        var trimmed = !string.IsNullOrWhiteSpace(text.Text)
            && text.TextLayout.TextLines.Any(line => line.HasCollapsed);
        if (!trimmed)
        {
            ToolTip.SetIsOpen(text, false);
            if (ToolTip.GetTip(text) is not null) ToolTip.SetTip(text, null);
            return;
        }

        var fullText = text.Tag as string ?? text.Text;
        if (ToolTip.GetTip(text) is TextBlock tip && tip.Text == fullText) return;
        ToolTip.SetTip(text, new TextBlock
        {
            Text = fullText,
            TextWrapping = TextWrapping.Wrap,
            // Do not inherit the row's single-line ellipsis in the popup.
            MaxLines = 0,
            TextTrimming = TextTrimming.None,
            MaxWidth = 480
        });
    }
}
