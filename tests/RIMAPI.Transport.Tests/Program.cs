using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using RIMAPI.Http;
using RIMAPI.Core;

// Exercise the real transport without loading game reference assemblies.
using var portReservation = new TcpListener(IPAddress.Loopback, 0);
portReservation.Start();
var port = ((IPEndPoint)portReservation.LocalEndpoint).Port;
portReservation.Stop();
using var transport = new WatsonTransport("127.0.0.1", port);
var releaseSse = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var errorRouter = ErrorContractChecks.CreateRouter();
var accessRouter = AccessControlChecks.CreateRouter();
var gameLogRouter = GameLogChecks.CreateRouter();
var documentationRouter = DocumentationChecks.CreateRouter();
var workshopRouter = WorkshopUploadChecks.CreateRouter();
transport.Start(context => _ = Handle(context));
using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(10) };

await CheckEcho("Live: normal + кириллица", "{\"file_name\":\"Baseline\"}", false);
await CheckEcho("space + plus % &", "{\"chunked\":true}", true);
await ErrorContractChecks.Run(client);
await AccessControlChecks.Run(client);
await GameCompletionChecks.Run();
await GameStepChecks.Run();
ScreenshotContractChecks.Run();
await GameLogChecks.Run(client);
await DocumentationChecks.Run(client);
await WorkshopUploadChecks.Run(client);
using (var query = JsonDocument.Parse(await client.GetStringAsync("/echo?filter=word+word%2B")))
    Require(query.RootElement.GetProperty("filter").GetString() == "word word+", "Query decodes plus as space and percent-encoded plus literally");
using (var empty = await client.PostAsync("/echo?filter=empty", null))
{
    empty.EnsureSuccessStatusCode();
    var json = JsonDocument.Parse(await empty.Content.ReadAsStringAsync()).RootElement;
    Require(json.GetProperty("body").GetString() == "", "Query-only POST accepts an empty body");
}
using (var response = await client.GetAsync("/sse", HttpCompletionOption.ResponseHeadersRead))
{
    Require(response.Content.Headers.ContentType?.MediaType == "text/event-stream", "SSE content type");
    Require(response.Headers.TransferEncodingChunked == true, "SSE chunked transfer");
    using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
    Require(await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)) == "event: ping", "SSE event is delivered before close");
    Require(await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)) == "data: {\"tick\":42}", "SSE payload");
    await CheckEcho("while streaming", "{}", false);
    releaseSse.TrySetResult();
    await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(5));
    Console.WriteLine("PASS SSE closes cleanly and allows concurrent HTTP requests");
}
await RequestAndCacheChecks.Run();
Console.WriteLine("Transport regression checks passed.");

async Task Handle(RimApiContext context)
{
    try
    {
        if (context.Request.Url.AbsolutePath.StartsWith("/api/v1/mods/workshop/"))
        {
            await workshopRouter.RouteRequest(context);
            return;
        }
        if (context.Request.Url.AbsolutePath.StartsWith("/restricted"))
        {
            await accessRouter.RouteRequest(context);
            return;
        }
        if (context.Request.Url.AbsolutePath.StartsWith("/contract"))
        {
            await errorRouter.RouteRequest(context);
            return;
        }
        if (context.Request.Url.AbsolutePath.StartsWith("/api/v1/dev/logs"))
        {
            await gameLogRouter.RouteRequest(context);
            return;
        }
        if (context.Request.Url.AbsolutePath.StartsWith("/api/v1/docs"))
        {
            await documentationRouter.RouteRequest(context);
            return;
        }
        var response = context.Response;
        response.StatusCode = 200;
        if (context.Request.Url.AbsolutePath == "/sse")
        {
            response.ContentType = "text/event-stream";
            response.SendChunked = true;
            await response.WriteChunkAsync(Encoding.UTF8.GetBytes("event: ping\ndata: {\"tick\":42}\n\n"));
            await releaseSse.Task.WaitAsync(TimeSpan.FromSeconds(10));
            response.Close();
            await response.Completion;
            return;
        }
        var body = Encoding.UTF8.GetString(await context.Request.ReadBodyBytesAsync());
        var result = new { filter = context.Request.QueryString["filter"], body };
        response.ContentType = "application/json";
        response.Headers["X-RIMAPI-Test"] = "transport";
        await response.SendAsync(JsonSerializer.SerializeToUtf8Bytes(result));
    }
    catch (Exception error)
    {
        Console.Error.WriteLine(error);
        context.Response.Abort();
    }
}

async Task CheckEcho(string filter, string body, bool chunked)
{
    using var request = new HttpRequestMessage(HttpMethod.Post, "/echo?filter=" + Uri.EscapeDataString(filter));
    request.Content = new StringContent(body, Encoding.UTF8, "application/json");
    request.Headers.TransferEncodingChunked = chunked;
    using var response = await client.SendAsync(request);
    response.EnsureSuccessStatusCode();
    var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
    Require(json.GetProperty("filter").GetString() == filter, "Encoded filter survives HTTP transport");
    Require(json.GetProperty("body").GetString() == body, "Request body survives HTTP transport");
    Require(response.Headers.GetValues("X-RIMAPI-Test").Single() == "transport", "Response headers");
    Console.WriteLine($"PASS {(chunked ? "Chunked" : "Content-Length")} POST and encoded query");
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    Console.WriteLine("PASS " + message);
}

namespace RIMAPI.Core
{
    public enum LoggingLevels { DEBUG }
    public static class LogApi
    {
        public static int InfoCount;
        public static int MessageCount;
        public static void Error(string message) { }
        public static void Warning(string message) { }
        public static void Info(string message) { Interlocked.Increment(ref InfoCount); }
        public static void Message(string message, LoggingLevels level = LoggingLevels.DEBUG) { Interlocked.Increment(ref MessageCount); }
    }
}
