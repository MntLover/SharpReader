using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Libzora.Core;
using Libzora.Infrastructure;
using Libzora.TestFixtures;
using SkiaSharp;
using Xunit;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace Libzora.Ui.Tests;

public sealed partial class SettingsTests
{
    [Theory]
    [InlineData("free")]
    [InlineData("trial")]
    [InlineData("lifetime")]
    public Task AccountAvatarPlaceholderIsStrictlyCenteredAcrossTiers(string tier) => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Window.Width = 1024;
        scope.Window.Height = 664;
        using var handler = new MembershipHttpHandler
        {
            LifetimeFeatures = tier == "lifetime",
            ProExpiresAt = tier == "trial" ? DateTimeOffset.UtcNow.AddDays(7) : null
        };
        using var http = new HttpClient(handler);
        using var accounts = new AccountService(scope.Paths, new AccountTestProtector(), http);
        await accounts.SignInAsync(AccountService.DefaultServerUrl, handler.User.Username, MembershipHttpHandler.Password, email: handler.User.Email);
        var page = new AccountCenterView(accounts, new DeviceMembershipService(accounts));
        T Get<T>(string name) where T : Control => page.FindControl<T>(name)!;
        try
        {
            MountAccountCenter(scope, page);
            await Until(() => Get<StackPanel>("DeviceListPanel").Children.Count == 2 && Get<StackPanel>("MembershipPanel").IsEnabled);
            await Render();

            var border = Get<Border>("AvatarBorder");
            var icon = Get<ShapePath>("MembershipAvatarIcon");
            Assert.Equal(44, border.Bounds.Width, 1);
            Assert.Equal(44, border.Bounds.Height, 1);
            Assert.True(icon.IsVisible);

            var iconTopLeft = icon.TranslatePoint(default, border)!.Value;
            var iconCenter = new Point(iconTopLeft.X + icon.Bounds.Width / 2, iconTopLeft.Y + icon.Bounds.Height / 2);
            Assert.InRange(Math.Abs(iconCenter.X - 22.0), 0, 0.75);
            Assert.InRange(Math.Abs(iconCenter.Y - 22.0), 0, 0.75);

            using var frame = scope.Window.CaptureRenderedFrame()!;
            using var bitmap = DecodeBitmap(frame);
            var borderOrigin = border.TranslatePoint(default, scope.Window)!.Value;
            var innerLeft = (int)Math.Round(borderOrigin.X) + 2;
            var innerTop = (int)Math.Round(borderOrigin.Y) + 2;
            var innerRight = (int)Math.Round(borderOrigin.X + border.Bounds.Width) - 3;
            var innerBottom = (int)Math.Round(borderOrigin.Y + border.Bounds.Height) - 3;

            var bg = bitmap.GetPixel(innerLeft, innerTop);
            var (minX, minY, maxX, maxY, count) = MeasureForegroundBounds(bitmap, innerLeft, innerTop, innerRight, innerBottom, bg);
            Assert.True(count > 20, $"Expected visible avatar pixels for tier {tier}.");

            var drawnHeight = maxY - minY + 1;
            Assert.InRange(drawnHeight, 18, 26);

            var leftGap = minX - innerLeft;
            var rightGap = innerRight - maxX;
            var topGap = minY - innerTop;
            var bottomGap = innerBottom - maxY;
            Assert.True(Math.Abs(leftGap - rightGap) <= 1,
                $"Horizontal gap mismatch for tier {tier}: left={leftGap}, right={rightGap}, box=({minX}..{maxX}) in ({innerLeft}..{innerRight}).");
            Assert.True(Math.Abs(topGap - bottomGap) <= 1,
                $"Vertical gap mismatch for tier {tier}: top={topGap}, bottom={bottomGap}, box=({minY}..{maxY}) in ({innerTop}..{innerBottom}).");
        }
        finally { UnmountAccountCenter(scope, page); }
    });

    [Fact]
    public Task AccountAvatarPickerSelectsPersistsAcrossReloginAndRestartAndRestoresDefault() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Window.Width = 1024;
        scope.Window.Height = 664;
        using var handler1 = new MembershipHttpHandler { LifetimeFeatures = false };
        using var http1 = new HttpClient(handler1);
        using var accounts1 = new AccountService(scope.Paths, new AccountTestProtector(), http1);
        await accounts1.SelectRegionAsync(AccountRegion.International);
        await accounts1.SignInAsync(AccountService.DefaultServerUrl, handler1.User.Username, MembershipHttpHandler.Password, email: handler1.User.Email);

        var page = new AccountCenterView(accounts1, new DeviceMembershipService(accounts1));
        T Get<T>(string name) where T : Control => page.FindControl<T>(name)!;
        try
        {
            MountAccountCenter(scope, page);
            await Until(() => Get<StackPanel>("DeviceListPanel").Children.Count == 2 && Get<StackPanel>("MembershipPanel").IsEnabled);

            var trigger = Get<Button>("AvatarPickerButton");
            Assert.True(Get<ShapePath>("MembershipAvatarIcon").IsVisible);
            Assert.False(Get<AccountTreeAvatarView>("SelectedAvatarArtwork").IsVisible);

            trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => page.AvatarPickerFlyout?.IsOpen == true);
            await Render();

            var panel = (Border)page.AvatarPickerFlyout!.Content!;
            var grid = FindByName<UniformGrid>(panel, "AvatarOptionsGrid");
            Assert.Equal(12, grid.Children.Count);
            var expectedIds = new[] { "pine", "camphor", "maple", "willow", "ginkgo", "cypress", "sakura", "bamboo", "palm", "plum", "birch", "baobab" };
            Assert.Equal(expectedIds, grid.Children.OfType<Button>().Select(b => (string)b.Tag!));
            var resetButton = FindByName<Button>(panel, "AvatarResetButton");
            Assert.False(resetButton.IsEnabled);

            // Esc closes picker and returns focus to the avatar trigger.
            panel.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            await Until(() => page.AvatarPickerFlyout?.IsOpen == false);
            await Render();

            // Reopen and verify light dismiss on outside click.
            trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => page.AvatarPickerFlyout?.IsOpen == true);
            await Render();
            scope.Window.MouseDown(new Point(8, 8), MouseButton.Left);
            scope.Window.MouseUp(new Point(8, 8), MouseButton.Left);
            await Until(() => page.AvatarPickerFlyout?.IsOpen == false);

            // Open and choose ginkgo; verify zero server calls are made.
            var requestsBeforeSelect = handler1.RequestedActions.ToArray();
            trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => page.AvatarPickerFlyout?.IsOpen == true);
            await Render();
            FindByName<Button>(panel, "AvatarOption_ginkgo").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await page.PendingAvatarOperation;
            await Until(() => page.AvatarPickerFlyout?.IsOpen == false);
            await Render();

            Assert.Equal("ginkgo", page.SelectedAvatarId);
            Assert.False(Get<ShapePath>("MembershipAvatarIcon").IsVisible);
            var artwork = Get<AccountTreeAvatarView>("SelectedAvatarArtwork");
            Assert.True(artwork.IsVisible);
            Assert.Equal("ginkgo", artwork.AvatarId);
            Assert.Equal(requestsBeforeSelect, handler1.RequestedActions);

            var border = Get<Border>("AvatarBorder");
            var artOrigin = artwork.TranslatePoint(default, border)!.Value;
            Assert.InRange(Math.Abs((artOrigin.X + artwork.Bounds.Width / 2) - 22.0), 0, 0.5);
            Assert.InRange(Math.Abs((artOrigin.Y + artwork.Bounds.Height / 2) - 22.0), 0, 0.5);

            // Refreshing server membership keeps the selected local tree avatar.
            await page.RefreshAsync();
            Assert.Equal("ginkgo", page.SelectedAvatarId);
            Assert.True(artwork.IsVisible);

            // Sign out restores default placeholder; signing back in restores ginkgo.
            Get<Button>("SignOutButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => Get<StackPanel>("SignInPanel").IsVisible && Get<Button>("SubmitButton").IsEnabled);
            Assert.Null(page.SelectedAvatarId);
            Assert.True(Get<ShapePath>("MembershipAvatarIcon").IsVisible);
            Assert.False(artwork.IsVisible);

            Get<TextBox>("UsernameBox").Text = handler1.User.Username;
            Get<TextBox>("PasswordBox").Text = MembershipHttpHandler.Password;
            Get<Button>("SubmitButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => Get<StackPanel>("DeviceListPanel").Children.Count == 2 && Get<StackPanel>("MembershipPanel").IsEnabled);
            await page.PendingAvatarOperation;
            Assert.Equal("ginkgo", page.SelectedAvatarId);
            Assert.Equal("ginkgo", artwork.AvatarId);
            Assert.True(artwork.IsVisible);

            // Simulate app restart with a fresh AccountService + AccountCenterView.
            UnmountAccountCenter(scope, page);
            using var restartedAccounts = new AccountService(scope.Paths, new AccountTestProtector(), http1);
            page = new AccountCenterView(restartedAccounts, new DeviceMembershipService(restartedAccounts));
            MountAccountCenter(scope, page);
            await Until(() => Get<StackPanel>("DeviceListPanel").Children.Count == 2 && Get<StackPanel>("MembershipPanel").IsEnabled);
            await page.PendingAvatarOperation;
            Assert.Equal("ginkgo", page.SelectedAvatarId);
            Assert.True(Get<AccountTreeAvatarView>("SelectedAvatarArtwork").IsVisible);

            // Sign out and sign in as a second distinct user: avatars stay isolated per user ID.
            Get<Button>("SignOutButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => Get<StackPanel>("SignInPanel").IsVisible && Get<Button>("SubmitButton").IsEnabled);
            using var handler2 = new MembershipHttpHandler { LifetimeFeatures = false };
            using var http2 = new HttpClient(handler2);
            using var accounts2 = new AccountService(scope.Paths, new AccountTestProtector(), http2);
            await accounts2.SelectRegionAsync(AccountRegion.International);
            await accounts2.SignInAsync(AccountService.DefaultServerUrl, handler2.User.Username, MembershipHttpHandler.Password);

            UnmountAccountCenter(scope, page);
            page = new AccountCenterView(accounts2, new DeviceMembershipService(accounts2));
            MountAccountCenter(scope, page);
            await Until(() => Get<StackPanel>("DeviceListPanel").Children.Count == 2 && Get<StackPanel>("MembershipPanel").IsEnabled);
            await page.PendingAvatarOperation;
            Assert.Null(page.SelectedAvatarId);
            Assert.True(Get<ShapePath>("MembershipAvatarIcon").IsVisible);

            Get<Button>("AvatarPickerButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => page.AvatarPickerFlyout?.IsOpen == true);
            await Render();
            FindByName<Button>((Border)page.AvatarPickerFlyout!.Content!, "AvatarOption_maple").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await page.PendingAvatarOperation;
            Assert.Equal("maple", page.SelectedAvatarId);
            Get<Button>("SignOutButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => Get<StackPanel>("SignInPanel").IsVisible && Get<Button>("SubmitButton").IsEnabled);

            // Verify China region does not read International user 1's selection.
            using var chinaAccounts = new AccountService(scope.Paths, new AccountTestProtector(), http1);
            await chinaAccounts.SelectRegionAsync(AccountRegion.China);
            await chinaAccounts.SignInAsync(AccountRegions.DefaultServerUrl(AccountRegion.China), handler1.User.Username, MembershipHttpHandler.Password);
            UnmountAccountCenter(scope, page);
            page = new AccountCenterView(chinaAccounts, new DeviceMembershipService(chinaAccounts));
            MountAccountCenter(scope, page);
            await Until(() => Get<StackPanel>("DeviceListPanel").Children.Count == 2 && Get<StackPanel>("MembershipPanel").IsEnabled);
            await page.PendingAvatarOperation;
            Assert.Null(page.SelectedAvatarId);

            // Switch back to International, sign in as User 1 (-> ginkgo), and test "Restore default".
            Get<ComboBox>("RegionBox").SelectedIndex = (int)AccountRegion.International;
            await Until(() => Get<StackPanel>("SignInPanel").IsVisible && Get<Button>("SubmitButton").IsEnabled);
            Get<TextBox>("UsernameBox").Text = handler1.User.Username;
            Get<TextBox>("PasswordBox").Text = MembershipHttpHandler.Password;
            Get<Button>("SubmitButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => Get<StackPanel>("DeviceListPanel").Children.Count == 2 && Get<StackPanel>("MembershipPanel").IsEnabled);
            await page.PendingAvatarOperation;
            Assert.Equal("ginkgo", page.SelectedAvatarId);

            Get<Button>("AvatarPickerButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => page.AvatarPickerFlyout?.IsOpen == true);
            await Render();
            panel = (Border)page.AvatarPickerFlyout!.Content!;
            Assert.Contains("selected", FindByName<Button>(panel, "AvatarOption_ginkgo").Classes);
            resetButton = FindByName<Button>(panel, "AvatarResetButton");
            Assert.True(resetButton.IsEnabled);
            var requestsBeforeReset = handler1.RequestedActions.ToArray();
            resetButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await page.PendingAvatarOperation;
            await Until(() => page.AvatarPickerFlyout?.IsOpen == false);

            Assert.Null(page.SelectedAvatarId);
            Assert.True(Get<ShapePath>("MembershipAvatarIcon").IsVisible);
            Assert.False(Get<AccountTreeAvatarView>("SelectedAvatarArtwork").IsVisible);
            Assert.Equal(requestsBeforeReset, handler1.RequestedActions);

            var store = new AccountAvatarStore(scope.Paths);
            Assert.Null(await store.LoadAvatarIdAsync(AccountRegion.International, handler1.User.Id));
            Assert.Equal("maple", await store.LoadAvatarIdAsync(AccountRegion.International, handler2.User.Id));
        }
        finally { UnmountAccountCenter(scope, page); }
    });

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(32)]
    [InlineData(44)]
    [InlineData(64)]
    public Task AccountTreeAvatarsRenderDistinctlyAndCenteredAcrossIconSizes(int size) => Run(() =>
    {
        var bitmaps = new List<(string Id, SKBitmap Bitmap)>();
        try
        {
            foreach (var def in AccountAvatarCatalog.All)
            {
                var bmp = RenderTreeAvatarBitmap(def.Id, size);
                bitmaps.Add((def.Id, bmp));

                var bg = bmp.GetPixel(0, 0);
                var (minX, minY, maxX, maxY, count) = MeasureForegroundBounds(bmp, 0, 0, size - 1, size - 1, bg);
                Assert.True(count >= Math.Max(16, size * size / 10), $"{def.Id} at {size}px has too few foreground pixels ({count}).");

                var centerX = (minX + maxX) / 2.0;
                var centerY = (minY + maxY) / 2.0;
                var expectedCenter = (size - 1) / 2.0;
                var tolerance = Math.Max(1.5, size * 0.08);
                Assert.True(Math.Abs(centerX - expectedCenter) <= tolerance,
                    $"{def.Id} at {size}px X center {centerX:F2} vs {expectedCenter:F2} (bounds {minX}..{maxX}).");
                Assert.True(Math.Abs(centerY - expectedCenter) <= tolerance,
                    $"{def.Id} at {size}px Y center {centerY:F2} vs {expectedCenter:F2} (bounds {minY}..{maxY}).");

                if (size >= 64)
                {
                    var distinctColors = CountDistinctQuantizedColors(bmp);
                    Assert.True(distinctColors >= 24,
                        $"{def.Id} at {size}px has too few tonal shades ({distinctColors}) for layered gradient rendering.");
                }
            }

            // Every pair of trees must remain visually distinguishable even at 16px.
            for (var i = 0; i < bitmaps.Count; i++)
            {
                for (var j = i + 1; j < bitmaps.Count; j++)
                {
                    var diffPixels = CountDifferingPixels(bitmaps[i].Bitmap, bitmaps[j].Bitmap);
                    Assert.True(diffPixels >= Math.Max(20, size * size / 8),
                        $"{bitmaps[i].Id} and {bitmaps[j].Id} look too similar at {size}px ({diffPixels} differing pixels).");
                }
            }
        }
        finally
        {
            foreach (var (_, bmp) in bitmaps) bmp.Dispose();
        }
        return Task.CompletedTask;
    });

    [Fact]
    public Task AccountAvatarDeliverableScreenshots() => Run(async () =>
    {
        await using var scope = await TestWindow.Create();
        scope.Window.Width = 1024;
        scope.Window.Height = 664;
        using var handler = new MembershipHttpHandler { LifetimeFeatures = false };
        using var http = new HttpClient(handler);
        using var accounts = new AccountService(scope.Paths, new AccountTestProtector(), http);
        await accounts.SignInAsync(AccountService.DefaultServerUrl, handler.User.Username, MembershipHttpHandler.Password, email: handler.User.Email);

        var page = new AccountCenterView(accounts, new DeviceMembershipService(accounts));
        T Get<T>(string name) where T : Control => page.FindControl<T>(name)!;
        try
        {
            MountAccountCenter(scope, page);
            await Until(() => Get<StackPanel>("DeviceListPanel").Children.Count == 2 && Get<StackPanel>("MembershipPanel").IsEnabled);
            await Render();
            Capture(scope.Window, "account-avatar-default");

            Get<Button>("AvatarPickerButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => page.AvatarPickerFlyout?.IsOpen == true);
            await Render();
            Capture(scope.Window, "account-avatar-picker-open");

            var panel = (Border)page.AvatarPickerFlyout!.Content!;
            FindByName<Button>(panel, "AvatarOption_ginkgo").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await page.PendingAvatarOperation;
            await Until(() => page.AvatarPickerFlyout?.IsOpen == false);
            await Render();
            Capture(scope.Window, "account-avatar-selected");

            SaveAvatarSizeMatrixArtifact();
        }
        finally { UnmountAccountCenter(scope, page); }
    });

    private static SKBitmap RenderTreeAvatarBitmap(string avatarId, int size)
    {
        var control = new AccountTreeAvatarView { AvatarId = avatarId, Width = size, Height = size };
        control.Measure(new Size(size, size));
        control.Arrange(new Rect(0, 0, size, size));

        using var target = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
        target.Render(control);
        return DecodeBitmap(target);
    }

    private static void SaveAvatarSizeMatrixArtifact()
    {
        var output = Environment.GetEnvironmentVariable("LIBZORA_SETTINGS_ARTIFACTS");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);

        const int width = 980;
        const int height = 592;
        const int rowHeight = 82;
        const int startY = 82;

        using var sheet = new SKBitmap(width, height);
        using var canvas = new SKCanvas(sheet);
        canvas.Clear(SKColors.White);

        using var typeface = SKTypeface.FromFamilyName("Microsoft YaHei")
            ?? SKTypeface.FromFamilyName("Segoe UI")
            ?? SKTypeface.Default;
        using var titleFont = new SKFont(typeface, 16);
        using var headerFont = new SKFont(typeface, 12);
        using var labelFont = new SKFont(typeface, 12);
        using var subLabelFont = new SKFont(typeface, 10.5f);
        using var inkPaint = new SKPaint { Color = new SKColor(20, 20, 20), IsAntialias = true };
        using var mutedPaint = new SKPaint { Color = new SKColor(96, 96, 96), IsAntialias = true };
        using var framePaint = new SKPaint
        {
            Color = new SKColor(220, 220, 220),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1,
            IsAntialias = false
        };
        using var dividerPaint = new SKPaint
        {
            Color = new SKColor(232, 232, 232),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1,
            IsAntialias = false
        };

        canvas.DrawText("12 Tree Avatars — Multi-Size Render Matrix (16px, 16px ×2, 24px, 32px, 64px)", 24, 34, titleFont, inkPaint);

        for (var col = 0; col < 2; col++)
        {
            var baseX = col == 0 ? 24 : 504;
            canvas.DrawText("Species", baseX, 64, headerFont, mutedPaint);
            canvas.DrawText("16px", baseX + 120, 64, headerFont, mutedPaint);
            canvas.DrawText("16px ×2", baseX + 168, 64, headerFont, mutedPaint);
            canvas.DrawText("24px", baseX + 234, 64, headerFont, mutedPaint);
            canvas.DrawText("32px", baseX + 292, 64, headerFont, mutedPaint);
            canvas.DrawText("64px", baseX + 366, 64, headerFont, mutedPaint);
            canvas.DrawLine(baseX, 72, baseX + 448, 72, dividerPaint);
        }

        for (var i = 0; i < AccountAvatarCatalog.All.Count; i++)
        {
            var def = AccountAvatarCatalog.All[i];
            var col = i / 6;
            var row = i % 6;
            var baseX = col == 0 ? 24 : 504;
            var rowTop = startY + row * rowHeight;
            var midY = rowTop + (rowHeight - 8) / 2f;

            canvas.DrawText(def.LabelSource, baseX, midY - 2, labelFont, inkPaint);
            canvas.DrawText(def.Id, baseX, midY + 14, subLabelFont, mutedPaint);

            using var bmp16 = RenderTreeAvatarBitmap(def.Id, 16);
            using var bmp16x2 = ScaleNearest2X(bmp16);
            using var bmp24 = RenderTreeAvatarBitmap(def.Id, 24);
            using var bmp32 = RenderTreeAvatarBitmap(def.Id, 32);
            using var bmp64 = RenderTreeAvatarBitmap(def.Id, 64);

            DrawFramedSample(bmp16, baseX + 124, midY - 8);
            DrawFramedSample(bmp16x2, baseX + 174, midY - 16);
            DrawFramedSample(bmp24, baseX + 234, midY - 12);
            DrawFramedSample(bmp32, baseX + 290, midY - 16);
            DrawFramedSample(bmp64, baseX + 354, midY - 32);

            if (row < 5)
            {
                canvas.DrawLine(baseX, rowTop + rowHeight - 4, baseX + 448, rowTop + rowHeight - 4, dividerPaint);
            }
        }

        using var outStream = File.Create(Path.Combine(output, "account-avatar-sizes-16-32.png"));
        sheet.Encode(outStream, SKEncodedImageFormat.Png, 100);

        void DrawFramedSample(SKBitmap sample, float x, float y)
        {
            canvas.DrawBitmap(sample, x, y);
            canvas.DrawRect(x - 0.5f, y - 0.5f, sample.Width + 1f, sample.Height + 1f, framePaint);
        }
    }

    private static SKBitmap ScaleNearest2X(SKBitmap src)
    {
        var dst = new SKBitmap(src.Width * 2, src.Height * 2);
        for (var y = 0; y < src.Height; y++)
        {
            for (var x = 0; x < src.Width; x++)
            {
                var c = src.GetPixel(x, y);
                dst.SetPixel(x * 2, y * 2, c);
                dst.SetPixel(x * 2 + 1, y * 2, c);
                dst.SetPixel(x * 2, y * 2 + 1, c);
                dst.SetPixel(x * 2 + 1, y * 2 + 1, c);
            }
        }
        return dst;
    }

    private static int CountDistinctQuantizedColors(SKBitmap bitmap)
    {
        var seen = new HashSet<int>();
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var p = bitmap.GetPixel(x, y);
                var key = ((p.Red >> 3) << 10) | ((p.Green >> 3) << 5) | (p.Blue >> 3);
                seen.Add(key);
            }
        }
        return seen.Count;
    }

    private static T FindByName<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static SKBitmap DecodeBitmap(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, PngBitmapEncoderOptions.Default);
        stream.Position = 0;
        return SKBitmap.Decode(stream);
    }

    private static (int MinX, int MinY, int MaxX, int MaxY, int Count) MeasureForegroundBounds(
        SKBitmap bitmap, int left, int top, int right, int bottom, SKColor bg)
    {
        var minX = int.MaxValue;
        var minY = int.MaxValue;
        var maxX = int.MinValue;
        var maxY = int.MinValue;
        var count = 0;

        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                var p = bitmap.GetPixel(x, y);
                var diff = Math.Abs(p.Red - bg.Red) + Math.Abs(p.Green - bg.Green) + Math.Abs(p.Blue - bg.Blue);
                if (diff <= 24) continue;
                count++;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        }
        return (minX, minY, maxX, maxY, count);
    }

    private static int CountDifferingPixels(SKBitmap a, SKBitmap b)
    {
        var diff = 0;
        for (var y = 0; y < a.Height; y++)
        {
            for (var x = 0; x < a.Width; x++)
            {
                var pa = a.GetPixel(x, y);
                var pb = b.GetPixel(x, y);
                if (Math.Abs(pa.Red - pb.Red) + Math.Abs(pa.Green - pb.Green) + Math.Abs(pa.Blue - pb.Blue) > 28)
                    diff++;
            }
        }
        return diff;
    }
}
