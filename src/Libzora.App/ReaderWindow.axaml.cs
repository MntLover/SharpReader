using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Libzora.Core;

namespace Libzora;

/// <summary>
/// Independent top-level window that hosts the reader surface once a book is
/// open. The surface itself stays declared in <see cref="MainWindow"/> and is
/// re-parented here after the open transition so the existing shelf animation
/// keeps working.
/// </summary>
public partial class ReaderWindow : Window
{
    private readonly MainWindow? _shell;
    private readonly WindowEdgeResizer _edgeResizer;

    public ReaderWindow() : this(null)
    {
    }

    public ReaderWindow(MainWindow? shell)
    {
        _shell = shell;
        InitializeComponent();
        _edgeResizer = new WindowEdgeResizer(this);
        DataContext = shell;
        AddHandler(KeyDownEvent, ReaderWindow_GlobalKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, ReaderWindow_KeyDown, RoutingStrategies.Bubble);
        Activated += (_, _) => _shell?.OnReaderWindowActivatedForward();
        Deactivated += (_, _) => _shell?.OnReaderWindowDeactivatedForward();
        ConfigureMacWindowChrome();
        UpdateMaximizeGlyph();
    }

    /// <summary>Allows the window to close without asking the shell first.</summary>
    internal bool AllowClose { get; set; }

    internal void SetReaderContent(Control? content) => ReaderContentHost.Content = content;

    internal void AttachOverlay(Control overlay) => ReaderWindowRoot.Children.Add(overlay);

    internal void DetachOverlay(Control overlay) => ReaderWindowRoot.Children.Remove(overlay);

    internal void ShowReaderChrome(bool visible)
    {
        ReaderWindowChrome.IsVisible = visible;
        ShowCaptionButtons(visible);
    }

    internal void ShowCaptionButtons(bool visible)
        => ReaderWindowCaptionButtons.IsVisible = visible && !MacTrafficLights.IsSupported;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty) UpdateMaximizeGlyph();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (AllowClose
            || _shell is null
            || _shell.IsShuttingDown
            || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)
            return;

        e.Cancel = true;
        _shell.RequestReaderWindowClose();
    }

    private void ConfigureMacWindowChrome()
    {
        if (!MacTrafficLights.IsSupported) return;

        // Native traffic lights; the extended client area keeps our own
        // 38-DIP title row as the visible header.
        WindowDecorations = Avalonia.Controls.WindowDecorations.Full;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = MacTrafficLights.TitleBarHeight;

        ShowCaptionButtons(false);
        ReaderWindowFrame.BorderThickness = new Thickness(0);
        TransparencyLevelHint = [WindowTransparencyLevel.None];
        Background = new SolidColorBrush(Colors.White);
    }

    private void ReaderWindow_GlobalKeyDown(object? sender, KeyEventArgs e)
        => _shell?.HandleReaderWindowGlobalKeyDown(e);

    private void ReaderWindow_KeyDown(object? sender, KeyEventArgs e)
        => _shell?.HandleReaderWindowKeyDown(e);

    private void ReaderWindowDragRegion_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }
        BeginMoveDrag(e);
    }

    private void MinimizeWindowButton_Click(object? sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void MaximizeWindowButton_Click(object? sender, RoutedEventArgs e) => ToggleMaximize();

    private void CloseWindowButton_Click(object? sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize()
        => WindowState = WindowState is WindowState.Maximized or WindowState.FullScreen
            ? WindowState.Normal
            : WindowState.Maximized;

    private void UpdateMaximizeGlyph()
    {
        if (MaximizeWindowGlyph is null || MaximizeWindowButton is null || ReaderWindowResizeLayer is null)
            return;
        var maximized = WindowState is WindowState.Maximized or WindowState.FullScreen;
        MaximizeWindowGlyph.Data = Geometry.Parse(maximized
            ? "M 2.5,0.5 H 9.5 V 7.5 M 0.5,2.5 H 7.5 V 9.5 H 0.5 Z"
            : "M 0.5,0.5 H 9.5 V 9.5 H 0.5 Z");
        var label = UiText.Get(maximized ? "还原" : "最大化");
        AutomationProperties.SetName(MaximizeWindowButton, label);
        ToolTip.SetTip(MaximizeWindowButton, label);
        ReaderWindowResizeLayer.IsVisible = !maximized;
    }

    private void ReaderWindowResize_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { Tag: string edge } source
            || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        if (!_edgeResizer.TryBegin(source, edge, e))
            return;
        e.Handled = true;
    }
}
