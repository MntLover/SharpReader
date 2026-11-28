namespace Libzora;

public sealed partial class NativeReaderHost
{
    /// <summary>Warms a small font-independent opening window, never a whole book's layouts or pixels.</summary>
    public static void PrewarmChapterContent(IEnumerable<string> chapters, bool paragraphIndent, CancellationToken token)
    {
        foreach (var path in chapters.Take(2))
        {
            token.ThrowIfCancellationRequested();
            NativeReaderChapterContentCache.Shared.Load(path, paragraphIndent, null, token);
        }
    }
}
