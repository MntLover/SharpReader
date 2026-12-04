using Avalonia.Controls;
using Avalonia.Input;

namespace Libzora;

/// <summary>
/// Splits the shell into a left navigation rail plus the right-hand page host
/// and moves the reader surface into its own top-level window.
/// </summary>
public partial class MainWindow
{
    private ReaderWindow? _readerWindow;

    private Window ReaderChromeWindow => (Window?)_readerWindow ?? this;

    private TopLevel? ReaderTopLevel =>
        TopLevel.GetTopLevel(ReaderRoot) ?? (TopLevel?)_readerWindow ?? this;

    internal bool IsShuttingDown => _applicationShuttingDown;

    private bool IsReaderActiveWindow => _readerWindow is { } window ? window.IsActive : IsActive;

    internal void HandleReaderWindowKeyDown(KeyEventArgs e) => MainWindow_KeyDown(this, e);

    internal void HandleReaderWindowGlobalKeyDown(KeyEventArgs e) => MainWindow_GlobalKeyDown(this, e);

    internal void OnReaderWindowActivatedForward() => OnReaderWindowActivated();

    internal void OnReaderWindowDeactivatedForward() => OnReaderWindowDeactivated();

    internal void RequestReaderWindowClose()
    {
        if (Volatile.Read(ref _readerCloseInProgress) != 0) return;
        _ = CloseReaderAsync();
    }

    private ReaderWindow EnsureReaderWindow()
    {
        if (_readerWindow is { } existing) return existing;

        var window = new ReaderWindow(this) { Icon = Icon };
        var appearance = CurrentReaderAppearance;
        var pureBlack = IsReaderMangaBlackCanvas;
        ReaderAppearanceResources.Populate(window.Resources, appearance, pureBlack);
        ReaderAppearanceResources.PopulateControls(window.Resources, appearance, pureBlack);
        window.Closed += (_, _) => _readerWindow = null;
        _readerWindow = window;
        return window;
    }

    /// <summary>
    /// Re-parents the live reader surface (and its zen popup) into the reader
    /// window once the shelf-to-reader opening transition has finished.
    /// </summary>
    private void EnterReaderWindow()
    {
        if (!ReaderRoot.IsVisible) return;

        var readerWindow = EnsureReaderWindow();
        if (ReaderThemeScope.Parent is Panel readerPanel)
            readerPanel.Children.Remove(ReaderThemeScope);
        readerWindow.SetReaderContent(ReaderThemeScope);

        ReaderZenControlsPopup.IsOpen = false;
        if (ReaderZenControlsPopup.Parent is Panel popupParent)
            popupParent.Children.Remove(ReaderZenControlsPopup);
        readerWindow.AttachOverlay(ReaderZenControlsPopup);

        readerWindow.WindowState = WindowState;
        readerWindow.Width = Width;
        readerWindow.Height = Height;
        readerWindow.Position = Position;

        Hide();
        readerWindow.Show();
        readerWindow.Activate();
        (CurrentReaderHost?.View as Control)?.Focus();
    }

    /// <summary>
    /// Moves the reader surface back into the shell so the existing
    /// reader-to-shelf closing transition still renders in one window.
    /// </summary>
    private void MoveReaderSurfaceToShell()
    {
        if (_readerWindow is not { } readerWindow) return;

        readerWindow.SetReaderContent(null);
        if (ReaderThemeScope.Parent is Panel readerPanel)
            readerPanel.Children.Remove(ReaderThemeScope);
        RootShellGrid.Children.Add(ReaderThemeScope);

        ReaderZenControlsPopup.IsOpen = false;
        readerWindow.DetachOverlay(ReaderZenControlsPopup);
        ShellOverlayHost.Children.Add(ReaderZenControlsPopup);

        readerWindow.Hide();
        if (!IsVisible) Show();
        Activate();
    }

    private void ExitReaderWindow()
    {
        if (_readerWindow is not { } readerWindow) return;
        readerWindow.Hide();
    }

    private void CloseReaderWindowForShutdown()
    {
        if (_readerWindow is not { } readerWindow) return;
        readerWindow.AllowClose = true;
        readerWindow.Close();
        _readerWindow = null;
    }
}
