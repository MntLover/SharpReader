using System.Diagnostics;
using Libzora.Core;

namespace Libzora;

public partial class MainWindow
{
    private IReadOnlyList<KindleReadingMaterialMatch> _readingMaterialMatches = [];

    private async Task MatchReadingMaterialSourcesAsync(KindleDevice device,
        IReadOnlyList<ReaderAnnotation> annotations, IReadOnlyList<ReaderBookmark> bookmarks,
        IReadOnlyList<KindleClipping> clippings)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCancellation.Token);
        _kindleClippingReadCancellation = cancellation;
        try
        {
            IReadOnlyList<KindleReadingMaterialMatch> matches = [];
            await TrackDeviceOperationAsync(async () =>
                matches = await _kindleAnnotationSync.MatchReadingMaterialsAsync(device,
                    DeviceBooks.Select(card => card.Book).ToArray(), _kindle!, annotations, bookmarks,
                    clippings, cancellation.Token));
            cancellation.Token.ThrowIfCancellationRequested();
            if (IsCurrentDevice(device)) _readingMaterialMatches = matches;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception exception)
        {
            // Failure to prove a correspondence must not hide either source.
            Debug.WriteLine($"Reading material source matching failed: {exception}");
        }
        finally
        {
            if (ReferenceEquals(_kindleClippingReadCancellation, cancellation)) _kindleClippingReadCancellation = null;
        }
    }

    private Stage3ReadingMaterialViewModel[] ProjectReadingMaterials(Stage3ReadingMaterialViewModel[] filtered, string source)
    {
        if (source != "all" || !_appSettings.ReadingMaterialsMergeSources) return filtered;
        var devices = filtered.Where(item => item.Source == ReadingMaterialSource.Device && item.KindleClipping is not null)
            .GroupBy(item => item.KindleClipping!.Id, StringComparer.Ordinal)
            .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.Single(), StringComparer.Ordinal);
        var matches = _readingMaterialMatches.GroupBy(match => (match.LocalRecordId, match.Type))
            .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.Single());
        var merged = new Dictionary<Stage3ReadingMaterialViewModel, Stage3ReadingMaterialViewModel>();
        var hiddenDevices = new HashSet<Stage3ReadingMaterialViewModel>();
        foreach (var local in filtered.Where(item => item.Source == ReadingMaterialSource.Local))
        {
            var key = local.LocalAnnotation is { } annotation ? (annotation.Id, KindleClippingType.Highlight)
                : local.LocalBookmark is { } bookmark ? (bookmark.Id, KindleClippingType.Bookmark) : (Guid.Empty, KindleClippingType.Unknown);
            if (matches.TryGetValue(key, out var match) && devices.TryGetValue(match.DeviceClippingId, out var device)
                && hiddenDevices.Add(device))
                merged[local] = new(local, device);
        }
        return filtered.Where(item => !hiddenDevices.Contains(item)).Select(item => merged.GetValueOrDefault(item) ?? item).ToArray();
    }

    private void DisposeReadingMaterialProjections()
    {
        foreach (var item in ReadingMaterials.Where(item => item.IsMerged)) item.Dispose();
    }

    private static Stage3ReadingMaterialViewModel[] ExpandReadingMaterialSources(IEnumerable<Stage3ReadingMaterialViewModel> items) =>
        items.SelectMany(item => item.SourceItems).Distinct().ToArray();
}
