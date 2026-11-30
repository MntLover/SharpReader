using Avalonia.Controls;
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
