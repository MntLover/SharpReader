using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Libzora.Core;
using Libzora.Infrastructure;
using Libzora.TestFixtures;
using Xunit;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Theory]
    [InlineData("invalid_registration_code", "注册验证码不正确")]
    [InlineData("registration_expired", "注册验证已过期")]
    [InlineData("email_rate_limited", "等待冷却")]
    [InlineData("registration_pending_limit", "待验证的注册过多")]
    [InlineData("registration_already_completed", "注册已完成")]
    public Task RegistrationPendingCanShowErrorsResendAndReturnToEditableDetails(string errorCode, string message) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        using var handler = new AccountHttpHandler(); using var http = new HttpClient(handler);
        using var service = new AccountService(scope.Paths, new AccountTestProtector(), http);
        var page = new AccountCenterView(service, registrationAvailable: true);
        T Get<T>(string name) where T : Control => page.FindControl<T>(name)!;
        void Click(string name) => Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        try
        {
            MountAccountCenter(scope, page);
            await Until(() => Get<Button>("SubmitButton").IsEnabled);
            Assert.DoesNotContain("注册暂未上线", Get<TextBlock>("AccountPageSubtitle").Text);
            Get<ComboBox>("ModeBox").SelectedIndex = 1;
            Fill("reader@example.invalid"); Click("SubmitButton");
            await Until(() => Get<StackPanel>("RegistrationCodePanel").IsVisible && Get<Button>("RegistrationConfirmButton").IsEnabled);
            Assert.False((await service.GetStatusAsync()).IsLoggedIn);
            Assert.False(Get<StackPanel>("LoginPasswordPanel").IsVisible);
            Assert.Contains("秒后", Get<Button>("RegistrationResendButton").Content!.ToString());
            Click("RegistrationResendButton"); Assert.Equal(0, handler.ResendRequests);
            handler.NextRegistrationError = errorCode;
            Get<TextBox>("RegistrationCodeBox").Text = AccountHttpHandler.RegistrationCode;
            Click("RegistrationConfirmButton");
            await Until(() => Get<Button>("RegistrationConfirmButton").IsEnabled && Get<TextBlock>("StatusText").Text!.Contains(message));
            Assert.False((await service.GetStatusAsync()).IsLoggedIn);
            var progress = (AccountRegistrationProgress)typeof(AccountCenterView).GetField("_registration", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            progress.Update(progress.Pending!, DateTimeOffset.UtcNow.AddSeconds(-61));
            Click("RegistrationResendButton");
            await Until(() => handler.ResendRequests == 1 && Get<Button>("RegistrationBackButton").IsEnabled);
            Assert.False(Get<Button>("RegistrationResendButton").IsEnabled);
            Assert.False((await service.GetStatusAsync()).IsLoggedIn);
            Click("RegistrationBackButton");
            Assert.False(Get<StackPanel>("RegistrationCodePanel").IsVisible);
            Assert.True(Get<StackPanel>("RegistrationEmailPanel").IsVisible);
            Assert.Equal("test_reader", Get<TextBox>("UsernameBox").Text);
            Assert.Equal("", Get<TextBox>("PasswordBox").Text);
            Fill("changed@example.invalid"); Click("SubmitButton");
            await Until(() => Get<StackPanel>("RegistrationCodePanel").IsVisible && Get<Button>("RegistrationConfirmButton").IsEnabled);
            Get<TextBox>("RegistrationCodeBox").Text = AccountHttpHandler.RegistrationCode;
            Click("RegistrationConfirmButton");
            await Until(() => Get<StackPanel>("AccountPanel").IsVisible && Get<Button>("SignOutButton").IsEnabled);
            Assert.Equal("changed@example.invalid", (await service.GetStatusAsync()).User!.Email);
            Assert.True((await service.GetStatusAsync()).User!.EmailVerified);
        }
        finally { UnmountAccountCenter(scope, page); }
        void Fill(string email)
        {
            Get<TextBox>("UsernameBox").Text = "test_reader"; Get<TextBox>("RegistrationEmailBox").Text = email;
            Get<TextBox>("PasswordBox").Text = AccountHttpHandler.TestPassword;
            Get<TextBox>("ConfirmPasswordBox").Text = AccountHttpHandler.TestPassword;
        }
    });
}
