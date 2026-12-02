using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Libzora.Core;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using ProtocolServer = ModelContextProtocol.Server.McpServer;

namespace Libzora.McpServer;

/// <summary>One source of truth for tool registration and per-request permissions.</summary>
internal sealed class McpToolCatalog : IDisposable
{
    private readonly McpSettingsReader _settings;
    private readonly string _transport;
    private readonly Func<string?>? _requestToken;
    private readonly object _sessionLock = new();
    private readonly List<WeakReference<ProtocolServer>> _sessions = [];
    private readonly FileSystemWatcher? _settingsWatcher;
    private readonly Dictionary<string, (McpServerTool Tool, Func<McpServerSettings, bool> Allowed)> _tools;

    public McpToolCatalog(LibzoraMcpTools target, McpSettingsReader settings, JsonSerializerOptions serializerOptions,
        string transport, Func<string?>? requestToken)
    {
        _settings = settings;
        _transport = transport;
        _requestToken = requestToken;
        var entries = new (string Method, Func<McpServerSettings, bool> Allowed)[]
        {
            (nameof(LibzoraMcpTools.ListLibraryAsync), s => s.BookLibraryEnabled),
            (nameof(LibzoraMcpTools.SearchBooksAsync), s => s.SearchBooksEnabled),
            (nameof(LibzoraMcpTools.GetBookMetadataAsync), s => s.BookMetadataEnabled),
            (nameof(LibzoraMcpTools.GetReadingProgressAsync), s => s.ReadingProgressEnabled),
            (nameof(LibzoraMcpTools.ListRecentAsync), s => s.RecentBooksEnabled),
            (nameof(LibzoraMcpTools.ListTagsAsync), s => s.TagsEnabled),
            (nameof(LibzoraMcpTools.ListCollectionsAsync), s => s.CollectionsEnabled),
            (nameof(LibzoraMcpTools.GetBookFileAsync), s => s.BookFileEnabled),
            (nameof(LibzoraMcpTools.ListDevicesAsync), s => s.DeviceListEnabled),
            (nameof(LibzoraMcpTools.DeviceStatusAsync), s => s.DeviceStatusEnabled),
            (nameof(LibzoraMcpTools.ListDeviceLibraryAsync), s => s.DeviceLibraryEnabled),
            (nameof(LibzoraMcpTools.EjectDeviceAsync), s => s.EjectDeviceEnabled),
            (nameof(LibzoraMcpTools.SendToKindleAsync), s => s.SendToKindleEnabled),
            (nameof(LibzoraMcpTools.ConvertBookAsync), s => s.ConvertBookEnabled),
            (nameof(LibzoraMcpTools.ImportBookAsync), s => s.ImportBookEnabled),
            (nameof(LibzoraMcpTools.DeleteBookAsync), s => s.DeleteBookEnabled),
            (nameof(LibzoraMcpTools.DeleteDeviceBookAsync), s => s.DeleteDeviceBookEnabled),
            (nameof(LibzoraMcpTools.CreateCollectionAsync), s => s.CollectionManageEnabled),
            (nameof(LibzoraMcpTools.RenameCollectionAsync), s => s.CollectionManageEnabled),
            (nameof(LibzoraMcpTools.DeleteCollectionAsync), s => s.CollectionManageEnabled),
            (nameof(LibzoraMcpTools.ClearCollectionAsync), s => s.CollectionManageEnabled),
            (nameof(LibzoraMcpTools.MergeCollectionsAsync), s => s.CollectionManageEnabled),
            (nameof(LibzoraMcpTools.AddBookToCollectionAsync), s => s.CollectionManageEnabled),
            (nameof(LibzoraMcpTools.RemoveBookFromCollectionAsync), s => s.CollectionManageEnabled),
            (nameof(LibzoraMcpTools.SearchBookContentAsync), s => s.SearchBookContentEnabled),
            (nameof(LibzoraMcpTools.ListBookAnnotationsAsync), s => s.AnnotationsEnabled),
            (nameof(LibzoraMcpTools.ListBookmarksAsync), s => s.BookmarksEnabled),
            (nameof(LibzoraMcpTools.GetReadingDashboardAsync), s => s.ReadingDashboardEnabled),
            (nameof(LibzoraMcpTools.GetBookOutlineAsync), s => s.BookContentEnabled),
            (nameof(LibzoraMcpTools.GetBookChapterTextAsync), s => s.BookContentEnabled),
            (nameof(LibzoraMcpTools.GetPdfPageTextAsync), s => s.BookContentEnabled),
            (nameof(LibzoraMcpTools.GetPdfOutlineAsync), s => s.BookContentEnabled),
            (nameof(LibzoraMcpTools.GetBookReflectionAsync), s => s.BookReflectionEnabled),
            (nameof(LibzoraMcpTools.UpdateBookMetadataAsync), s => s.EditMetadataEnabled),
            (nameof(LibzoraMcpTools.ListTrashAsync), s => s.TrashEnabled),
            (nameof(LibzoraMcpTools.RestoreTrashItemAsync), s => s.RestoreTrashEnabled)
        };
        _tools = entries.Select(entry =>
        {
            var method = typeof(LibzoraMcpTools).GetMethod(entry.Method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                ?? throw new InvalidOperationException($"MCP tool method '{entry.Method}' was not found.");
            var tool = McpServerTool.Create(method, target, new McpServerToolCreateOptions { SerializerOptions = serializerOptions });
            return (tool.ProtocolTool.Name, Tool: tool, entry.Allowed);
        }).ToDictionary(entry => entry.Name, entry => (entry.Tool, entry.Allowed), StringComparer.Ordinal);
        try
        {
            var directory = Path.GetDirectoryName(settings.SettingsPath)!;
            if (Directory.Exists(directory))
            {
                _settingsWatcher = new FileSystemWatcher(directory, Path.GetFileName(settings.SettingsPath))
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                _settingsWatcher.Changed += SettingsChanged;
                _settingsWatcher.Created += SettingsChanged;
                _settingsWatcher.Deleted += SettingsChanged;
                _settingsWatcher.Renamed += SettingsChanged;
                _settingsWatcher.EnableRaisingEvents = true;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _settingsWatcher?.Dispose();
        }
    }

    private void SettingsChanged(object sender, FileSystemEventArgs args) => _ = NotifySessionsAsync();

    private async Task NotifySessionsAsync()
    {
        ProtocolServer[] sessions;
        lock (_sessionLock)
        {
            _sessions.RemoveAll(reference => !reference.TryGetTarget(out _));
            sessions = _sessions.Select(reference => reference.TryGetTarget(out var server) ? server : null)
                .OfType<ProtocolServer>().ToArray();
        }
        foreach (var session in sessions)
        {
            try { await session.SendNotificationAsync(NotificationMethods.ToolListChangedNotification); }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or ObjectDisposedException) { }
        }
    }

    public void Dispose() => _settingsWatcher?.Dispose();

    public ValueTask<ListToolsResult> ListAsync(RequestContext<ListToolsRequestParams> context, CancellationToken cancellationToken)
    {
        lock (_sessionLock)
        {
            _sessions.RemoveAll(reference => !reference.TryGetTarget(out _));
            if (!_sessions.Any(reference => reference.TryGetTarget(out var server) && ReferenceEquals(server, context.Server)))
                _sessions.Add(new WeakReference<ProtocolServer>(context.Server));
        }
        var token = _requestToken?.Invoke();
        var current = _settings.Read();
        return ValueTask.FromResult(new ListToolsResult
        {
            Tools = IsAuthorized(current, token)
                ? _tools.Values.Where(entry => entry.Allowed(current!)).Select(entry => entry.Tool.ProtocolTool).ToList()
                : []
        });
    }

    public async ValueTask<CallToolResult> CallAsync(RequestContext<CallToolRequestParams> context, CancellationToken cancellationToken)
    {
        var name = context.Params?.Name ?? string.Empty;
        // Capture the authenticated token from this request, not from its session.
        var token = _requestToken?.Invoke();
        if (!_tools.TryGetValue(name, out var entry) || !IsAllowed(entry.Allowed, token))
            throw new McpException("The requested tool is disabled or unavailable.");

        // A running operation observes revocation even when its client has not
        // disconnected. Completed external effects cannot be rolled back.
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var watcher = WatchPermission(entry.Allowed, token, cancellation);
        if (!IsAllowed(entry.Allowed, token)) throw new McpException("The requested tool is disabled or unavailable.");
        var monitor = MonitorPermissionAsync(entry.Allowed, token, cancellation);
        try
        {
            return await entry.Tool.InvokeAsync(context, cancellation.Token);
        }
        finally
        {
            await cancellation.CancelAsync();
            await monitor;
        }
    }

    private bool IsAuthorized(McpServerSettings? current, string? token) =>
        current is { Enabled: true } && current.Transport == _transport &&
        (_transport != "http" || TokensEqual(current.AccessToken, token));

    internal static bool TokensEqual(string? expected, string? supplied)
    {
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(supplied)) return false;
        var left = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        var right = SHA256.HashData(Encoding.UTF8.GetBytes(supplied));
        return CryptographicOperations.FixedTimeEquals(left, right);
    }

    private bool IsAllowed(Func<McpServerSettings, bool> predicate, string? token)
    {
        var current = _settings.Read();
        return IsAuthorized(current, token) && predicate(current!);
    }

    private FileSystemWatcher? WatchPermission(Func<McpServerSettings, bool> predicate, string? token, CancellationTokenSource cancellation)
    {
        try
        {
            var watcher = new FileSystemWatcher(Path.GetDirectoryName(_settings.SettingsPath)!, Path.GetFileName(_settings.SettingsPath))
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            void Recheck(object sender, FileSystemEventArgs args)
            {
                try { if (!IsAllowed(predicate, token)) cancellation.Cancel(); }
                catch (ObjectDisposedException) { }
            }
            watcher.Changed += Recheck;
            watcher.Created += Recheck;
            watcher.Deleted += Recheck;
            watcher.Renamed += Recheck;
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Periodic checks remain in force if the platform cannot watch the directory.
            return null;
        }
    }

    private async Task MonitorPermissionAsync(Func<McpServerSettings, bool> predicate, string? token, CancellationTokenSource cancellation)
    {
        try
        {
            while (true)
            {
                await Task.Delay(250, cancellation.Token);
                if (!IsAllowed(predicate, token))
                {
                    await cancellation.CancelAsync();
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    }
}
