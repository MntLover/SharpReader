using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Libzora.Core;
using Libzora.Infrastructure;

namespace Libzora;

/// <summary>Shares the same dictionary layout between settings and KReader lookup.</summary>
public sealed class DictionaryEntryView : Grid
{
    private IReadOnlyList<DictionaryEntry> _entries = [];
    private NativeWebViewReaderHost? _host;
    private readonly Grid _contentHost = new();
    private readonly ScrollViewer _fallbackScroll;
    private readonly StackPanel _fallbackPanel = new() { Spacing = 10, Margin = new Thickness(12, 10, 14, 14) };
    private int _renderSequence;
    private bool _loadingHtml;
    public bool UseReaderTheme { get; set; }

    public event EventHandler<string>? TermRequested;

    public DictionaryEntryView()
    {
        _fallbackScroll = new ScrollViewer { Content = _fallbackPanel };
        _contentHost.Children.Add(_fallbackScroll);
        Children.Add(_contentHost);

        AttachedToVisualTree += (_, _) => RenderEntries();
        DetachedFromVisualTree += (_, _) => ReleaseBrowser();
    }

    public void SetEntries(IReadOnlyList<DictionaryEntry> entries)
    {
        _entries = entries;
        if (_host is { } previousHost) ((Control)previousHost.View).IsVisible = false;
        if (entries.Any(e => e.Html is not null))
            ShowLoadingFallback();
        else
            RenderPlainEntries();
        _fallbackScroll.IsVisible = true;
        IsVisible = entries.Count > 0;
        RenderEntries();
    }

    private void ShowLoadingFallback()
    {
        _fallbackPanel.Children.Clear();
        _fallbackPanel.Children.Add(new TextBlock
        {
            Text = UiText.Localize("正在加载词条…"),
            FontSize = 12,
            Foreground = ResolveBrush("ReaderMutedBrush", "MutedInkBrush", Colors.Gray),
            TextWrapping = TextWrapping.Wrap
        });
    }

    private void RenderPlainEntries()
    {
        _fallbackPanel.Children.Clear();
        if (_entries.Count == 0) return;

        var ink = ResolveBrush("ReaderInkBrush", "InkBrush", Colors.Black);
        _fallbackPanel.Children.Add(new TextBlock
        {
            Text = PlainText(),
            FontSize = 13.5,
            LineHeight = 21,
            Foreground = ink,
            TextWrapping = TextWrapping.Wrap
        });
    }

    private async void RenderEntries()
    {
        var sequence = ++_renderSequence;
        if (!this.IsAttachedToVisualTree()) return;
        if (!_entries.Any(e => e.Html is not null))
        {
            if (_entries.Count > 0) ReleaseBrowser();
            RenderPlainEntries();
            return;
        }
        NativeWebViewReaderHost? host = null;
        try
        {
            if (_host is null)
            {
                host = new NativeWebViewReaderHost();
                _host = host;
                host.NavigationStarting += (_, e) =>
                {
                    if (e.Request?.Scheme == "libzora-dictionary")
                    {
                        e.Cancel = true;
                        var term = Uri.UnescapeDataString(e.Request.Query.TrimStart('?'));
                        if (term.Length is > 0 and <= 256)
                            Dispatcher.UIThread.Post(() => TermRequested?.Invoke(this, term));
                    }
                    // NativeWebView implements NavigateToString using a data URL on Windows.
                    else if (_loadingHtml && e.Request?.OriginalString.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase) == true) { }
                    else if (e.Request is { } uri && uri.Scheme != "about"
                        && uri.AbsoluteUri != "https://libzora.invalid/dictionary/") e.Cancel = true;
                };
                host.NavigationCompleted += (_, e) =>
                {
                    if (!ReferenceEquals(_host, host)) return;
                    _loadingHtml = false;
                    if (e.IsSuccess)
                    {
                        _fallbackScroll.IsVisible = false;
                        ((Control)host.View).IsVisible = true;
                    }
                    else
                    {
                        ReleaseBrowser();
                        RenderPlainEntries();
                    }
                };
                _contentHost.Children.Add((Control)host.View);
            }
            else
            {
                host = _host;
            }
            var palette = ReadPalette();
            var entries = _entries;
            var htmlTask = Task.Run(() => DictionaryHtmlRenderer.Render(entries, palette, DictionaryEntryStyleMode.Original));
            // NativeWebView needs an attached adapter before accepting HTML navigation.
            await host.ReadyTask.WaitAsync(TimeSpan.FromSeconds(15));
            var html = await htmlTask;
            if (!ReferenceEquals(_host, host) || sequence != _renderSequence) return;
            _loadingHtml = true;
            ((Control)host.View).IsVisible = false;
            host.NavigateToString(html, new Uri("https://libzora.invalid/dictionary/"));
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.WriteLine("Dictionary HTML view: " + exception);
            if (ReferenceEquals(_host, host) && sequence == _renderSequence)
            {
                ReleaseBrowser();
                RenderPlainEntries();
            }
        }
    }

    private string PlainText() => string.Join("\n\n", _entries.Select(e => $"{e.Term} · {e.DictionaryName}\n{e.Definition}"));

    private IBrush ResolveBrush(string readerKey, string appKey, Color fallback)
    {
        if (UseReaderTheme && this.FindResource(readerKey.Replace("Brush", "Color")) is Color readerColor)
            return new SolidColorBrush(readerColor);
        return this.FindResource(UseReaderTheme ? readerKey : appKey) as IBrush ?? new SolidColorBrush(fallback);
    }

    private DictionaryHtmlPalette ReadPalette()
    {
        string ColorHex(string reader, string app, string fallback)
        {
            if (UseReaderTheme && this.FindResource(reader.Replace("Brush", "Color")) is Color readerColor)
                return $"#{readerColor.R:x2}{readerColor.G:x2}{readerColor.B:x2}";
            var brush = this.FindResource(UseReaderTheme ? reader : app) as ISolidColorBrush;
            return brush is null ? fallback : $"#{brush.Color.R:x2}{brush.Color.G:x2}{brush.Color.B:x2}";
        }
        return new(ColorHex("ReaderPageBrush", "PaperBrush", "#ffffff"), ColorHex("ReaderInkBrush", "InkBrush", "#292d29"),
            ColorHex("ReaderMutedBrush", "MutedInkBrush", "#606a60"), ColorHex("ReaderHoverBrush", "SoftHoverBrush", "#e8ece6"),
            ColorHex("ReaderBorderBrush", "HairlineBrush", "#cdd4c9"));
    }

    private void ReleaseBrowser()
    {
        if (_host is not { } host) return;
        _host = null;
        _loadingHtml = false;
        host.Dispose();
        _contentHost.Children.Remove((Control)host.View);
    }
}
