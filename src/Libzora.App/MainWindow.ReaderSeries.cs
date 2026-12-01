using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Libzora.Core;

namespace Libzora;

/// <summary>
/// Multi-volume series switcher and end-of-book next-volume prompt inside the reader.
/// </summary>
public partial class MainWindow
{
    private IReadOnlyList<Book> _readerSeriesVolumes = [];
    private int _readerSeriesCurrentIndex = -1;
    private string? _readerSeriesTitle;
    private bool _readerNextVolumeBannerDismissed;

    private void ResetReaderSeriesSession()
    {
        _readerSeriesVolumes = [];
        _readerSeriesCurrentIndex = -1;
        _readerSeriesTitle = null;
        _readerNextVolumeBannerDismissed = false;
        if (ReaderSeriesButton is not null)
            ReaderSeriesButton.IsVisible = false;
        if (ReaderNextVolumeBanner is not null)
            ReaderNextVolumeBanner.IsVisible = false;
    }

    private async Task RefreshReaderSeriesContextAsync(
        BookCardViewModel card,
        CancellationToken cancellationToken)
    {
        ResetReaderSeriesSession();
        IReadOnlyList<Book> volumes = [];
        string? seriesTitle = null;

        if (!string.IsNullOrWhiteSpace(card.Book.Series))
        {
            var matches = await _library.SearchFilteredAsync(
                series: card.Book.Series.Trim(),
                sortMode: LibrarySortMode.SeriesAscending,
                cancellationToken: cancellationToken);
            if (matches.Count > 1)
            {
                volumes = matches
                    .OrderBy(book => book.SeriesIndex ?? double.PositiveInfinity)
                    .ThenBy(book => book.Title, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(book => book.Id)
                    .ToArray();
                seriesTitle = card.Book.Series.Trim();
            }
        }
        else
        {
            var stack = ViewModel.ShelfBooks.FirstOrDefault(s =>
                s.IsSeriesStack && s.SeriesMembers.Any(m => m.Book.Id == card.Book.Id));
            if (stack is not null)
            {
                var ordered = OrderLocalSeriesMembers(stack);
                volumes = ordered.Select(member => member.Book).ToArray();
                seriesTitle = stack.SeriesTitle ?? stack.DisplayTitle;
            }
            else
            {
                var allBooks = await _library.SearchFilteredAsync(cancellationToken: cancellationToken);
                var stacks = BookSeriesGrouping.Stacks(allBooks.Select(book => new BookSeriesCandidate(
                    book.Id.ToString("N"),
                    book.Title,
                    book.Authors,
                    book.Series,
                    book.SeriesIndex,
                    book.Files.Select(file => Path.GetFileNameWithoutExtension(file.RelativePath)).ToArray())));
                var targetId = card.Book.Id.ToString("N");
                var matchedStack = stacks.FirstOrDefault(s =>
                    s.Members.Any(member => string.Equals(member.Id, targetId, StringComparison.Ordinal)));
                if (matchedStack is not null)
                {
                    var byId = allBooks.ToDictionary(book => book.Id.ToString("N"), StringComparer.Ordinal);
                    volumes = matchedStack.Members
                        .Where(member => byId.ContainsKey(member.Id))
                        .Select(member => byId[member.Id])
                        .ToArray();
                    seriesTitle = matchedStack.Title;
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (volumes.Count < 2) return;

        var currentIndex = -1;
        for (var i = 0; i < volumes.Count; i++)
        {
            if (volumes[i].Id == card.Book.Id)
            {
                currentIndex = i;
                break;
            }
        }
        if (currentIndex < 0) return;

        _readerSeriesVolumes = volumes;
        _readerSeriesCurrentIndex = currentIndex;
        _readerSeriesTitle = seriesTitle ?? card.Book.Series ?? card.Title;

        if (ReaderSeriesButton is not null)
        {
            var label = T("系列分册：{0}（{1}/{2}）", _readerSeriesTitle, currentIndex + 1, volumes.Count);
            ToolTip.SetTip(ReaderSeriesButton, label);
            AutomationProperties.SetName(ReaderSeriesButton, label);
            ReaderSeriesButton.IsVisible = true;
        }
    }

    private void ReaderSeriesButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control anchor || _readerSeriesVolumes.Count < 2) return;
        var flyout = new MenuFlyout();

        var hasPrevious = _readerSeriesCurrentIndex > 0;
        var prevItem = CreateMenuItem(T("上一册"), () =>
            hasPrevious
                ? OpenReaderSeriesVolumeAsync(_readerSeriesVolumes[_readerSeriesCurrentIndex - 1])
                : Task.CompletedTask);
        prevItem.IsEnabled = hasPrevious;
        flyout.Items.Add(prevItem);

        var hasNext = _readerSeriesCurrentIndex >= 0 && _readerSeriesCurrentIndex + 1 < _readerSeriesVolumes.Count;
        var nextItem = CreateMenuItem(T("下一册"), () =>
            hasNext
                ? OpenReaderSeriesVolumeAsync(_readerSeriesVolumes[_readerSeriesCurrentIndex + 1])
                : Task.CompletedTask);
        nextItem.IsEnabled = hasNext;
        flyout.Items.Add(nextItem);
        flyout.Items.Add(new Separator());

        for (var i = 0; i < _readerSeriesVolumes.Count; i++)
        {
            var volume = _readerSeriesVolumes[i];
            var isCurrent = i == _readerSeriesCurrentIndex;
            var label = SeriesVolumeLabel(volume.SeriesIndex, volume.Title);
            if (volume.ReadingStatus == LibraryReadingStatus.Finished && !isCurrent)
                label = $"{label} · ✓";
            var item = new MenuItem
            {
                Header = label,
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = isCurrent
            };
            ApplyLegacyMenuItemSize(item);
            item.Click += async (_, _) =>
            {
                if (!isCurrent)
                    await OpenReaderSeriesVolumeAsync(volume);
            };
            flyout.Items.Add(item);
        }

        AttachInstantMenuHover(flyout);
        flyout.ShowAt(anchor);
    }

    private void TryShowReaderNextVolumePrompt()
    {
        if (_readerSeriesCurrentIndex < 0
            || _readerSeriesCurrentIndex + 1 >= _readerSeriesVolumes.Count
            || _readerNextVolumeBannerDismissed
            || ReaderNextVolumeBanner is null)
            return;

        var next = _readerSeriesVolumes[_readerSeriesCurrentIndex + 1];
        ReaderNextVolumeText.Text = T("本册已读完 · 下一册：《{0}》", next.Title);
        ReaderNextVolumeBanner.IsVisible = true;
    }

    private void HideReaderNextVolumePrompt(bool markDismissed = false)
    {
        if (markDismissed)
            _readerNextVolumeBannerDismissed = true;
        if (ReaderNextVolumeBanner is not null)
            ReaderNextVolumeBanner.IsVisible = false;
    }

    private async void ReaderNextVolumeOpenButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_readerSeriesCurrentIndex < 0 || _readerSeriesCurrentIndex + 1 >= _readerSeriesVolumes.Count)
            return;
        var next = _readerSeriesVolumes[_readerSeriesCurrentIndex + 1];
        await OpenReaderSeriesVolumeAsync(next, markCurrentFinished: true);
    }

    private void ReaderNextVolumeDismissButton_Click(object? sender, RoutedEventArgs e) =>
        HideReaderNextVolumePrompt(markDismissed: true);

    private async Task OpenReaderSeriesVolumeAsync(Book targetBook, bool markCurrentFinished = false)
    {
        if (_bookOpenInProgress > 0 || Volatile.Read(ref _readerCloseInProgress) != 0)
            return;

        if (markCurrentFinished && _readerBookCard is { } currentCard)
        {
            try
            {
                var latest = await _library.GetBookAsync(currentCard.Book.Id, _lifetimeCancellation.Token);
                if (latest is not null && latest.ReadingStatus != LibraryReadingStatus.Finished)
                {
                    latest.ReadingStatus = LibraryReadingStatus.Finished;
                    await _library.UpdateMetadataAsync(latest, _lifetimeCancellation.Token);
                    await _readerData.MarkBookFinishedAsync(latest, _lifetimeCancellation.Token);
                    currentCard.Book.ReadingStatus = LibraryReadingStatus.Finished;
                    currentCard.Refresh(unloadCover: false);
                }
            }
            catch
            {
            }
        }

        await CloseReaderCoreAsync(animate: false);
        if (_lifetimeCancellation.IsCancellationRequested) return;

        var fresh = await _library.GetBookAsync(targetBook.Id, _lifetimeCancellation.Token) ?? targetBook;
        var card = ViewModel.Books.FirstOrDefault(candidate => candidate.Book.Id == fresh.Id);
        if (card is null)
        {
            card = new BookCardViewModel(fresh, _paths.Data);
        }
        else
        {
            var stack = ViewModel.ShelfBooks.FirstOrDefault(s =>
                s.IsSeriesStack && s.SeriesMembers.Any(m => m.Book.Id == card.Book.Id));
            if (stack is not null)
                ViewModel.PromoteSeriesVolume(stack, card);
        }

        await OpenBookAsync(card);
    }
}
