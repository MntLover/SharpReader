using Avalonia;
using Libzora;
using Libzora.Core;
using Libzora.Infrastructure;
using Libzora.Platform.Common;
using Libzora.Platform.Linux;

namespace Libzora.Desktop.Linux;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("This Libzora head is for Linux.");
        try
        {
            ConfigureLinuxWebViewRendering();
            var configurationDirectory = LinuxAppData.ResolveConfigurationDirectory();
            var paths = new AppPaths(AppRootConfiguration.ResolveRoot(configurationDirectory, LinuxAppData.ResolveRoot()));
            SoftwareLog.Configure(paths, ApplicationVersion.GetDisplayVersion(typeof(Program).Assembly));
            BuildAvaloniaApp(BuildServices(paths, configurationDirectory)).StartWithClassicDesktopLifetime(args);
        }
        catch (Exception exception)
        {
            StartupErrorReporter.Show(
                "Libzora 无法启动",
                exception is AppRootUnavailableException or AppRootConfigurationException
                    ? exception.Message
                    : $"启动时发生错误：{exception.Message}");
        }

        AppRestartRequest.LaunchIfRequested();
    }

    private static void ConfigureLinuxWebViewRendering()
    {
        SetDefaultEnvironment("GDK_BACKEND", "x11");
        // Keep Linux on Avalonia NativeWebView's WebKit path. The shared-memory
        // frame transport is still WebKit rendering; it avoids depending on
        // DMA-BUF import support in the host compositor while keeping the DOM,
        // CSS layout, font shaping and pagination inside WebKit.
        SetDefaultEnvironment("WEBKIT_DISABLE_DMABUF_RENDERER", "1");
    }

    private static void SetDefaultEnvironment(string name, string value)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name)))
            Environment.SetEnvironmentVariable(name, value);
    }

    public static AppBuilder BuildAvaloniaApp(AppServices? services = null) =>
        AppBuilder.Configure(() => new Libzora.App(services ?? BuildServices()))
            .UsePlatformDetect()
            .With(new X11PlatformOptions { WmClass = "libzora" })
            .WithInterFont()
            .LogToTrace();

    private static AppServices BuildServices()
    {
        var configurationDirectory = LinuxAppData.ResolveConfigurationDirectory();
        var paths = new AppPaths(AppRootConfiguration.ResolveRoot(configurationDirectory, LinuxAppData.ResolveRoot()));
        return BuildServices(paths, configurationDirectory);
    }

    private static AppServices BuildServices(AppPaths paths, string configurationDirectory)
    {
        var ttsEngine = new EdgeTtsEngine(
            executablePath: TtsRuntimePaths.PreferredEdgeTtsPath(paths));
        var ttsPlayer = new LinuxTtsAudioPlayer();
        return new AppServices(
            SecretProtector: new LinuxSecretProtector(),
            CreateDeviceChangeNotifier: _ => null,
            KindleDeviceService: new MassStorageKindleDeviceService(
                paths,
                new BookMetadataService(),
                eject: LinuxKindleEjector.EjectAsync),
            ReaderHostFactory: () => new NativeWebViewReaderHost(),
            TtsEngine: ttsEngine,
            TtsAudioPlayer: ttsPlayer,
            TtsEnvironmentSetup: new TtsEnvironmentSetupService(
                paths,
                ttsEngine,
                ttsPlayer),
            Paths: paths,
            RootConfigurationDirectory: configurationDirectory,
            McpProcessHost: new Libzora.Platform.Common.McpProcessHost());
    }
}
