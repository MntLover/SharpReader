using Avalonia.Controls;

namespace Libzora;

/// <summary>
/// A ComboBox whose closed-state label follows the active UI language.
/// Avalonia copies the selected item's content into
/// <see cref="ComboBox.SelectionBoxItem"/> when the selection changes and has
/// no subscription for later content changes. A language switch updates the
/// ComboBoxItem's <c>DynamicResource</c> content in place, so the open list is
/// correct while the closed selector keeps the previous language. Refreshing
/// after the catalogs switch re-reads the current content without cycling the
/// selection (which would raise SelectionChanged and its side effects).
/// </summary>
public sealed class LocalizedComboBox : ComboBox
{
    // Use the ComboBox control theme instead of looking for a theme keyed to
    // this derived type, which does not exist.
    protected override Type StyleKeyOverride => typeof(ComboBox);

    public void RefreshSelectionBoxItem()
    {
        if (SelectedItem is ComboBoxItem { Content: string content })
            SelectionBoxItem = content;
    }
}
