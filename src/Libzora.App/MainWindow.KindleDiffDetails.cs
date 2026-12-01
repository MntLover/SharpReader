using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Libzora.Core;

namespace Libzora;

/// <summary>
/// Builds and shows the per-book breakdown of pending Kindle sync differences.
/// </summary>
public partial class MainWindow
{
    private static string DescribeKindleFullSyncSummary(
        KindleBookSyncPlan bookPlan,
        KindleAnnotationSyncPreview? annotationPreview,
        bool annotationSyncSupported)
    {
        var counts = new List<string>();
        var books = bookPlan.BooksToDevice.Count + bookPlan.BooksToComputer.Count;
        var bookmarks = annotationPreview is { HasChanges: true } ? annotationPreview.BookmarkDifferenceCount : 0;
        var annotations = annotationPreview is { HasChanges: true } ? annotationPreview.DifferenceCount - bookmarks : 0;
        if (books > 0) counts.Add(T("{0} 本书", books));
        if (bookmarks > 0) counts.Add(T("{0} 个书签", bookmarks));
        if (annotations > 0) counts.Add(T("{0} 条批注", annotations));

        var summary = string.Join(" · ", counts);
        if (!annotationSyncSupported || bookPlan.SkippedLocalBookCount + bookPlan.SkippedDeviceBookCount > 0
            || annotationPreview?.UnsupportedCount > 0 || annotationPreview?.SkippedBookCount > 0)
            summary += Environment.NewLine + T("部分内容不会同步，请查看详细差异。");
        return summary;
    }

    private void ShowKindleSyncDiffDetailsOverlay(
        KindleAnnotationSyncPreview? annotationPreview,
        KindleBookSyncPlan? bookPlan = null,
        bool annotationSyncSupported = true)
    {
        if (KindleSyncDiffDetailsOverlay is null || KindleSyncDiffDetailsBooksHost is null) return;

        KindleSyncDiffDetailsTitleText.Text = T("详细同步差异");
        KindleSyncDiffDetailsBooksHost.Children.Clear();

        var bookEntries = BuildKindleDiffBookEntries(annotationPreview, bookPlan);
        var subtitleParts = new List<string> { T("共 {0} 本书涉及差异", bookEntries.Count) };
        if (annotationPreview?.UnsupportedCount is > 0)
            subtitleParts.Add(T("其中 {0} 项暂不处理（位置无法确认、两端时间冲突，或电脑上已清空的笔记），将保持原样。", annotationPreview.UnsupportedCount));
        KindleSyncDiffDetailsSubtitleText.Text = string.Join(" · ", subtitleParts);

        var skippedFormats = (bookPlan?.SkippedLocalBookCount ?? 0) + (bookPlan?.SkippedDeviceBookCount ?? 0);
        if (skippedFormats > 0)
            KindleSyncDiffDetailsBooksHost.Children.Add(new TextBlock
            {
                Text = T("有 {0} 本书的格式暂不支持同步，两端内容保持原样。", skippedFormats),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                Foreground = AppAppearanceResources.GetBrush("MutedInkBrush")
            });
        if (!annotationSyncSupported)
            KindleSyncDiffDetailsBooksHost.Children.Add(new TextBlock
            {
                Text = T("• 书签、划线与批注：未检测到设备批注数据库，本次仅同步书籍。"),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                Foreground = AppAppearanceResources.GetBrush("MutedInkBrush")
            });

        if (annotationPreview?.SkippedBookCount is > 0)
        {
            KindleSyncDiffDetailsBooksHost.Children.Add(new TextBlock
            {
                Text = DescribeSkippedKindleAnnotationBooks(annotationPreview.SkippedBookCount, annotationPreview.SkippedBooks),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                Foreground = AppAppearanceResources.GetBrush("MutedInkBrush")
            });
        }

        if (bookEntries.Count == 0)
        {
            KindleSyncDiffDetailsBooksHost.Children.Add(new TextBlock
            {
                Text = T("暂无逐条明细可显示。"),
                FontSize = 13,
                Foreground = AppAppearanceResources.GetBrush("MutedInkBrush"),
                Margin = new Thickness(0, 8)
            });
        }
        else
        {
            foreach (var entry in bookEntries)
                KindleSyncDiffDetailsBooksHost.Children.Add(BuildKindleDiffBookCard(entry));
        }

        if (_confirmationCompletion is not null && ConfirmationOverlay is not null)
            ConfirmationOverlay.IsVisible = false;
        KindleSyncDiffDetailsOverlay.Opacity = 1;
        KindleSyncDiffDetailsOverlay.IsVisible = true;
        KindleSyncDiffDetailsCloseButton.Focus();
    }

    private void KindleSyncDiffDetailsCloseButton_Click(object? sender, RoutedEventArgs e)
    {
        if (KindleSyncDiffDetailsOverlay is not null)
            KindleSyncDiffDetailsOverlay.IsVisible = false;
        if (_confirmationCompletion is not null && ConfirmationOverlay is not null)
        {
            ConfirmationOverlay.Opacity = 1;
            ConfirmationOverlay.IsVisible = true;
            ConfirmationCancelButton.Focus();
        }
    }

    private sealed class KindleDiffBookEntry(string title)
    {
        public string Title { get; } = title;
        public List<string> Badges { get; } = [];
        public string? AnnotationStats { get; set; }
        public List<KindleAnnotationSyncDiffDetail> Items { get; } = [];
    }

    private static List<KindleDiffBookEntry> BuildKindleDiffBookEntries(
        KindleAnnotationSyncPreview? annotationPreview,
        KindleBookSyncPlan? bookPlan)
    {
        var entries = new List<KindleDiffBookEntry>();
        var byKey = new Dictionary<string, KindleDiffBookEntry>(StringComparer.OrdinalIgnoreCase);

        KindleDiffBookEntry GetOrAdd(string key, string title)
        {
            if (byKey.TryGetValue(key, out var existing)) return existing;
            var created = new KindleDiffBookEntry(string.IsNullOrWhiteSpace(title) ? T("未命名书籍") : title);
            byKey[key] = created;
            entries.Add(created);
            return created;
        }

        if (bookPlan is not null)
        {
            foreach (var book in bookPlan.BooksToDevice)
            {
                var entry = GetOrAdd("local:" + book.Id.ToString("N"), book.Title);
                entry.Badges.Add(T("电脑 → Kindle · 发送书籍"));
            }
            foreach (var deviceBook in bookPlan.BooksToComputer)
            {
                var entry = GetOrAdd("device:" + deviceBook.RelativePath, deviceBook.Title);
                entry.Badges.Add(T("Kindle → 电脑 · 导入书籍"));
            }
        }

        if (annotationPreview is not null)
        {
            foreach (var book in annotationPreview.Books
                         .Where(item => item.ChangesToComputer + item.ChangesToDevice > 0 || (item.DiffDetails?.Count ?? 0) > 0))
            {
                var key = book.LocalBookId != Guid.Empty
                    ? "local:" + book.LocalBookId.ToString("N")
                    : "device:" + book.DeviceRelativePath;
                var entry = GetOrAdd(key, book.LocalTitle);
                entry.AnnotationStats = DescribeKindleSyncBookCounts(book);
                if (book.DiffDetails is { Count: > 0 })
                    entry.Items.AddRange(book.DiffDetails);
            }
        }

        return entries;
    }

    private static string DescribeKindleSyncBookCounts(KindleAnnotationSyncBookSummary book) => T(
        "批注：电脑 {0} 条，Kindle {1} 条 · 书签：电脑 {2} 个，Kindle {3} 个 · 待同步 {4} 项",
        book.LocalCount, book.DeviceCount, book.LocalBookmarkCount, book.DeviceBookmarkCount,
        book.ChangesToComputer + book.ChangesToDevice);

    private static Border BuildKindleDiffBookCard(KindleDiffBookEntry entry)
    {
        var cardContent = new StackPanel { Spacing = 8 };
        cardContent.Children.Add(new TextBlock
        {
            Text = $"《{entry.Title}》",
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });

        var metaParts = new List<string>(entry.Badges);
        if (!string.IsNullOrWhiteSpace(entry.AnnotationStats))
            metaParts.Add(entry.AnnotationStats);
        if (metaParts.Count > 0)
        {
            cardContent.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", metaParts),
                FontSize = 12,
                Foreground = AppAppearanceResources.GetBrush("MutedInkBrush"),
                TextWrapping = TextWrapping.Wrap
            });
        }

        foreach (var item in entry.Items)
            cardContent.Children.Add(BuildKindleDiffItemRow(item));

        return new Border
        {
            Padding = new Thickness(12, 10),
            Background = AppAppearanceResources.GetBrush("PaperBrush"),
            BorderBrush = AppAppearanceResources.GetBrush("HairlineBrush"),
            BorderThickness = new Thickness(1),
            Child = cardContent
        };
    }

    private static Border BuildKindleDiffItemRow(KindleAnnotationSyncDiffDetail item)
    {
        var stack = new StackPanel { Spacing = 3 };
        var direction = item.Direction == KindleSyncDiffDirection.ToComputer
            ? T("Kindle → 电脑")
            : T("电脑 → Kindle");
        var kind = item.ItemKind switch
        {
            KindleSyncDiffItemKind.Bookmark => T("书签"),
            KindleSyncDiffItemKind.Note => item.IsNoteUpdate ? T("更新笔记") : T("笔记"),
            _ => T("划线")
        };
        stack.Children.Add(new TextBlock
        {
            Text = $"{direction} · {kind}",
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = AppAppearanceResources.GetBrush("InkBrush")
        });

        var excerpt = CollapseDiffSnippet(item.Excerpt);
        if (!string.IsNullOrWhiteSpace(excerpt))
        {
            stack.Children.Add(new TextBlock
            {
                Text = excerpt,
                FontSize = 12,
                Foreground = AppAppearanceResources.GetBrush("InkBrush"),
                TextWrapping = TextWrapping.Wrap
            });
        }

        var note = CollapseDiffSnippet(item.Note);
        if (!string.IsNullOrWhiteSpace(note))
        {
            stack.Children.Add(new TextBlock
            {
                Text = T("笔记：{0}", note),
                FontSize = 12,
                Foreground = AppAppearanceResources.GetBrush("MutedInkBrush"),
                TextWrapping = TextWrapping.Wrap
            });
        }

        return new Border
        {
            Padding = new Thickness(8, 6),
            Background = AppAppearanceResources.GetBrush("SoftHoverBrush"),
            BorderBrush = AppAppearanceResources.GetBrush("HairlineBrush"),
            BorderThickness = new Thickness(1, 0, 0, 0),
            Child = stack
        };
    }

    private static string CollapseDiffSnippet(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var compact = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return compact.Length <= 180 ? compact : compact[..177] + "…";
    }
}
