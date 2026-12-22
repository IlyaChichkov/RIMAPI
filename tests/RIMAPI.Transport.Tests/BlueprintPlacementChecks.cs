using System.Net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RIMAPI.Core;
using RIMAPI.Models;
using RIMAPI.Services;

internal static class BlueprintPlacementChecks
{
    public static void Run()
    {
        var settings = new JsonSerializerSettings { ContractResolver = new SnakeCaseContractResolver() };
        PasteAreaRequestDto Read(string json) => JsonConvert.DeserializeObject<PasteAreaRequestDto>(json, settings);
        foreach (var body in new[]
        {
            "null", "{}",
            """{"map_id":7,"blueprint":{"floors":[{"def_name":"Concrete"}]}}""",
            """{"position":{"x":2,"z":3},"blueprint":{"floors":[{"def_name":"Concrete"}]}}""",
            """{"map_id":7,"position":{"x":2,"z":3},"blueprint":{}}""",
            """{"map_id":7,"position":{"x":2,"z":3},"blueprint":{"floors":[null]}}""",
            """{"map_id":7,"position":{"x":2,"z":3},"blueprint":{"buildings":[{}]}}""",
            """{"map_id":7,"position":{"x":2,"z":3},"blueprint":{"floors":[{"def_name":"Concrete"}],"buildings":[{"def_name":"Bed","rotation":4}]}}"""
        })
        {
            var result = BlueprintPlacement.Validate(Read(body));
            if (result?.StatusCode != HttpStatusCode.BadRequest || result.ErrorCode != "validation_error")
                throw new Exception($"Expected blueprint validation failure for {body}");
        }

        var plan = Read("""{"map_id":0,"position":{"x":2,"z":3},"blueprint":{"floors":[{"def_name":"Concrete","rel_x":-1}]}}""");
        if (BlueprintPlacement.Validate(plan) != null || plan.Blueprint.Floors[0].RelX != -1)
            throw new Exception("A valid floor-only blueprint can use map zero and negative offsets.");
        var serialized = JObject.Parse(JsonConvert.SerializeObject(plan, settings));
        if (serialized["map_id"]?.Value<int>() != 0 || serialized.Property("has_map_id") != null)
            throw new Exception("Keep the existing map_id wire format.");

        var complete = BlueprintPlacement.Complete(1, new());
        var partial = BlueprintPlacement.Complete(2, new() { "Occupied." });
        var blocked = BlueprintPlacement.Complete(1, new() { "Occupied." });
        if (!complete.Success || complete.Warnings.Count != 0 ||
            !partial.Success || partial.Warnings.Single() != "Occupied." ||
            blocked.StatusCode != HttpStatusCode.Conflict || blocked.ErrorCode != "conflict" || blocked.Success)
            throw new Exception("Distinguish complete, partial and rejected blueprint placement.");
        Console.WriteLine("PASS blueprint request validation and partial placement results");
    }
}
