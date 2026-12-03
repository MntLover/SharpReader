using System.Reflection;
using Avalonia.Controls;
using Libzora.Core;
using Libzora.Infrastructure;
using Libzora.Mobile.Views;
using Libzora.TestFixtures;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Libzora.Mobile.Tests;

public sealed partial class AccountAndReadingDataTests
{
    [Theory]
    [InlineData("invalid_registration_code", "注册验证码不正确")]
    [InlineData("registration_expired", "注册验证已过期")]
    [InlineData("email_rate_limited", "等待冷却")]
    [InlineData("registration_pending_limit", "待验证的注册过多")]
    [InlineData("registration_already_completed", "注册已完成")]
    public Task PendingRegistrationOnlyLogsInAfterConfirmAndSupportsEditingAndCooldown(string errorCode, string message) => session.Session.Dispatch(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "libzora-mobile-registration-" + Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(root); var protector = new TestProtector();
        using var handler = new AccountHttpHandler(); using var http = new HttpClient(handler);
        using var accounts = new AccountService(paths, protector, http);
        var services = Services(paths, protector); using var modules = MobileComposition.Create(services);
        var shell = new MobileShell(modules, services, new MobilePreferencesStore(paths));
        var page = new AccountPage(accounts, shell, registrationAvailable: true);
        var window = new Window { Width = 411, Height = 880, Content = page };
        T Get<T>(string name) where T : Control => page.FindControl<T>(name)!;
        try
        {
            window.Show(); await Until(() => Get<Button>("SubmitButton").IsEnabled);
            Click(Get<Button>("RegisterModeButton"));
            Fill("reader@example.invalid"); Click(Get<Button>("SubmitButton"));
            await Until(() => Get<StackPanel>("RegistrationCodePanel").IsVisible && Get<Button>("RegistrationConfirmButton").IsEnabled);
            Assert.False((await accounts.GetStatusAsync()).IsLoggedIn);
            Assert.Contains("秒后", Get<Button>("RegistrationResendButton").Content!.ToString());
            Click(Get<Button>("RegistrationResendButton")); Assert.Equal(0, handler.ResendRequests);
            handler.NextRegistrationError = errorCode;
            Get<TextBox>("RegistrationCodeBox").Text = AccountHttpHandler.RegistrationCode;
            Click(Get<Button>("RegistrationConfirmButton"));
            await Until(() => Get<Button>("RegistrationConfirmButton").IsEnabled && Get<TextBlock>("StatusText").Text!.Contains(message));
            Assert.False((await accounts.GetStatusAsync()).IsLoggedIn);
            var progress = (AccountRegistrationProgress)typeof(AccountPage).GetField("_registration", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            progress.Update(progress.Pending!, DateTimeOffset.UtcNow.AddSeconds(-61));
            Click(Get<Button>("RegistrationResendButton"));
            await Until(() => handler.ResendRequests == 1 && Get<Button>("RegistrationBackButton").IsEnabled);
            Assert.False(Get<Button>("RegistrationResendButton").IsEnabled);
            Click(Get<Button>("RegistrationBackButton"));
            Assert.False(Get<StackPanel>("RegistrationCodePanel").IsVisible);
            Assert.True(Get<StackPanel>("RegistrationEmailPanel").IsVisible);
            Assert.Equal("test_reader", Get<TextBox>("UsernameBox").Text);
            Assert.Equal("", Get<TextBox>("PasswordBox").Text);
            Fill("changed@example.invalid"); Click(Get<Button>("SubmitButton"));
            await Until(() => Get<StackPanel>("RegistrationCodePanel").IsVisible && Get<Button>("RegistrationConfirmButton").IsEnabled);
            Get<TextBox>("RegistrationCodeBox").Text = AccountHttpHandler.RegistrationCode;
            Click(Get<Button>("RegistrationConfirmButton"));
            await Until(() => Get<StackPanel>("AccountPanel").IsVisible && Get<Button>("SignOutButton").IsEnabled);
            Assert.Equal("changed@example.invalid", (await accounts.GetStatusAsync()).User!.Email);
            Assert.True((await accounts.GetStatusAsync()).User!.EmailVerified);
        }
        finally { page.OnClosed(); window.Close(); SqliteConnection.ClearAllPools(); if (Directory.Exists(root)) Directory.Delete(root, true); }
        return true;
        void Fill(string email)
        {
            Get<TextBox>("UsernameBox").Text = "test_reader"; Get<TextBox>("RegistrationEmailBox").Text = email;
            Get<TextBox>("PasswordBox").Text = AccountHttpHandler.TestPassword;
            Get<TextBox>("ConfirmPasswordBox").Text = AccountHttpHandler.TestPassword;
        }
    }, CancellationToken.None);
}
