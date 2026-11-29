using Avalonia.Controls;
using Libzora.Infrastructure;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Fact]
    public Task KindleWebToggleDoesNotCreateUnrelatedExitPrompt() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        Assert.False(scope.Field<bool>("_s3SettingsDirty"));
        scope.Get<ToggleSwitch>("SendToKindleWebEnabledCheck").IsChecked = false;
        await Render();
        scope.Call("UpdateS3SettingsDraftState");
        Assert.False(scope.Field<bool>("_s3SettingsDirty"));
        scope.RequestQuit();
        await Until(() => !scope.Window.IsVisible);
        Assert.False((await new AppSettingsStore(scope.Paths).LoadAsync()).SendToKindleWebEnabled);
    });
}
