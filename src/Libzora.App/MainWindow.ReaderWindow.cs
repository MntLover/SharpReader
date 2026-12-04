using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace Libzora;

/// <summary>
/// Hosts the reading surface in its own top-level window. The reader visual
/// tree stays in <c>MainWindow.axaml</c> while the shelf-to-reader transition
/// runs; once reading starts it is handed to <see cref="ReaderWindow"/> and
/// moved back before closing so the existing open/close transitions and tests
/// keep working against the library window.
/// </summary>
public partial class MainWindow
{
    private ReaderWindow? _readerWindow;

    /// <summary>Window that owns the reader chrome (zen/fullscreen operations).</summary>
    private Window ReaderChromeWindow => (Window?)_readerWindow ?? this;

    /// <summary>Top level of the reader surface, used for focus and clipboard.</summary>
    private TopLevel? ReaderTopLevel =>
        TopLevel.GetTopLevel(ReaderRoot) ?? (TopLevel?)_readerWindow ?? this;

    internal bool IsShuttingDown => _applicationShuttingDown;

    /// <summary>True when the reading surface's window currently has focus.</summary>
    private bool IsReaderActiveWindow => _readerWindow is { } readerWindow
        ? readerWindow.IsActive
        : IsActive;

    private ReaderWindow EnsureReaderWindow()
    {
        if (_readerWindow is { } existing) return existing;

        var readerWindow = new ReaderWindow(this);
        readerWindow.Icon = Icon;
        _readerWindow = readerWindow;
        // The window owns its own title chrome, so its resource scope must
        // track the reader palette as well.
        ReaderAppearanceResources.Populate(
            readerWindow.Resources,
            CurrentReaderAppearance,
            IsReaderMangaBlackCanvas);
        ReaderAppearanceResources.PopulateControls(
            readerWindow.Resources,
            CurrentReaderAppearance,
            IsReaderMangaBlackCanvas);
        return readerWindow;
    }

    /// <summary>Moves the live reader surface into its independent window.</summary>
    private void EnterReaderWindow()
    {
        if (!ReaderRoot.IsVisible) return;
        var readerWindow = EnsureReaderWindow();

        if (ReaderThemeScope.Parent is Panel shellHost)
            shellHost.Children.Remove(ReaderThemeScope);
        readerWindow.SetReaderContent(ReaderThemeScope);

        if (ReaderZenControlsPopup.Parent is Panel overlayHost)
        {
            overlayHost.Children.Remove(ReaderZenControlsPopup);
            readerWindow.AttachOverlay(ReaderZenControlsPopup);
        }

        if (WindowState is WindowState.Maximized or WindowState.FullScreen)
        {
            readerWindow.WindowState = WindowState.Maximized;
        }
        else
        {
            readerWindow.WindowState = WindowState.Normal;
            if (Bounds.Width > 0 && Bounds.Height > 0)
            {
                readerWindow.Width = Bounds.Width;
                readerWindow.Height = Bounds.Height;
            }
            readerWindow.Position = Position;
        }

        Hide();
        readerWindow.Show();
        readerWindow.Activate();
        // Reparenting drops keyboard focus; hand it back to the reader surface.
        (CurrentReaderHost?.View as Control)?.Focus();
    }

    /// <summary>
    /// Moves the reader surface back onto the library window. The close
    /// transition is captured from the library window, so this runs before the
    /// reader window is hidden.
    /// </summary>
    private void MoveReaderSurfaceToShell()
    {
        if (_readerWindow is not { IsVisible: true } readerWindow) return;

        readerWindow.SetReaderContent(null);
        if (!RootShellGrid.Children.Contains(ReaderThemeScope))
            RootShellGrid.Children.Add(ReaderThemeScope);

        // An open popup cannot be reparented; zen is exited during cleanup.
        ReaderZenControlsPopup.IsOpen = false;
        readerWindow.DetachOverlay(ReaderZenControlsPopup);
        if (!ShellOverlayHost.Children.Contains(ReaderZenControlsPopup))
            ShellOverlayHost.Children.Add(ReaderZenControlsPopup);

        readerWindow.Hide();
        if (!IsVisible) Show();
        Activate();
    }

    private void ExitReaderWindow()
    {
        if (_readerWindow is { IsVisible: true })
            MoveReaderSurfaceToShell();
    }

    private void CloseReaderWindowForShutdown()
    {
        if (_readerWindow is not { } readerWindow) return;
        readerWindow.AllowClose = true;
        readerWindow.Close();
    }

    internal void RequestReaderWindowClose()
    {
        if (Volatile.Read(ref _readerCloseInProgress) != 0) return;
        _ = CloseReaderAsync();
    }

    internal void HandleReaderWindowKeyDown(KeyEventArgs e) => MainWindow_KeyDown(this, e);

    internal void HandleReaderWindowGlobalKeyDown(KeyEventArgs e) => MainWindow_GlobalKeyDown(this, e);

    internal void OnReaderWindowActivatedForward() => OnReaderWindowActivated();

    internal void OnReaderWindowDeactivatedForward() => OnReaderWindowDeactivated();
}
