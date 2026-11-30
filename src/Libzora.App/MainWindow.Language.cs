using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Libzora.Core;

namespace Libzora;

/// <summary>
/// Shared helpers for the interface-language selectors. Both the settings
/// row and the onboarding picker list the same shipped languages in a stable
/// order, so selection always goes through the item tag instead of an index.
/// </summary>
public partial class MainWindow
{
    private void RefreshLanguageSelectors()
    {
        var suppressAutoSave = _suppressAppSettingsAutoSave;
        var updatingOnboarding = _onboardingUpdatingLanguage;
        _suppressAppSettingsAutoSave = true;
        _onboardingUpdatingLanguage = true;
        try
        {
            SelectLanguageItem(UiLanguageBox, UiText.CurrentLanguage);
            SelectLanguageItem(OnboardingLanguageBox, UiText.CurrentLanguage);
        }
        finally
        {
            _suppressAppSettingsAutoSave = suppressAutoSave;
            _onboardingUpdatingLanguage = updatingOnboarding;
        }
    }

    /// <summary>
    /// ComboBox snapshots the selected item's Content into SelectionBoxItem
    /// when the selection changes. The language switch updates the item Content
    /// in place through DynamicResource bindings, so the closed selectors must
    /// re-read it explicitly; otherwise they keep showing the previous language
    /// until the user picks an option again.
    /// </summary>
    private void RefreshLocalizedComboBoxLabels()
    {
        // ResourceInclude swaps notify the selected ComboBoxItems on the
        // dispatcher, after MainWindowLanguageChanged has already run. Read
        // their new Content once that pass settles.
        Dispatcher.UIThread.Post(() =>
        {
            // Settings pages are created up front but only become visual when
            // opened, so walk the logical tree to reach their selectors too.
            foreach (var selector in this.GetLogicalDescendants().OfType<LocalizedComboBox>())
                selector.RefreshSelectionBoxItem();
        }, DispatcherPriority.Loaded);
    }

    private static void SelectLanguageItem(ComboBox box, string? language)
    {
        var normalized = UiText.NormalizeLanguage(language);
        foreach (var item in box.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag?.ToString(), normalized, StringComparison.Ordinal))
            {
                box.SelectedItem = item;
                return;
            }
        }

        box.SelectedIndex = 0;
    }
}
