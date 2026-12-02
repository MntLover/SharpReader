using Avalonia.Controls;
using Avalonia.Interactivity;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Fact]
    public Task StorageSettingsShowsUsageAndRequiresConfirmationBeforeClearing() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        Directory.CreateDirectory(scope.Paths.ReaderCache);
        var cache = Path.Combine(scope.Paths.ReaderCache, "example.cache");
        await File.WriteAllBytesAsync(cache, new byte[50]);
        scope.Call("OpenSettingsExpander", "Data", scope.Get<Expander>("SettingsStorageUsageExpander"));
        var clear = scope.Get<Button>("StorageUsageClearButton");
        await Until(() => clear.IsEnabled);
        Assert.NotEqual("—", scope.Get<TextBlock>("StorageUsageClearableText").Text);
        Assert.Equal(6, scope.Get<StackPanel>("StorageUsageRows").Children.Count);
        await Render();
        Capture(scope.Window, "settings-storage-usage");

        clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => scope.Get<Control>("ConfirmationOverlay").IsVisible);
        Assert.True(File.Exists(cache));
        scope.Get<Button>("ConfirmationCancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => !scope.Get<Control>("ConfirmationOverlay").IsVisible
                          && scope.Field<TaskCompletionSource<bool>?>("_confirmationCompletion") is null);
        Assert.True(File.Exists(cache));

        clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => scope.Get<Control>("ConfirmationOverlay").IsVisible);
        scope.Get<Button>("ConfirmationOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => !File.Exists(cache) && !scope.Field<bool>("_storageUsageBusy"));
    });
}
