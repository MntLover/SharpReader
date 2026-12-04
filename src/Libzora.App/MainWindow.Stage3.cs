using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.ComponentModel;
using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora;

/// <summary>
/// Stage 3 is intentionally kept in a separate partial file while the
/// Avalonia port is in progress. It owns page switching and presentation
/// state; device, backup, settings and network policy remain in Core and
/// Infrastructure.
/// </summary>
public partial class MainWindow
{
    private const int MaxReadingMaterials = 5_000;
    private readonly DispatcherTimer _stage3Timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _taskSpinnerTimer = new(DispatcherPriority.Render)
    {
        Interval = TimeSpan.FromMilliseconds(50)
    };
    private readonly DispatcherTimer _s3SyncTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly DispatcherTimer _s3LocalChangeSyncTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private static readonly TimeSpan S3LocalChangeSyncDebounce = TimeSpan.FromSeconds(5);
    private IReadOnlyList<LibraryBookMatch> _libraryMatchRecords = [];
    private bool _stage3Ready;
    private static readonly HashSet<string> LocalDictionaryExtensions =
        new([".mdx", ".azw", ".mobi", ".prc", ".txt", ".tsv", ".csv"], StringComparer.OrdinalIgnoreCase);
    private bool _backupBusy;
    private bool _backupImportInProgress;
    private bool _dataRootMigrationInProgress;
    private bool _s3SyncBusy;
    private bool _s3SyncExitInProgress;
    private bool _allowWindowCloseForS3Sync;
    private TaskCompletionSource<bool>? _s3SyncCompletion;
    private CancellationTokenSource? _s3SyncCancellation;
    private CancellationTokenSource? _s3SyncExitCancellation;
    private CancellationTokenSource? _s3TestConnectionCancellation;
    private bool _s3DeletionConfirmationPending;
    private bool _s3SyncCancelledByUser;
    private volatile bool _s3RemoteSettingsChanged;
    private readonly LocalSyncChanges _localSyncChanges = new();
    private bool _suppressS3SettingsDraftTracking;
    private DateTimeOffset? _lastS3SyncAt;
    private S3SyncResult? _lastS3SyncResult;
    private ReadingPeriod _readingDashboardPeriod = ReadingPeriod.Week;
    private IReadOnlyList<ReadingDashboardDay> _readingDashboardDailyReading = [];
    private int _readingDashboardGeneration;
    private readonly DispatcherTimer _readingDashboardRefreshTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(250)
    };
    private bool _readingMaterialsExportMode;
    private bool _readingMaterialsExportInProgress;
    private Popup? _readingMaterialPreviewPopup;
    private Border? _readingMaterialPreviewTarget;
    private bool _suppressMainAiProviderChange;
    private bool _suppressMainAiModelChange;
    private bool _isTransferring;
    // The generic progress popup uses this tick. Transfer progress lives in
    // the task-history flyout instead of a second floating surface.
    private bool _taskProgressPopupSpinnerActive;
    private double _taskProgressPopupSpinnerAngle;
    private RotateTransform? _taskProgressPopupSpinnerTransform;

    private sealed class CoalescingUiProgress<T> : IProgress<T>, IDisposable
    {
        private readonly Action<T> _apply;
        private readonly object _gate = new();
        private T? _latest;
        private bool _hasLatest;
        private bool _scheduled;
        private bool _disposed;

        public CoalescingUiProgress(Action<T> apply)
        {
            _apply = apply;
        }

        public void Report(T value)
        {
            lock (_gate)
            {
                if (_disposed) return;
                _latest = value;
                _hasLatest = true;
                if (_scheduled) return;
                _scheduled = true;
            }

            Dispatcher.UIThread.Post(Deliver, DispatcherPriority.Background);
        }

        private void Deliver()
        {
            T latest;
            lock (_gate)
            {
                if (_disposed || !_hasLatest)
                {
                    _scheduled = false;
                    return;
                }

                latest = _latest!;
                _latest = default;
                _hasLatest = false;
                _scheduled = false;
            }

            _apply(latest);

            lock (_gate)
            {
                if (_disposed || !_hasLatest || _scheduled) return;
                _scheduled = true;
            }

            Dispatcher.UIThread.Post(Deliver, DispatcherPriority.Background);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _disposed = true;
                _latest = default;
                _hasLatest = false;
                _scheduled = false;
            }
        }
    }

    // Application-settings auto-save; text entry can use a longer debounce.
    private bool _suppressAppSettingsAutoSave;
    private bool _appSettingsAutoSaveConfigured;
    private bool _appSettingsAutoSaveShowStatus = true;
    private CancellationTokenSource? _appSettingsAutoSaveCancellation;
    private int _settingsCapsuleSequence;
    // Template application and first layout can make NumericUpDown/ComboBox
    // re-fire change events right after the auto-save handlers are attached.
    // Until startup has fully settled, those saves persist silently instead of
    // popping the “设置已保存” capsule.
    private bool _appSettingsStartupSettled;
    private bool _calibreSetupBusy;
    private CancellationTokenSource? _calibreDetectionCancellation;
    private bool _diagnosticsRepairBusy;
    private bool _diagnosticsRefreshing;

    public ObservableCollection<Stage3ReadingMaterialViewModel> ReadingMaterials { get; } = [];
    public ObservableCollection<Stage3ReadingMaterialGroupViewModel> ReadingMaterialGroups { get; } = [];
    public ObservableCollection<Stage3DashboardDayViewModel> DashboardDays { get; } = [];
    public ObservableCollection<Stage3DashboardBarViewModel> DashboardBookTimes { get; } = [];
    public ObservableCollection<Stage3DashboardBarViewModel> DashboardProgressBuckets { get; } = [];
    public ObservableCollection<Stage3DashboardRecentViewModel> DashboardRecentItems { get; } = [];
    public ObservableCollection<ManagedFont> ManagedFonts { get; } = [];
    public ObservableCollection<DictionaryDefinition> ManagedDictionaries { get; } = [];
    public ObservableCollection<LibraryTrashItemViewModel> LibraryTrashItems { get; } = [];
    public ObservableCollection<PlatformDiagnosticViewModel> PlatformDiagnostics { get; } = [];

    private readonly List<Stage3ReadingMaterialViewModel> _allStage3ReadingMaterials = [];
    private readonly Dictionary<string, string> _readingMaterialCoverPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(ReadingMaterialSource Source, string BookTitle), bool> _readingMaterialGroupStates =
        new(new ReadingMaterialGroupKeyComparer());
    private ObservableCollection<Stage3DashboardRecentViewModel> _readingDashboardItems => DashboardRecentItems;
    private bool _readingMaterialsDirty;

    private void ConfigureStage3Timer()
    {
        _readingDashboardRefreshTimer.Tick += async (_, _) =>
        {
            _readingDashboardRefreshTimer.Stop();
            if (ReadingDashboardPage.IsVisible && !ReaderRoot.IsVisible && !_lifetimeCancellation.IsCancellationRequested)
                await RefreshReadingDashboardAsync();
        };
        Activated += (_, _) => OnStage3WindowActivated();
        _taskSpinnerTimer.Tick += (_, _) => TickTaskSpinner();
        _s3SyncTimer.Tick += async (_, _) => await RunAutomaticS3SyncIfDueAsync();
        _s3LocalChangeSyncTimer.Tick += async (_, _) => await RunPendingS3LocalChangeSyncAsync();
        _s3SyncTimer.Start();
    }

    // Keep existing progress producers synchronized with title-bar task history.
    private void ShowTaskProgressPopup(bool recordTask = true)
    {
        if (recordTask) BeginGenericTaskRecord();
        // Transfer progress is rendered in the task-history flyout. Do not
        // introduce a second floating progress surface while it is active.
        if (_transferTaskCompletion is not null) return;

        StartTaskSpinner(TaskProgressPopupSpinnerIcon);
        TaskProgressPopup.IsVisible = false;
        TaskProgressPopup.Opacity = 1;
    }

    private void HideTaskProgressPopup()
    {
        EndGenericTaskRecord();
        StopTaskSpinnerFor(TaskProgressPopupSpinnerIcon);
        FadeOutPopup(TaskProgressPopup);
    }

    private void ShowTransferToast(
        string title,
        string message,
        double? progress = null,
        bool isIndeterminate = false,
        bool autoHide = false,
        bool completed = false,
        Func<string>? localizedTitleFactory = null,
        Func<string>? localizedStageFactory = null)
    {
        var transferActive = !completed && !autoHide;
        UpdateTransferTaskRecord(title, message, progress, isIndeterminate, autoHide, completed,
            localizedTitleFactory, localizedStageFactory);
        if (transferActive)
        {
            StopTaskSpinnerFor(TaskProgressPopupSpinnerIcon);
            TaskProgressPopup.IsVisible = false;
            TaskProgressPopup.Opacity = 0;
            return;
        }

        var capsuleMessage = completed ? T("任务完成：{0}", message) : message;
        ShowSettingsCapsule(capsuleMessage, completed ? 2400 : 3600, success: completed);
    }

    private void HideTransferToast()
    {
        EndTransferTaskRecord();
    }

    private void StartTaskSpinner(Control icon)
    {
        if (ReferenceEquals(icon, TaskProgressPopupSpinnerIcon))
        {
            _taskProgressPopupSpinnerTransform ??= new RotateTransform(0);
            if (!_taskProgressPopupSpinnerActive)
            {
                _taskProgressPopupSpinnerActive = true;
                _taskProgressPopupSpinnerAngle = 0;
                _taskProgressPopupSpinnerTransform.Angle = 0;
            }
            icon.RenderTransform = _taskProgressPopupSpinnerTransform;
        }
        else
        {
            return;
        }

        // Reassert visibility when a toast/popup transition temporarily hid
        // the icon. This does not reset its angle or task ownership.
        icon.IsVisible = true;
        _taskSpinnerTimer.Start();
    }

    private void StopTaskSpinnerFor(Control icon)
    {
        if (ReferenceEquals(icon, TaskProgressPopupSpinnerIcon))
        {
            _taskProgressPopupSpinnerActive = false;
            _taskProgressPopupSpinnerAngle = 0;
        }
        else
        {
            return;
        }

        _taskProgressPopupSpinnerTransform ??= new RotateTransform(0);
        _taskProgressPopupSpinnerTransform.Angle = 0;
        icon.RenderTransform = _taskProgressPopupSpinnerTransform;
        icon.IsVisible = false;
        if (!_taskProgressPopupSpinnerActive)
            _taskSpinnerTimer.Stop();
    }

    private void StopTaskSpinner()
    {
        _taskSpinnerTimer.Stop();
        _taskProgressPopupSpinnerActive = false;
        _taskProgressPopupSpinnerAngle = 0;
        _taskProgressPopupSpinnerTransform ??= new RotateTransform(0);
        _taskProgressPopupSpinnerTransform.Angle = 0;
        TaskProgressPopupSpinnerIcon.RenderTransform = _taskProgressPopupSpinnerTransform;
        TaskProgressPopupSpinnerIcon.IsVisible = false;
    }

    private void TickTaskSpinner()
    {
        if (!_taskProgressPopupSpinnerActive)
        {
            _taskSpinnerTimer.Stop();
            return;
        }

        if (_taskProgressPopupSpinnerActive)
        {
            TaskProgressPopupSpinnerIcon.IsVisible = true;
            _taskProgressPopupSpinnerAngle = (_taskProgressPopupSpinnerAngle + 18) % 360;
            _taskProgressPopupSpinnerTransform ??= new RotateTransform(0);
            _taskProgressPopupSpinnerTransform.Angle = _taskProgressPopupSpinnerAngle;
            TaskProgressPopupSpinnerIcon.RenderTransform = _taskProgressPopupSpinnerTransform;
        }
    }

    private async void FadeOutPopup(Control popup)
    {
        popup.Opacity = 0;
        await Task.Delay(250);
        if (popup.Opacity < 0.5) popup.IsVisible = false;
    }

    private async Task InitializeStage3Async(CancellationToken cancellationToken)
    {
        if (_stage3Ready) return;

        SetTaskStatus(T("正在加载云端同步设置…"));
        _s3SyncStoredSettings = await _s3SyncService.LoadSettingsAsync(cancellationToken);
        SetTaskStatus(T("正在初始化阅读数据…"));
        await _readerData.InitializeAsync(cancellationToken);
        await _readerProgressRecovery.InitializeAsync(cancellationToken);
        await _readerReadingTimeRecovery.InitializeAsync(cancellationToken);
        SetTaskStatus(T("正在初始化同步记录…"));
        await _s3SyncService.InitializeDeletionTrackingAsync(cancellationToken, _s3SyncStoredSettings.DeviceId);
        SetTaskStatus(T("正在读取应用设置…"));
        _appSettings = await _appSettingsStore.LoadAsync(cancellationToken);
        _ = ApplyMcpRuntimeAsync(McpServerSettings.Normalize(_appSettings.McpServer));
        ViewModel.SortMode = ParseLibrarySortMode(_appSettings.LibrarySortMode);
        SetLibraryViewMode(ParseLibraryViewMode(_appSettings.LibraryViewMode), persist: false);
        ApplyMainAppearance();
        ApplyReaderAppearance();
        SyncReaderAppearanceControls();
        if (Application.Current is App app)
            app.ApplyLanguage(_appSettings.UiLanguage);
        RefreshLocalizedReadingMaterialsSourceFilter();
        LoadReaderVerticalDebugBoxesSetting();
        SetTaskStatus(T("正在检查 Calibre…"));
        await DetectCalibreAtStartupAsync(cancellationToken);
        SetTaskStatus(T("正在加载发送设置…"));
        _kindleEmailSettings = await _kindleEmailSettingsStore.LoadAsync(cancellationToken);
        RefreshS3SyncIndicatorFromSettings();
        PopulateSettingsControls();
        ConfigureAppSettingsAutoSave();
        SetTaskStatus(T("正在加载本地资源…"));
        await RefreshManagedResourcesAsync(cancellationToken);
        _stage3Ready = true;
        await RunAutoBackupIfNeededAsync(cancellationToken);
        if (_s3SyncStoredSettings.Settings.Enabled
            && _s3SyncStoredSettings.Settings.AutomaticSyncEnabled
            && _s3SyncStoredSettings.Settings.IsConfigured
            && _appSettings.NetworkEnabled)
        {
            _ = Dispatcher.UIThread.InvokeAsync(() => RunLifecycleS3SyncAsync());
        }

        // Startup layout can raise harmless change events. Equality checks in
        // the scheduler filter those without cancelling real user edits.
        await Dispatcher.UIThread.InvokeAsync(() => { });
        _appSettingsStartupSettled = true;
    }

    private void ShowLibraryPage()
    {
        if (BlockNavigationWhileTransferring()) return;
        if (_readingMaterialsExportMode) SetReadingMaterialsExportMode(false);
        ClearReadingMaterialBookRowSelection();
        ClearBookMultiSelection();
        WindowBrandText.IsVisible = false;
        SetSidebarActive(AllBooksButton);
        LibraryWorkspace.Opacity = 1;
        LibraryWorkspace.IsVisible = true;
        LibraryDetailPane.IsVisible = false;
        if (LibraryRoot.ColumnDefinitions.Count >= 3)
            LibraryRoot.ColumnDefinitions[2].Width = new GridLength(0);
        ReadingMaterialsPage.IsVisible = false;
        ReadingDashboardPage.IsVisible = false;
        SettingsPage.IsVisible = false;
    }

    private void ShowStage3Page(Control page, Button? activeButton = null)
    {
        if (BlockNavigationWhileTransferring()) return;
        if (_readingMaterialsExportMode && !ReferenceEquals(page, ReadingMaterialsPage))
            SetReadingMaterialsExportMode(false);
        if (!ReferenceEquals(page, ReadingMaterialsPage))
            ClearReadingMaterialBookRowSelection();
        ClearBookMultiSelection();
        WindowBrandText.IsVisible = false;
        activeButton ??= page switch
        {
            _ when ReferenceEquals(page, ReadingMaterialsPage) =>
                ReaderNotesNavigationButton,
            _ when ReferenceEquals(page, ReadingDashboardPage) => ReadingDashboardButton,
            _ => SettingsNavigationButton
        };
        SetSidebarActive(activeButton);
        LibraryWorkspace.IsVisible = false;
        LibraryDetailPane.IsVisible = false;
        if (LibraryRoot.ColumnDefinitions.Count >= 3)
            LibraryRoot.ColumnDefinitions[2].Width = new GridLength(0);
        if (!page.IsVisible)
            page.Opacity = 1;
        ReadingMaterialsPage.IsVisible = ReferenceEquals(page, ReadingMaterialsPage);
        ReadingDashboardPage.IsVisible = ReferenceEquals(page, ReadingDashboardPage);
        SettingsPage.IsVisible = ReferenceEquals(page, SettingsPage);
    }

    private bool BlockNavigationWhileTransferring()
    {
        if (!_isTransferring) return false;
        SetTaskStatus(T("正在发送书籍，完成或停止后才能切换功能区。"));
        ReportTransferTaskStage(() => T("正在发送，请完成或停止任务后再切换功能区。"));
        return true;
    }

    private void SetTransferNavigationEnabled(bool enabled)
    {
        Button[] navigationButtons =
        [
            AllBooksButton,
            CollectionsNavigationButton,
            ReaderNotesNavigationButton,
            ReadingDashboardButton,
            SettingsNavigationButton
        ];
        foreach (var button in navigationButtons)
            button.IsEnabled = enabled;
    }

    private void SetSidebarActive(Button activeButton)
    {
        Button[] buttons =
        [
            AllBooksButton,
            CollectionsNavigationButton,
            ReaderNotesNavigationButton,
            ReadingDashboardButton,
            SettingsNavigationButton
        ];
        foreach (var button in buttons)
            button.Classes.Remove("active");
        activeButton.Classes.Add("active");

        _activeNavigationSectionButton = activeButton switch
        {
            _ when ReferenceEquals(activeButton, ReaderNotesNavigationButton)
                || ReferenceEquals(activeButton, ReadingDashboardButton) => ReadingSectionButton,
            _ when ReferenceEquals(activeButton, SettingsNavigationButton) => SettingsNavigationButton,
            _ => BookManagementSectionButton
        };
        switch (_activeNavigationSectionButton)
        {
            case var section when ReferenceEquals(section, BookManagementSectionButton):
                BookManagementChildren.IsVisible = true;
                break;
            case var section when ReferenceEquals(section, SettingsNavigationButton):
                SettingsChildren.IsVisible = true;
                break;
            case var section when ReferenceEquals(section, ReadingSectionButton):
                ReadingChildren.IsVisible = true;
                break;
        }
        UpdateSidebarSectionVisuals();
    }
}
