using System.Text.Json;
using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora.Tests;

public sealed class KindleDeviceIndexTests
{
    [Theory]
    [InlineData("foo.azw3", "documents", "documents/foo.azw3")]
    [InlineData(@"documents\sub\foo.azw3", "documents", "documents/sub/foo.azw3")]
    [InlineData("documents/foo.azw3", "documents", "documents/foo.azw3")]
    [InlineData("/documents/foo.azw3", "documents/", "documents/foo.azw3")]
    [InlineData("book.epub", "", "book.epub")]
    public void NormalizeKeyUnifiesTransportPaths(string relativePath, string booksDirectory, string expected)
    {
        Assert.Equal(expected, KindleDeviceIndex.NormalizeKey(relativePath, booksDirectory));
    }

    [Fact]
    public void EntryMatchesAllowsFatAndMtpTimestampToleranceAndRejectsSizeOrLargeDrift()
    {
        var baseTime = new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
        var entry = new KindleDeviceIndexEntry
        {
            RelativePath = "documents/book.azw3",
            Size = 1024,
            ModifiedAt = baseTime
        };

        Assert.True(entry.Matches(1024, baseTime));
        Assert.True(entry.Matches(1024, baseTime.AddSeconds(2)));
        Assert.True(entry.Matches(1024, baseTime.AddSeconds(-2.5)));
        Assert.True(entry.Matches(1024, baseTime.AddHours(1)));
        Assert.True(entry.Matches(1024, baseTime.AddHours(8)));
        Assert.True(entry.Matches(1024, baseTime.AddHours(-8)));
        Assert.True(entry.Matches(1024, baseTime.AddHours(16)));
        Assert.True(entry.Matches(1024, baseTime.AddMinutes(330)));
        Assert.True(entry.Matches(1024, baseTime.AddMinutes(345)));
        Assert.True(entry.Matches(1024, baseTime.AddHours(28)));
        Assert.False(entry.Matches(1024, baseTime.AddSeconds(3)));
        Assert.False(entry.Matches(1024, baseTime.AddMinutes(5)));
        Assert.False(entry.Matches(1024, baseTime.AddMinutes(14)));
        Assert.False(entry.Matches(1024, baseTime.AddHours(29)));
        Assert.False(entry.Matches(1025, baseTime));
        Assert.False(entry.Matches(1024, null));

        var nullTimeEntry = new KindleDeviceIndexEntry { Size = 1024, ModifiedAt = null };
        Assert.True(nullTimeEntry.Matches(1024, null));
        Assert.False(nullTimeEntry.Matches(1024, baseTime));
    }

    [Fact]
    public void BuildUpdatedDetectsChangesPreservesDeviceIdAndOmitsSensitiveFields()
    {
        var now = new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
        var entries = new[]
        {
            new KindleScanCacheEntry
            {
                DeviceIdentity = "SN-123",
                RelativePath = @"alpha.azw3",
                Size = 2048,
                ModifiedAt = now,
                Format = "azw3",
                Sha256 = "hash-alpha",
                Title = "Alpha Book",
                Authors = "Author A",
                CoverPath = @"C:\Users\secret\covers\alpha.jpg",
                ThumbnailFileName = "thumbnail_ASIN1_EBOK_portrait.jpg",
                IsDictionary = false
            }
        };

        var (firstDoc, firstChanged) = KindleDeviceIndex.BuildUpdated(null, entries, "documents");
        Assert.True(firstChanged);
        Assert.False(string.IsNullOrWhiteSpace(firstDoc.DeviceId));
        var indexed = Assert.Single(firstDoc.Entries);
        Assert.Equal("documents/alpha.azw3", indexed.RelativePath);
        Assert.Equal("thumbnail_ASIN1_EBOK_portrait.jpg", indexed.ThumbnailFileName);

        var json = KindleDeviceIndex.Serialize(firstDoc);
        Assert.DoesNotContain("CoverPath", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SN-123", json, StringComparison.OrdinalIgnoreCase);

        // Identical scan with different slash/prefix style must report Changed == false.
        var sameScanFromMassStorage = new[]
        {
            new KindleScanCacheEntry
            {
                DeviceIdentity = "DRIVE-E",
                RelativePath = @"documents\alpha.azw3",
                Size = 2048,
                ModifiedAt = now.AddSeconds(1.5),
                Format = "azw3",
                Sha256 = "hash-alpha",
                Title = "Alpha Book",
                Authors = "Author A",
                ThumbnailFileName = "thumbnail_ASIN1_EBOK_portrait.jpg",
                HasEmbeddedCover = true,
                IsDictionary = false
            }
        };
        var (unchangedDoc, secondChanged) = KindleDeviceIndex.BuildUpdated(firstDoc, sameScanFromMassStorage, "documents");
        Assert.False(secondChanged);
        Assert.Equal(firstDoc.DeviceId, unchangedDoc.DeviceId);

        // Adding a book flips Changed == true while preserving DeviceId.
        var addedScan = sameScanFromMassStorage.Append(new KindleScanCacheEntry
        {
            RelativePath = "documents/beta.epub",
            Size = 512,
            ModifiedAt = now,
            Format = "epub",
            Sha256 = "hash-beta",
            Title = "Beta Book",
            Authors = "Author B"
        });
        var (updatedDoc, thirdChanged) = KindleDeviceIndex.BuildUpdated(firstDoc, addedScan, "documents");
        Assert.True(thirdChanged);
        Assert.Equal(firstDoc.DeviceId, updatedDoc.DeviceId);
        Assert.Equal(2, updatedDoc.Entries.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{not valid json")]
    [InlineData("{\"Version\":99,\"Entries\":[]}")]
    public void TryParseRejectsCorruptOrUnsupportedIndex(string? payload)
    {
        Assert.Null(KindleDeviceIndex.TryParse(payload));
    }

    [Fact]
    public void ProfileHelpersExposeRootIndexAndDirectorySkippingRules()
    {
        Assert.True(ReaderDeviceProfiles.Kindle.SupportsRootIndex);
        Assert.False(ReaderDeviceProfiles.Kobo.SupportsRootIndex);

        Assert.True(ReaderDeviceProfiles.Kindle.ShouldSkipBookDirectory("Book.sdr", isRootLevel: true));
        Assert.True(ReaderDeviceProfiles.Kindle.ShouldSkipBookDirectory(".hidden", isRootLevel: true));
        Assert.True(ReaderDeviceProfiles.Kindle.ShouldSkipBookDirectory("system", isRootLevel: false));
        Assert.True(ReaderDeviceProfiles.Kindle.ShouldSkipBookDirectory("fonts", isRootLevel: true));
        Assert.True(ReaderDeviceProfiles.Kindle.ShouldSkipBookDirectory("dictionaries", isRootLevel: true));
        Assert.False(ReaderDeviceProfiles.Kindle.ShouldSkipBookDirectory("Fiction", isRootLevel: true));
    }

    [Fact]
    public void AnnotationReadCacheHitsOnMatchingFingerprintAndInvalidatesDevice()
    {
        var cache = new KindleAnnotationReadCache();
        var fp1 = KindleAnnotationReadCache.BuildFingerprint(
            "DEV-1",
            100,
            [("system/ksdk/.annotations/amzn1.account.A/ksdk_annotation_v1.db", 4096, 1000L)],
            ["book.sdr"]);
        var fp2 = KindleAnnotationReadCache.BuildFingerprint(
            "DEV-1",
            100,
            [("system/ksdk/.annotations/amzn1.account.A/ksdk_annotation_v1.db", 4096, 2000L)],
            ["book.sdr"]);

        IReadOnlyList<KindleClipping> notes = [new KindleClipping { Id = "k1", BookTitle = "Test" }];
        cache.Set("DEV-1", fp1, notes);

        Assert.True(cache.TryGet("DEV-1", fp1, out var hit));
        Assert.Single(hit);
        Assert.False(cache.TryGet("DEV-1", fp2, out _));
        Assert.False(cache.TryGet("DEV-2", fp1, out _));

        cache.InvalidateDevice("DEV-1");
        Assert.False(cache.TryGet("DEV-1", fp1, out _));
    }

    [Fact]
    public void BuildUpdatedPreservesMissingEnrichedEntriesStillPresentOnDeviceAndDropsDeleted()
    {
        var now = new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
        var existing = new KindleDeviceIndexDocument
        {
            Version = KindleDeviceIndex.CurrentVersion,
            DeviceId = "DEV-ID",
            UpdatedAt = now.AddMinutes(-10),
            Entries =
            [
                new KindleDeviceIndexEntry
                {
                    RelativePath = "documents/timed-out.azw3",
                    Size = 1000,
                    ModifiedAt = now,
                    Format = "azw3",
                    Sha256 = "hash-timed-out",
                    Title = "Timed Out Book",
                    Authors = "Author",
                    HasEmbeddedCover = true
                },
                new KindleDeviceIndexEntry
                {
                    RelativePath = "documents/deleted.azw3",
                    Size = 2000,
                    ModifiedAt = now,
                    Format = "azw3",
                    Sha256 = "hash-deleted",
                    Title = "Deleted Book",
                    Authors = "Author"
                }
            ]
        };

        var enumerated = new[]
        {
            new KindleBook { RelativePath = "documents/timed-out.azw3", Size = 1000, ModifiedAt = now },
            new KindleBook { RelativePath = "documents/new.azw3", Size = 3000, ModifiedAt = now }
        };
        var currentEntries = new[]
        {
            new KindleScanCacheEntry
            {
                RelativePath = "documents/new.azw3",
                Size = 3000,
                ModifiedAt = now,
                Format = "azw3",
                Sha256 = "hash-new",
                Title = "New Book",
                Authors = "Author",
                HasEmbeddedCover = true
            }
        };

        var (updated, changed) = KindleDeviceIndex.BuildUpdated(existing, currentEntries, "documents", enumerated);
        Assert.True(changed);
        Assert.Equal("DEV-ID", updated.DeviceId);
        Assert.Equal(2, updated.Entries.Count);
        var preserved = Assert.Single(updated.Entries, e => e.RelativePath == "documents/timed-out.azw3");
        Assert.Equal("hash-timed-out", preserved.Sha256);
        Assert.True(preserved.HasEmbeddedCover);
        Assert.DoesNotContain(updated.Entries, e => e.RelativePath == "documents/deleted.azw3");
        Assert.Contains(updated.Entries, e => e.RelativePath == "documents/new.azw3" && e.HasEmbeddedCover);
    }
}
