using System.Net;
using System.Text.Json;
using RIMAPI.Controllers;
using RIMAPI.Core;
using RIMAPI.Models;
using RIMAPI.Services;

internal static class LetterChecks
{
    private const string ListPath = "/api/v1/ui/letters";
    private const string DismissPath = "/api/v1/ui/letter/dismiss";

    public static Router CreateRouter()
    {
        var controller = new LetterController(new FixtureService());
        var router = new Router();
        router.AddRoute("GET", ListPath, controller.GetLetters);
        router.AddRoute("POST", DismissPath, controller.DismissLetter);
        return router;
    }

    public static async Task Run(HttpClient client)
    {
        using var before = JsonDocument.Parse(await client.GetStringAsync(ListPath));
        var letters = before.RootElement.GetProperty("data");
        Require(letters.GetArrayLength() == 2 && letters[0].GetProperty("letter_id").GetInt32() == 7,
            "Pending letters and IDs");
        Require(letters[0].GetProperty("text").GetString() == "Событие" &&
            letters[0].GetProperty("arrival_tick").GetInt32() == 50 &&
            letters[0].GetProperty("can_dismiss").GetBoolean(), "Letter text and dismissal flag");

        foreach (var (query, status, code) in new[]
        {
            ("", 400, "validation_error"),
            ("?letter_id=1.5", 400, "validation_error"),
            ("?letter_id=2147483648", 400, "validation_error"),
            ("?letter_id=99", 404, "not_found"),
            ("?letter_id=8", 409, "conflict"),
            ("?letter_id=7", 200, null),
            ("?letter_id=7", 404, "not_found"),
        })
        {
            using var response = await client.PostAsync(DismissPath + query, null);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = body.RootElement;
            Require((int)response.StatusCode == status, $"Dismiss letter {query} should return {status}");
            Require(root.GetProperty("success").GetBoolean() == (status == 200), "Dismissal success flag");
            if (code != null) Require(root.GetProperty("error_code").GetString() == code, "Dismissal error code");
        }

        using var after = JsonDocument.Parse(await client.GetStringAsync(ListPath));
        var remaining = after.RootElement.GetProperty("data");
        Require(remaining.GetArrayLength() == 1 && remaining[0].GetProperty("letter_id").GetInt32() == 8 &&
            !remaining[0].GetProperty("can_dismiss").GetBoolean(), "Protected letter remains pending");
        Console.WriteLine("PASS pending letters, single dismissal and conflict responses");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class FixtureService : ILetterService
    {
        private readonly List<LetterDto> _letters = new()
        {
            new LetterDto { LetterId = 7, Text = "Событие", ArrivalTick = 50, CanDismiss = true },
            new LetterDto { LetterId = 8, CanDismiss = false }
        };

        public ApiResult<List<LetterDto>> GetLetters() => ApiResult<List<LetterDto>>.Ok(_letters);

        public ApiResult DismissLetter(int letterId)
        {
            var letter = _letters.SingleOrDefault(l => l.LetterId == letterId);
            if (letter == null) return ApiResult.NotFound("No pending letter.");
            if (!letter.CanDismiss) return ApiResult.Fail("Protected.", HttpStatusCode.Conflict);
            _letters.Remove(letter);
            return ApiResult.Ok();
        }
    }
}
