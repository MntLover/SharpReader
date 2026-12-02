using System.Text.Json;
using System.Text.Json.Serialization;
using Libzora.Core;
using Libzora.Infrastructure;
using Libzora.McpServer;
using Libzora.Platform.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;

// Nullable properties are required by generated output schemas; emit explicit nulls.
var serializerOptions = new JsonSerializerOptions(McpJsonUtilities.DefaultOptions)
{
    DefaultIgnoreCondition = JsonIgnoreCondition.Never,
};
var paths = McpRootPath.ResolvePaths(args);
var settingsReader = new McpSettingsReader(paths, trackActiveRegion: true);
var metadata = new BookMetadataService();
var library = new SqliteBookLibraryService(paths, metadata);
var readerData = new ReaderDataService(paths);
var platformDevices = McpPlatformServices.CreateDeviceService(paths, metadata);
var devices = platformDevices ?? new MassStorageKindleDeviceService(paths, metadata);
var converter = new BookFormatConversionService();
var emailSettings = new KindleEmailSettingsStore(paths, new McpSecretProtector());
var emailSender = new KindleEmailSender();
var tools = new LibzoraMcpTools(library, readerData, devices, converter, emailSettings, emailSender, platformDevices, paths);
var http = args.Any(arg => arg.Equals("--http", StringComparison.OrdinalIgnoreCase));
var httpContextAccessor = new HttpContextAccessor();
var authenticatedTokenKey = new object();
using var catalog = new McpToolCatalog(tools, settingsReader, serializerOptions, http ? "http" : "stdio",
    http ? () => httpContextAccessor.HttpContext?.Items[authenticatedTokenKey] as string : null);

if (http)
{
    var settings = settingsReader.Read();
    if (settings is not { Enabled: true, Transport: "http" } || string.IsNullOrWhiteSpace(settings.AccessToken))
        throw new InvalidOperationException("HTTP MCP requires enabled HTTP settings and an access token.");
    var port = settings.HttpPort;
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [] });
    builder.Logging.ClearProviders();
    builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
    builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
    builder.Services.AddSingleton<IHttpContextAccessor>(httpContextAccessor);
    // Stateless HTTP cannot push list-changed notifications; clients re-list.
    builder.Services.AddMcpServer()
        .WithListToolsHandler(catalog.ListAsync)
        .WithCallToolHandler(catalog.CallAsync)
        // Stateless requests let each call see its own authenticated HTTP
        // context, so token rotation and revocation apply to in-flight work.
        .WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless);
    var app = builder.Build();
    app.Use(async (context, next) =>
    {
        var current = settingsReader.Read();
        var host = context.Request.Host;
        var hostAllowed = host.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) && host.Port == port;
        var origin = context.Request.Headers.Origin.ToString();
        var originAllowed = string.IsNullOrEmpty(origin) ||
            Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.Scheme == "http" &&
            uri.Host == "127.0.0.1" && uri.Port == port && uri.AbsolutePath == "/";
        var authorization = context.Request.Headers.Authorization.ToString();
        var supplied = authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? authorization[7..] : string.Empty;
        if (!hostAllowed || !originAllowed || current is not { Enabled: true, Transport: "http" } ||
            current.HttpPort != port || !McpToolCatalog.TokensEqual(current.AccessToken, supplied))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        // Only a request that passed the checks above can populate this key.
        // Handlers capture the value before executing an individual tool call.
        context.Items[authenticatedTokenKey] = supplied;
        await next(context);
    });
    var instanceId = Environment.GetEnvironmentVariable("LIBZORA_MCP_INSTANCE") ?? string.Empty;
    app.MapGet("/health", () => Results.Text("libzora-mcp:" + instanceId));
    app.MapMcp("/mcp");
    await library.InitializeAsync();
    await readerData.InitializeAsync();
    if (args.Any(arg => arg.Equals("--parent-stdin", StringComparison.OrdinalIgnoreCase)))
    {
        // The desktop keeps the write end open; EOF also handles a desktop crash.
        _ = Task.Run(async () =>
        {
            await Console.In.ReadToEndAsync();
            app.Lifetime.StopApplication();
        });
    }
    await app.RunAsync();
}
else
{
    var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [] });
    builder.Logging.ClearProviders();
    builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
    builder.Services.AddMcpServer(options => options.Capabilities = new ServerCapabilities { Tools = new ToolsCapability { ListChanged = true } })
        .WithListToolsHandler(catalog.ListAsync)
        .WithCallToolHandler(catalog.CallAsync)
        .WithStdioServerTransport();
    using var host = builder.Build();
    await library.InitializeAsync();
    await readerData.InitializeAsync();
    await host.RunAsync();
}
