using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Libzora;

/// <summary>
/// Independent top-level window for the reading surface. The reader visual
/// tree is created in <c>MainWindow.axaml</c> and handed over when reading
/// starts so existing reader code keeps its generated fields; this window only
/// owns the top-level chrome and key-event routing back to the shell.
/// </summary>
public partial class ReaderWindow : Window
{
    private readonly MainWindow? _shell;
    private readonly WindowEdgeResizer _edgeResizer;

    /// <summary>Runtime-loader constructor; the shell is supplied in production.</summary>
    public ReaderWindow() : this(null) { }

    public ReaderWindow(MainWindow? shell)
    {
        _shell = shell;
        InitializeComponent();
        _edgeResizer = new WindowEdgeResizer(this);
        // Keep inherited bindings (compiled against MainWindow) working after
        // the reader subtree is re-hosted.
        DataContext = shell;
        AddHandler(KeyDownEvent, ReaderWindow_KeyDownTunnel, RoutingStrategies.Tunnel);
        KeyDown += ReaderWindow_KeyDown;
        Activated += (_, _) => _shell?.OnReaderWindowActivatedForward();
        Deactivated += (_, _) => _shell?.OnReaderWindowDeactivatedForward();
        ConfigureMacWindowChrome();
        UpdateMaximizeGlyph();
    }

    /// <summary>macOS draws its own traffic lights for the reader window.</summary>
    private void ConfigureMacWindowChrome()
    {
        if (!MacTrafficLights.IsSupported) return;

        WindowDecorations = WindowDecorations.Full;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = MacTrafficLights.TitleBarHeight;
        TransparencyLevelHint = [WindowTransparencyLevel.None];
        Background = new SolidColorBrush(Colors.White);
        ReaderWindowCaptionButtons.IsVisible = false;
    }

    /// <summary>When true an externally initiated close is allowed through.</summary>
    internal bool AllowClose { get; set; }

    internal void SetReaderContent(Control? content)
    {
        ReaderContentHost.Content = content;
    }

    internal void AttachOverlay(Control control)
    {
        if (!ReaderWindowRoot.Children.Contains(control))
            ReaderWindowRoot.Children.Add(control);
    }

    internal void DetachOverlay(Control control)
        => ReaderWindowRoot.Children.Remove(control);

    /// <summary>Shows or hides the reader window chrome (used by zen mode).</summary>
    internal void ShowReaderChrome(bool visible)
    {
        ReaderWindowChrome.IsVisible = visible;
        ReaderWindowResizeLayer.IsVisible = visible && WindowState == WindowState.Normal;
    }

    internal void ShowCaptionButtons(bool visible)
    {
        ReaderWindowCaptionButtons.IsVisible = visible && !MacTrafficLights.IsSupported;
    }

    private void ReaderWindow_KeyDownTunnel(object? sender, KeyEventArgs e)
        => _shell?.HandleReaderWindowGlobalKeyDown(e);

    private void ReaderWindow_KeyDown(object? sender, KeyEventArgs e)
        => _shell?.HandleReaderWindowKeyDown(e);

    private void ReaderWindowDragRegion_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2)
            ToggleMaximize();
        else
            BeginMoveDrag(e);
        e.Handled = true;
    }

    private void ReaderWindowMinimizeButton_Click(object? sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void ReaderWindowMaximizeButton_Click(object? sender, RoutedEventArgs e)
        => ToggleMaximize();

    private void ReaderWindowCloseButton_Click(object? sender, RoutedEventArgs e)
        => _shell?.RequestReaderWindowClose();

    private void ToggleMaximize()
    {
        WindowState = WindowState is WindowState.Maximized or WindowState.FullScreen
            ? WindowState.Normal
            : WindowState.Maximized;
        UpdateMaximizeGlyph();
    }

    private void UpdateMaximizeGlyph()
    {
        var maximized = WindowState is WindowState.Maximized or WindowState.FullScreen;
        ReaderWindowMaximizeGlyph.Data = Geometry.Parse(
            maximized
                ? "M 2.5,0.5 H 9.5 V 7.5 M 0.5,2.5 H 7.5 V 9.5 H 0.5 Z"
                : "M 0.5,0.5 H 9.5 V 9.5 H 0.5 Z");
        ReaderWindowResizeLayer.IsVisible = !maximized && ReaderWindowChrome.IsVisible;
    }

    private void ReaderWindowResize_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { Tag: string edge }
            && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            && _edgeResizer.TryBegin((Control)sender, edge, e))
        {
            e.Handled = true;
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (AllowClose
            || _shell is null
            || _shell.IsShuttingDown
            || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)
        {
            base.OnClosing(e);
            return;
        }
        e.Cancel = true;
        _shell.RequestReaderWindowClose();
    }
}
