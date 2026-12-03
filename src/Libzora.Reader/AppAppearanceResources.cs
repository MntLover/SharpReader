using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Libzora.Core;

namespace Libzora;

internal static class AppAppearanceResources
{
    // Code-built windows share these mutable brushes so existing progress
    // windows and status glyphs update with the rest of the application.
    public static IBrush GetBrush(string key) =>
        Application.Current?.Resources[key] as IBrush ?? Avalonia.Media.Brushes.Black;

    public static void Populate(IResourceDictionary resources, AppPalette palette)
    {
        Set("Paper", palette.Paper);
        Set("Sidebar", palette.Sidebar);
        Set("Panel", palette.Panel);
        Set("Ink", palette.Ink);
        Set("MutedInk", palette.Muted);
        Set("SubtleInk", palette.Subtle);
        Set("Hairline", palette.Hairline);
        // Notes book rows keep their separator quieter than ordinary hairlines;
        // the hover/selected line stays visible but no longer uses the darker
        // strong border.
        Set("NotesHairline", Blend(palette.Hairline, palette.Paper, 0.65));
        Set("NotesEmphasis", Blend(palette.StrongBorder, palette.Paper, 0.5));
        Set("SidebarIndicator", palette.StrongBorder);
        Set("CardBorder", palette.StrongBorder);
        Set("StrongBorder", palette.StrongBorder);
        Set("SoftHover", palette.Hover);
        Set("Pressed", palette.Pressed);
        Set("Cover", palette.Cover);
        Set("Accent", palette.Accent);
        Set("AccentHover", palette.AccentHover);
        Set("AccentPressed", palette.AccentPressed);
        Set("OnAccent", palette.OnAccent);
        Set("FocusRing", palette.Focus);
        var dark = palette.Paper.R < 90;
        Set("SidebarIcon", dark ? palette.Muted : Color.Parse("#404040"));
        Set("SidebarChevron", dark ? palette.Muted : Color.Parse("#606060"));
        Set("SidebarCount", dark ? palette.Subtle : Color.Parse("#858585"));
        Set("SidebarSelected", dark ? palette.Hover : Color.Parse("#F3F4F5"));
        Set("SidebarSelectedForeground", palette.Ink);
        Set("Success", Color.Parse(dark ? "#9BC797" : "#2E754D"));
        Set("Warning", Color.Parse(dark ? "#E2C178" : "#8D6400"));
        Set("Danger", Color.Parse(dark ? "#EAA59B" : "#A7342F"));
        Set("ReadingMaterialLocalInk", Color.Parse(dark ? "#B6D7FF" : "#194C86"));
        Set("ReadingMaterialLocalFill", Color.Parse(dark ? "#263D58" : "#E5EFFB"));
        Set("ReadingMaterialDeviceInk", Color.Parse(dark ? "#F7D49A" : "#754506"));
        Set("ReadingMaterialDeviceFill", Color.Parse(dark ? "#4D3722" : "#FAECD4"));
        resources["CardHoverShadow"] = new BoxShadows(new BoxShadow
        {
            IsInset = true, Spread = 1, Color = palette.Ink
        });

        foreach (var key in new[] { "SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorLight2",
                     "SystemAccentColorLight3", "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3" })
            resources[key] = palette.Accent;

        Brushes(palette.Paper,
            "MenuFlyoutPresenterBackground", "MenuFlyoutItemBackground", "MenuFlyoutItemBackgroundDisabled",
            "ComboBoxItemBackground",
            "ComboBoxBackground", "ComboBoxBackgroundPointerOver", "ComboBoxBackgroundPressed",
            "ComboBoxBackgroundUnfocused", "ComboBoxDropDownBackground",
            "TextControlBackground", "TextControlBackgroundFocused", "TextControlBackgroundPointerOver");
        Brushes(palette.Ink,
            "MenuFlyoutPresenterBorderBrush", "MenuFlyoutItemForeground", "MenuFlyoutItemForegroundPressed",
            "MenuFlyoutSubItemChevron", "MenuFlyoutSubItemChevronPressed", "MenuFlyoutSubItemChevronSubMenuOpened",
            "MenuFlyoutItemKeyboardAcceleratorTextForeground", "MenuFlyoutItemKeyboardAcceleratorTextForegroundPressed",
            "ComboBoxItemForeground", "ComboBoxItemForegroundPressed", "ComboBoxItemBorderBrushPressed",
            "ComboBoxItemBorderBrushPointerOver", "ComboBoxItemBorderBrushSelected", "ComboBoxItemBorderBrushSelectedPressed",
            "ComboBoxItemBorderBrushSelectedPointerOver", "ComboBoxBackgroundBorderBrushFocused",
            "ComboBoxBackgroundBorderBrushUnfocused", "ComboBoxForeground", "ComboBoxForegroundFocused",
            "ComboBoxForegroundFocusedPressed", "ComboBoxPlaceHolderForegroundFocusedPressed", "ComboBoxBorderBrush",
            "ComboBoxBorderBrushPointerOver", "ComboBoxBorderBrushPressed", "ComboBoxDropDownGlyphForeground",
            "ComboBoxDropDownGlyphForegroundFocused", "ComboBoxDropDownGlyphForegroundFocusedPressed", "ComboBoxDropDownBorderBrush",
            "LibzoraScrollBarArrowBrush", "TextControlForeground", "TextControlForegroundFocused", "TextControlForegroundPointerOver");
        Brushes(palette.Accent,
            "MenuFlyoutItemBackgroundPointerOver", "ComboBoxItemBackgroundPointerOver", "ComboBoxItemBackgroundSelected",
            "ComboBoxItemBackgroundSelectedPressed", "ComboBoxItemBackgroundSelectedPointerOver",
            "TextControlBorderBrushFocused", "LibzoraScrollBarButtonPointerOverBrush", "LibzoraScrollBarButtonPressedBrush",
            "LibzoraScrollBarButtonPointerOverBorderBrush", "LibzoraScrollBarButtonPressedBorderBrush",
            "SliderTrackValueFill", "SliderTrackValueFillPointerOver", "SliderTrackValueFillPressed",
            "SliderThumbBackground", "SliderThumbBackgroundPointerOver", "SliderThumbBackgroundPressed");
        Brushes(palette.Focus,
            "TextControlBorderBrushFocused", "ComboBoxBackgroundBorderBrushFocused", "FocusVisualPrimaryBrush");
        Brushes(palette.OnAccent,
            "MenuFlyoutItemForegroundPointerOver", "MenuFlyoutSubItemChevronPointerOver",
            "MenuFlyoutItemKeyboardAcceleratorTextForegroundPointerOver", "ComboBoxItemForegroundPointerOver",
            "ComboBoxItemForegroundSelected", "ComboBoxItemForegroundSelectedPressed", "ComboBoxItemForegroundSelectedPointerOver",
            "LibzoraScrollBarArrowPointerOverBrush", "LibzoraScrollBarArrowPressedBrush");
        Brushes(palette.Pressed, "MenuFlyoutItemBackgroundPressed", "ComboBoxItemBackgroundPressed");
        Brushes(palette.Hover,
            "ComboBoxItemBackgroundDisabled", "ComboBoxItemBackgroundSelectedDisabled",
            "ComboBoxBackgroundDisabled", "TextControlBackgroundDisabled");
        Brushes(palette.Muted,
            "MenuFlyoutItemForegroundDisabled", "MenuFlyoutSubItemChevronDisabled", "MenuFlyoutItemKeyboardAcceleratorTextForegroundDisabled",
            "ComboBoxItemForegroundDisabled", "ComboBoxItemForegroundSelectedDisabled", "ComboBoxForegroundDisabled",
            "ComboBoxPlaceHolderForeground", "ComboBoxDropDownGlyphForegroundDisabled", "TextControlForegroundDisabled",
            "TextControlPlaceholderForeground", "TextControlPlaceholderForegroundFocused", "TextControlPlaceholderForegroundPointerOver",
            "TextControlPlaceholderForegroundDisabled", "LibzoraScrollBarArrowDisabledBrush");
        Brushes(palette.StrongBorder,
            "ComboBoxItemBorderBrushDisabled", "ComboBoxItemBorderBrushSelectedDisabled", "ComboBoxBorderBrushDisabled",
            "LibzoraScrollBarThumbBrush", "LibzoraScrollBarThumbDisabledBrush");
        Brushes(palette.Muted, "LibzoraScrollBarThumbPointerOverBrush", "LibzoraScrollBarThumbPressedBrush");
        Brushes(palette.Hairline,
            "SliderTrackFill", "SliderTrackFillPointerOver", "SliderTrackFillPressed", "SliderTrackValueFillDisabled",
            "SliderThumbBackgroundDisabled", "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushDisabled");

        void Set(string name, Color color)
        {
            resources[name + "Color"] = color;
            SetBrush(name + "Brush", color);
        }

        void Brushes(Color color, params string[] keys)
        {
            foreach (var key in keys) SetBrush(key, color);
        }

        void SetBrush(string key, Color color)
        {
            if (resources.TryGetValue(key, out var existing) && existing is SolidColorBrush brush)
                brush.Color = color;
            else
                resources[key] = new SolidColorBrush(color);
        }

        static Color Blend(Color color, Color paper, double amount) => Color.FromArgb(
            color.A,
            (byte)Math.Round(color.R + (paper.R - color.R) * amount),
            (byte)Math.Round(color.G + (paper.G - color.G) * amount),
            (byte)Math.Round(color.B + (paper.B - color.B) * amount));
    }
}
