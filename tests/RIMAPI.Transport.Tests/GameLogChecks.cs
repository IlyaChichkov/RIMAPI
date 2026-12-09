using System.Net;
using System.Text.Json;
using RIMAPI.Controllers;
using RIMAPI.Core;
using RIMAPI.Services;

internal static class GameLogChecks
{
    private static readonly GameLogBuffer HttpBuffer = new GameLogBuffer();

    public static Router CreateRouter()
    {
        HttpBuffer.Append("info", "Log fixture ready", "Info stack", 1);
        HttpBuffer.Append("warning", "Предупреждение + plus", "Warning stack", 2);
        HttpBuffer.Append("error", "InvalidOperationException: failure", "Fixture.Throw()\n at unique-stack-token", 3);
        var controller = new GameLogController(new GameLogService(HttpBuffer));
        var router = new Router();
        router.AddRoute("GET", "/api/v1/dev/logs", controller.GetLogs);
        return router;
    }

    public static async Task Run(HttpClient client)
    {
        var ring = new GameLogBuffer(capacity: 3);
        for (int i = 0; i < 5; i++) ring.Append(i == 3 ? "error" : "info", $"Message {i}", "stack", i);
        var page = ring.Read(0, 1, null, null, false);
        Require(page.CursorLost && page.DroppedCount == 2 && page.OldestId == 3 && page.LatestId == 5, "evicted cursor is reported");
        Require(page.HasMore && page.NextAfterId == 3 && page.Entries.Single().Id == 3, "pages preserve ascending IDs");
        var filtered = ring.Read(3, 1, new HashSet<string> { "error" }, null, true);
        Require(!filtered.HasMore && filtered.NextAfterId == 5 && filtered.Entries.Single().Id == 4, "filtered cursor advances past unmatched records");
        var empty = ring.Read(5, 1, null, null, true);
        Require(empty.Count == 0 && !empty.CursorLost && empty.NextAfterId == 5, "empty polls retain their cursor");
        page.Entries[0].Message = "mutated";
        Require(ring.Read(2, 1, null, null, true).Entries[0].Message == "Message 2", "reads cannot mutate history");

        var memoryBounded = new GameLogBuffer(capacity: 50, characterBudget: 60, messageLimit: 20, stackTraceLimit: 10);
        for (int i = 0; i < 5; i++) memoryBounded.Append("error", new string('x', 30), new string('y', 30), 1);
        var bounded = memoryBounded.Read(0, 500, null, null, true);
        Require(bounded.RetainedCount == 2 && bounded.DroppedCount == 3, "character budget bounds large entries");
        Require(bounded.Entries.All(e => e.MessageTruncated && e.StackTraceTruncated && e.Message.Length == 20 && e.StackTrace.Length == 10), "oversized text is marked and bounded");
        var unicode = new GameLogBuffer(1, 20, 2, 2);
        unicode.Append("info", "a😀b", "😀z", 1);
        var unicodeEntry = unicode.Read(0, 1, null, null, true).Entries.Single();
        Require(unicodeEntry.Message == "a" && unicodeEntry.StackTrace == "😀", "text limits preserve surrogate pairs");

        var concurrent = new GameLogBuffer(capacity: 10000);
        Parallel.For(0, 4000, i => concurrent.Append("info", i.ToString(), "", Environment.CurrentManagedThreadId));
        long cursor = 0;
        var ids = new List<long>();
        do
        {
            var read = concurrent.Read(cursor, 500, null, null, false);
            ids.AddRange(read.Entries.Select(e => e.Id));
            cursor = read.NextAfterId;
        } while (cursor < 4000);
        Require(ids.SequenceEqual(Enumerable.Range(1, 4000).Select(i => (long)i)), "concurrent callbacks produce unique ordered IDs");
        Require(concurrent.SessionId != ring.SessionId, "new histories have distinct session IDs");
        var fresh = new GameLogBuffer().Read(0, 100, null, null, false);
        Require(fresh.Count == 0 && fresh.OldestId == 0 && fresh.LatestId == 0 && !fresh.CursorLost, "empty sessions are well-defined");

        int infoBefore = LogApi.InfoCount;
        int debugBefore = LogApi.MessageCount;
        var first = await Get(client, "?limit=1");
        var data = first.GetProperty("data");
        Require(data.GetProperty("entries").GetArrayLength() == 1 && data.GetProperty("has_more").GetBoolean(), "HTTP controller exposes pagination");
        Require(!data.GetProperty("entries")[0].TryGetProperty("stack_trace", out _), "traces are omitted by default");
        string session = data.GetProperty("session_id").GetString();
        var error = await Get(client, "?after_id=1&level=WARNING,error&include_stack_trace=true&session_id=" + session);
        var entries = error.GetProperty("data").GetProperty("entries");
        Require(entries.GetArrayLength() == 2 && entries[1].GetProperty("stack_trace").GetString().Contains("Fixture.Throw"), "HTTP levels and stack traces");
        var traceMatch = await Get(client, "?filter=UNIQUE-STACK-TOKEN");
        Require(traceMatch.GetProperty("data").GetProperty("count").GetInt32() == 1, "filter searches retained stacks even when omitted from output");
        var unicodeMatch = await Get(client, "?filter=" + Uri.EscapeDataString("ПРЕДУПРЕЖДЕНИЕ +"));
        Require(unicodeMatch.GetProperty("data").GetProperty("count").GetInt32() == 1, "UTF-8 filters survive HTTP decoding");
        await Get(client, "/?after_id=3");
        Require(LogApi.InfoCount == infoBefore, "reading logs creates no routing log noise");
        Require(LogApi.MessageCount == debugBefore, "log response payloads do not echo into history");
        var again = await Get(client, "");
        Require(again.GetProperty("data").GetProperty("count").GetInt32() == 3, "reads are non-destructive");

        foreach (var query in new[] { "?after_id=-1", "?after_id=no", "?after_id=9223372036854775808", "?after_id=2147483648", "?limit=0", "?limit=501", "?limit=no", "?level=debug", "?level=error,,warning", "?include_stack_trace=bad", "?filter=" + new string('x', 513) })
        {
            var failed = await Get(client, query, HttpStatusCode.BadRequest);
            Require(failed.GetProperty("error_code").GetString() == "validation_error", "invalid log query returns 400");
        }
        var restarted = await Get(client, "?session_id=previous-session", HttpStatusCode.Conflict);
        Require(restarted.GetProperty("error_code").GetString() == "log_session_changed", "restart detection is explicit");
        Console.WriteLine("PASS game logs: bounded history, Unicode, pagination, filtering, parallel callbacks, HTTP validation and quiet polling");
    }

    private static async Task<JsonElement> Get(HttpClient client, string query, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await client.GetAsync("/api/v1/dev/logs" + query);
        Require(response.StatusCode == expected, $"log HTTP status {query}");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
