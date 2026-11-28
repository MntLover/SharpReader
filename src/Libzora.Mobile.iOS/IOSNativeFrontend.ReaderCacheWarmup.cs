#if LIBZORA_SWIFT_UI
using Libzora.Infrastructure;
using Libzora.Mobile;
using UIKit;

namespace Libzora.iOSHead;

internal sealed partial class IOSNativeFrontend
{
    private MobileReaderCacheWarmup _readerCacheWarmup = null!;
    private bool _readerCacheOpening;
    private bool _readerCacheForeground;
    private int _readerCacheMaintenance;

    private void InitializeReaderCacheWarmup()
    {
        _readerCacheWarmup = new MobileReaderCacheWarmup(PrewarmImportedBookAsync);
        _readerCacheForeground = UIApplication.SharedApplication.ApplicationState == UIApplicationState.Active;
        _ = _readerCacheWarmup.SetEnabledAsync(_shell.Preferences.Current.PrecacheOnImport);
        UpdateReaderCacheWarmupState();
    }

    private void UpdateReaderCacheWarmupState()
    {
        if (!_readerCacheForeground || _reader is not null || _readerCacheOpening
            || _readerCacheMaintenance > 0 || MobileDataCoordinator.IsRestartRequired)
            _ = _readerCacheWarmup.PauseAsync();
        else _readerCacheWarmup.Resume();
    }

    private async Task PrewarmImportedBookAsync(Guid bookId, CancellationToken token)
    {
        // Give the import completion frame and single-file automatic open a
        // chance to claim foreground priority before starting disk/parse work.
        await Task.Delay(250, token).ConfigureAwait(false);
        using var operation = MobileDataCoordinator.TryBeginOperation();
        if (operation is null) return;
        var modules = _shell.Modules;
        await modules.Library.Books.InitializeAsync(token).ConfigureAwait(false);
        var book = await modules.Library.Books.GetBookAsync(bookId, token).ConfigureAwait(false);
        if (book is null) return;
        var file = new[] { "epub", "azw3", "mobi", "txt" }
            .Select(format => book.Files.FirstOrDefault(candidate => candidate.Format.TrimStart('.').Equals(format, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(candidate => candidate is not null);
        if (file is null) return;
        var sourcePath = modules.Library.Books.GetAbsoluteFilePath(file);
        if (!File.Exists(sourcePath)) return;
        var hash = string.IsNullOrWhiteSpace(file.Sha256)
            ? await Hashing.Sha256Async(sourcePath, token).ConfigureAwait(false) : file.Sha256;
        var format = file.Format.TrimStart('.').ToLowerInvariant();
        var epubPath = sourcePath;
        if (format != "epub")
        {
            var converted = await modules.Reader.FormatCache.PrepareEpubAsync(sourcePath, hash, format, token).ConfigureAwait(false);
            epubPath = converted.EpubPath;
        }
        // This is the same versioned, safe extraction/index cache consumed by
        // PrepareProgressiveAsync after a restart. Only a tiny parsed opening
        // window is retained in process memory; no screen-specific pages are saved.
        var document = await modules.Reader.Preparation.PrepareAsync(epubPath, hash, token).ConfigureAwait(false);
        NativeReaderHost.PrewarmChapterContent(
            document.Chapters.Where(path => !document.AuxiliaryChapters.Contains(path, StringComparer.Ordinal)),
            _shell.Preferences.Current.ReaderParagraphIndent, token);
    }

    private async Task PauseReaderCacheMaintenanceAsync(bool discardPending = false)
    {
        Interlocked.Increment(ref _readerCacheMaintenance);
        await _readerCacheWarmup.PauseAsync();
        if (discardPending) await _readerCacheWarmup.SetEnabledAsync(false);
    }

    private async Task ResumeReaderCacheMaintenanceAsync()
    {
        if (Interlocked.Decrement(ref _readerCacheMaintenance) == 0)
            await _readerCacheWarmup.SetEnabledAsync(_shell.Preferences.Current.PrecacheOnImport);
        UpdateReaderCacheWarmupState();
    }
}
#endif
