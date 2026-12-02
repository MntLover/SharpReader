using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora;

public sealed class DesktopReaderHostFactory : IReaderHostFactory
{
    private readonly IPdfDocumentFactory _pdfDocuments;

    public DesktopReaderHostFactory(IPdfDocumentFactory? pdfDocuments = null) =>
        _pdfDocuments = pdfDocuments ?? new PdfiumDocumentFactory();

    public IReaderHost Create(ReaderHostFormat format) => format switch
    {
        ReaderHostFormat.Epub => new NativeReaderHost { UseCachedPaginatedRendering = true },
        ReaderHostFormat.Pdf => new NativePdfReaderHost(_pdfDocuments),
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    public bool IsCompatible(IReaderHost host, ReaderHostFormat format) => format switch
    {
        ReaderHostFormat.Epub => host is NativeReaderHost,
        ReaderHostFormat.Pdf => host is NativePdfReaderHost,
        _ => false
    };
}
