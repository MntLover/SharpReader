using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora.Tests;

public sealed partial class KindleAnnotationSyncServiceTests
{
    [Fact]
    public async Task DisplayMatchingProvesHighlightAndBookmarkPositionsWithoutWriting()
    {
        var root = TestHelpers.CreateTempDirectory();
        try
        {
            var s = await Setup(root);
            var local = Local(s, "", DateTimeOffset.UtcNow);
            var record = DeviceHighlight(s);
            Assert.True(s.Raw.ExtractBookmarkAnchorAt(record.Start, out var quote, out var prefix, out var suffix, out _));
            var bookmark = new ReaderBookmark
            {
                BookId = s.Book.Id, BookFileId = s.File.Id, Quote = quote,
                ContentPosition = new ReaderContentPosition { TextOffset = 0, AnchorQuote = quote, AnchorPrefix = prefix, AnchorSuffix = suffix }
            };
            var fake = Fake(s, []);
            var clips = new[]
            {
                new KindleClipping { Id = "kindle-db:book:highlight", SourceBook = record.Book, Type = KindleClippingType.Highlight,
                    StartPosition = record.Start, EndPosition = record.End, Content = "你好， 世界。😀" },
                new KindleClipping { Id = "kindle-db:book:bookmark", SourceBook = record.Book, Type = KindleClippingType.Bookmark,
                    StartPosition = record.Start, EndPosition = record.Start, Content = "书签" }
            };
            var matches = await s.Sync.MatchReadingMaterialsAsync(s.Device, [s.DeviceBook], fake, [local], [bookmark], clips);
            Assert.Equal(2, matches.Count);
            Assert.Contains(matches, match => match.LocalRecordId == local.Id && match.Type == KindleClippingType.Highlight);
            Assert.Contains(matches, match => match.LocalRecordId == bookmark.Id && match.Type == KindleClippingType.Bookmark);
            Assert.Equal(0, fake.WriteCount);
            Assert.Empty(await s.Reader.GetAnnotationsAsync(s.File.Id));
        }
        finally { TestHelpers.TryDelete(root); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisplayMatchingUsesTheSameHighlightNotePairAsTheList(bool conflict)
    {
        var root = TestHelpers.CreateTempDirectory();
        try
        {
            var s = await Setup(root);
            var local = Local(s, "test", DateTimeOffset.UtcNow);
            var record = DeviceHighlight(s);
            var highlight = new KindleClipping
            {
                Id = "kindle-db:book:highlight", SourceBook = record.Book, BookTitle = s.Book.Title,
                Type = KindleClippingType.Highlight, StartPosition = record.Start, EndPosition = record.End,
                Metadata = $"位置 {record.Start}-{record.End}", Content = local.SelectedText
            };
            var note = new KindleClipping
            {
                Id = "kindle-db:book:note", SourceBook = record.Book, BookTitle = s.Book.Title,
                Type = KindleClippingType.Note, StartPosition = record.End, EndPosition = record.End,
                Metadata = $"位置 {record.End}", Content = conflict ? "different note" : "test"
            };
            var fake = Fake(s, []);
            var matches = await s.Sync.MatchReadingMaterialsAsync(s.Device, [s.DeviceBook], fake, [local], [], [highlight, note]);
            if (conflict) Assert.Empty(matches);
            else Assert.Equal(local.Id, Assert.Single(matches).LocalRecordId);
            Assert.Equal(0, fake.WriteCount);
        }
        finally { TestHelpers.TryDelete(root); }
    }

    [Theory]
    [InlineData("wrong-book")]
    [InlineData("different-position")]
    [InlineData("conflicting-note")]
    [InlineData("duplicate-local")]
    [InlineData("duplicate-device")]
    public async Task DisplayMatchingNeverMergesAmbiguousOrConflictingRecords(string reason)
    {
        var root = TestHelpers.CreateTempDirectory();
        try
        {
            var s = await Setup(root);
            var local = Local(s, reason == "conflicting-note" ? "Keep my note" : "", DateTimeOffset.UtcNow);
            var record = DeviceHighlight(s);
            var clip = new KindleClipping
            {
                Id = "kindle-db:book:highlight", SourceBook = reason == "wrong-book" ? new("other-edition", null, null) : record.Book,
                Type = KindleClippingType.Highlight, StartPosition = record.Start + (reason == "different-position" ? 8 : 0),
                EndPosition = record.End, Content = local.SelectedText
            };
            var locals = reason == "duplicate-local" ? new[] { local, Local(s, "", local.UpdatedAt) } : [local];
            var clips = reason == "duplicate-device" ? new[] { clip, new KindleClipping
            {
                Id = "kindle-db:book:second", SourceBook = clip.SourceBook, Type = clip.Type,
                StartPosition = clip.StartPosition, EndPosition = clip.EndPosition, Content = clip.Content
            } } : [clip];
            var fake = Fake(s, []);
            Assert.Empty(await s.Sync.MatchReadingMaterialsAsync(s.Device, [s.DeviceBook], fake, locals, [], clips));
            Assert.Equal(0, fake.WriteCount);
        }
        finally { TestHelpers.TryDelete(root); }
    }
}
