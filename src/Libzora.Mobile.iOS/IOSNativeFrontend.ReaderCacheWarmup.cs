#if LIBZORA_SWIFT_UI
using Libzora.ApplicationServices;
using Libzora.Core;
using Libzora.Infrastructure;
using Libzora.Layout;
using Libzora.Mobile;
using UIKit;

namespace Libzora.iOSHead;

internal sealed partial class IOSNativeFrontend
{
    private MobileReaderCacheWarmup _readerCacheWarmup = null!;
    private readonly MobileReaderWarmupCatalog _readerCacheCatalog = new();
    private bool _readerCacheOpening;
    private bool _readerCacheForeground;
    private int _readerCacheMaintenance;
    private bool _readerFontCatalogWarmed;

    private void InitializeReaderCacheWarmup()
    {
        _readerCacheWarmup = new MobileReaderCacheWarmup(PrewarmBookAsync);
        _readerCacheForeground = UIApplication.SharedApplication.ApplicationState == UIApplicationState.Active;
        _ = _readerCacheWarmup.SetEnabledAsync(_shell.Preferences.Current.PrecacheOnImport);
        UpdateReaderCacheWarmupState();
    }

    private void UpdateReaderCacheWarmupState()
    {
        if (!_readerCacheForeground || _reader is not null || _readerCacheOpening
            || _readerCacheMaintenance > 0 || MobileDataCoordinator.IsRestartRequired)
            _ = _readerCacheWarmup.PauseAsync();
        else
        {
            _readerCacheWarmup.Enqueue(_readerCacheCatalog.PendingBooks);
            _readerCacheWarmup.Resume();
        }
    }

    private void PlanLibraryReaderWarmup(IReadOnlyList<Book> books, IReadOnlyList<ReadingDashboardBook> reading)
    {
        var recent = reading.GroupBy(book => book.BookId)
            .ToDictionary(group => group.Key, group => group.Max(book => book.UpdatedAt));
        var indent = _shell.Preferences.Current.ReaderParagraphIndent;
        _readerCacheCatalog.Update(books
            .Where(book => book.Files.Any(file => file.Format.Trim().TrimStart('.').ToLowerInvariant() is "epub" or "azw3" or "mobi" or "txt"))
            .OrderByDescending(book => recent.GetValueOrDefault(book.Id))
            .ThenByDescending(book => book.UpdatedAt)
            .Select(book => (book.Id, $"{indent}:{recent.GetValueOrDefault(book.Id):O}:"
                + string.Join(';', book.Files.Select(file => $"{file.Id}:{file.Sha256}:{file.RelativePath}:{file.Size}:"
                    + IsReaderCacheFilePresent(file))))));

        UpdateReaderCacheWarmupState();
    }

    private bool IsReaderCacheFilePresent(BookFile file)
    {
        try { return File.Exists(_shell.Modules.Library.Books.GetAbsoluteFilePath(file)); }
        catch (Exception exception) when (exception is not OutOfMemoryException) { return false; }
    }

    private async Task PrewarmBookAsync(Guid bookId, CancellationToken token)
    {
        var version = _readerCacheCatalog.Version(bookId);
        try { await PrewarmBookCoreAsync(bookId, token).ConfigureAwait(false); }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                // Failed preparation is also attempted only once per version;
                // foreground opening retains its ordinary error/fallback path.
                _readerCacheCatalog.Complete(bookId, version);
                // Refill the bounded queue, including libraries larger than 128.
                _readerCacheWarmup.Enqueue(_readerCacheCatalog.PendingBooks);
            }
        }
    }

    private async Task PrewarmBookCoreAsync(Guid bookId, CancellationToken token)
    {
        // Give the shelf/import completion frame time to display and allow an
        // immediate foreground open to cancel this work before parsing starts.
        await Task.Delay(250, token).ConfigureAwait(false);
        using var operation = MobileDataCoordinator.TryBeginOperation();
        if (operation is null) return;
        var modules = _shell.Modules;
        if (!_readerFontCatalogWarmed)
        {
            // The native reader asks for these catalogs too. Move their
            // one-time discovery off the first book's display/3D critical path.
            await modules.Library.Fonts.ListAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            _ = SystemFontCatalog.CjkFonts;
            _ = SystemFontCatalog.LatinFonts;
            token.ThrowIfCancellationRequested();
            _readerFontCatalogWarmed = true;
        }
        await modules.Library.Books.InitializeAsync(token).ConfigureAwait(false);
        var book = await modules.Library.Books.GetBookAsync(bookId, token).ConfigureAwait(false);
        if (book is null) return;
        var positions = new List<ReaderProgressRow>();
        foreach (var candidate in book.Files.Where(IOSNativeBookLibraryPolicy.IsReadable))
            if (await modules.Reader.Data.GetProgressAsync(candidate.Id, token).ConfigureAwait(false) is { } position)
                positions.Add(position);
        var file = IOSNativeBookLibraryPolicy.MostRecentlyReadFile(book, positions)
            ?? new[] { "epub", "pdf", "azw3", "mobi", "txt" }.Select(format => book.Files.FirstOrDefault(candidate =>
                candidate.Format.Trim().TrimStart('.').Equals(format, StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault(candidate => candidate is not null);
        if (file is null || file.Format.Trim().TrimStart('.').ToLowerInvariant() is not ("epub" or "azw3" or "mobi" or "txt")) return;
        var sourcePath = modules.Library.Books.GetAbsoluteFilePath(file);
        if (!File.Exists(sourcePath)) return;
        var hash = string.IsNullOrWhiteSpace(file.Sha256)
            ? await Hashing.Sha256Async(sourcePath, token).ConfigureAwait(false) : file.Sha256;
        var format = file.Format.Trim().TrimStart('.').ToLowerInvariant();
        var epubPath = sourcePath;
        if (format != "epub")
        {
            var converted = await modules.Reader.FormatCache.PrepareEpubAsync(sourcePath, hash, format, token).ConfigureAwait(false);
            epubPath = converted.EpubPath;
        }
        // Safe versioned extraction/index is durable, unlike screen-specific
        // pagination. It removes whole-book disk work from subsequent opens.
        var document = await modules.Reader.Preparation.PrepareAsync(epubPath, hash, token).ConfigureAwait(false);
        if (!_readerCacheCatalog.ShouldWarmChapter(bookId) && _readerCacheCatalog.Version(bookId) is not null) return;
        var progress = positions.FirstOrDefault(position => position.BookFileId == file.Id);
        var restored = progress is null ? null : ReaderResourcePolicy.RestoreProgress(document, progress);
        var readingChapters = document.Chapters
            .Where(path => !document.AuxiliaryChapters.Contains(path, StringComparer.Ordinal)).ToArray();
        if (document.Chapters.Count == 0) return;
        var targetPath = document.Chapters[Math.Clamp(restored?.ChapterIndex ?? 0, 0, document.Chapters.Count - 1)];
        var preferred = Array.IndexOf(readingChapters, targetPath);
        NativeReaderHost.PrewarmChapterContent(readingChapters,
            _shell.Preferences.Current.ReaderParagraphIndent, token, Math.Max(0, preferred));
    }

    private async Task PauseReaderCacheMaintenanceAsync(bool discardPending = false)
    {
        Interlocked.Increment(ref _readerCacheMaintenance);
        await _readerCacheWarmup.PauseAsync();
        if (discardPending)
        {
            await _readerCacheWarmup.SetEnabledAsync(false);
            _readerCacheCatalog.Clear();
            _readerFontCatalogWarmed = false;
        }
    }

    private async Task ResumeReaderCacheMaintenanceAsync()
    {
        if (Interlocked.Decrement(ref _readerCacheMaintenance) == 0)
            await _readerCacheWarmup.SetEnabledAsync(_shell.Preferences.Current.PrecacheOnImport);
        UpdateReaderCacheWarmupState();
    }
}
#endif
