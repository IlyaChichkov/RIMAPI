using System.Collections.Specialized;
using System.Globalization;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RIMAPI.Core;
using RIMAPI.Http;

public static class RequestAndCacheChecks
{
    public static async Task Run()
    {
        var failures = new List<string>();
        var originalCulture = CultureInfo.CurrentCulture;
        var originalGame = Verse.Current.Game;
        try
        {
            foreach (var culture in new[] { "en-US", "ru-RU", "de-DE", "tr-TR" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                var context = new MemoryContext(new() { ["value"] = "1.5" });
                Check($"float query uses decimal dot on {culture}", () => Require(RequestParser.GetFloatParameter(context, "value") == 1.5f));
                Check($"double query uses decimal dot on {culture}", () => Require(RequestParser.GetDoubleParameter(context, "value") == 1.5));
                Check($"numeric filtering uses invariant values on {culture}", () =>
                    Require(QueryFilter.Apply(Items(), new NameValueCollection { ["price"] = "1.5" }).Single().Id == 1));
                Check($"JSON property names are stable on {culture}", () =>
                {
                    var json = JObject.Parse(JsonConvert.SerializeObject(new { ItemId = 42, Inventory = "items" },
                        new JsonSerializerSettings { ContractResolver = new SnakeCaseContractResolver() }));
                    Require(json["item_id"]?.Value<int>() == 42 && json["inventory"]?.Value<string>() == "items");
                });
            }
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            foreach (var value in new[] { "NaN", "Infinity", "-Infinity", "1e9999", "1,5", "1,000" })
            {
                var context = new MemoryContext(new() { ["value"] = value });
                Check($"reject invalid float {value}", () => ExpectFormat(() => RequestParser.GetFloatParameter(context, "value")));
                Check($"reject invalid double {value}", () => ExpectFormat(() => RequestParser.GetDoubleParameter(context, "value")));
            }
            Check("filtering nested lists does not mutate the source DTO", () =>
            {
                var source = new ItemGroups { ThingsDefs = Items() };
                var filtered = (ItemGroups)QueryFilter.ApplyToResult(source, new NameValueCollection { ["things_defs.id"] = "1" });
                Require(filtered.ThingsDefs.Count == 1 && source.ThingsDefs.Count == 2);
            });
            Check("filtering arrays preserves the declared result type", () =>
            {
                var filtered = QueryFilter.ApplyToResult(Items().ToArray(), new NameValueCollection { ["id"] = "1" });
                Require(filtered is Item[] array && array.Length == 1 && array[0].Id == 1);
            });
            Check("definition selection parameters do not erase selected definitions", () =>
            {
                var filtered = (ItemGroups)QueryFilter.ApplyToResult(new ItemGroups { ThingsDefs = Items() },
                    new NameValueCollection { ["include"] = "things_defs", ["filter"] = "things_defs" });
                Require(filtered.ThingsDefs.Count == 2);
            });
            var areaContext = new MemoryContext(new() { ["tile_id"] = "12", ["radius"] = "1.5", ["price"] = "1.5" });
            RequestParser.GetIntParameter(areaContext, "tile_id");
            RequestParser.GetFloatParameter(areaContext, "radius");
            await areaContext.SendJsonResponse(ApiResult<List<Item>>.Ok(Items()));
            Check("parsed request parameters are excluded while DTO filters still apply", () =>
                Require(areaContext.Json["data"].Count() == 1 && areaContext.Json["data"][0]["id"].Value<int>() == 1));

            using var cache = new CachingService(new RIMAPI.RIMAPI_Settings { EnableCaching = true });
            var sourceResult = ApiResult<List<Item>>.Ok(Items());
            int calls = 0;
            Task<ApiResult<List<Item>>> Factory() { calls++; return Task.FromResult(sourceResult); }
            var filteredContext = new MemoryContext(new() { ["id"] = "1" });
            await cache.CacheAwareResponseAsync(filteredContext, "items", Factory, TimeSpan.FromMinutes(1));
            var allContext = new MemoryContext(new());
            await cache.CacheAwareResponseAsync(allContext, "items", Factory, TimeSpan.FromMinutes(1));
            Check("filtered response contains only requested items", () => Require(filteredContext.Json["data"].Count() == 1));
            Check("filtered cache read cannot narrow later unfiltered responses", () =>
                Require(allContext.Json["data"].Count() == 2 && sourceResult.Data.Count == 2 && calls == 1));
            Check("cache type mismatch is a miss rather than a cast exception", () =>
                Require(!cache.TryGet<string>("items", out _)));

            Verse.Current.Game = new Verse.Game();
            cache.Set("game-state", "old game");
            Check("cache returns values within the same game", () => Require(cache.TryGet<string>("game-state", out _)));
            Verse.Current.Game = new Verse.Game();
            Check("loading another game invalidates cached state even at the same tick", () =>
                Require(!cache.TryGet<string>("game-state", out _)));
            cache.Set("game-state", "new game");
            Verse.Current.Game = null;
            Check("returning to the menu invalidates cached game state", () =>
                Require(!cache.TryGet<string>("game-state", out _)));
            Check("cache hit ratio is finite before any reads", () =>
                Require(double.IsFinite(new CacheStatistics { TotalEntries = 1 }.HitRatio)));
            Check("brace path parameters register and match", () =>
            {
                var router = new Router();
                string matched = null;
                router.AddRoute("GET", "/route/{extensionId}", context =>
                {
                    matched = router.GetRouteParameter(context, "extensionId");
                    return context.SendSuccess();
                });
                router.RouteRequest(new MemoryContext(new(), "/route/example-mod")).GetAwaiter().GetResult();
                Require(matched == "example-mod");
            });
            Check("colon path parameters register and match", () =>
            {
                var router = new Router();
                string matched = null;
                router.AddRoute("GET", "/route/:extensionId", context =>
                {
                    matched = router.GetRouteParameter(context, "extensionId");
                    return context.SendSuccess();
                });
                router.RouteRequest(new MemoryContext(new(), "/route/example-mod")).GetAwaiter().GetResult();
                Require(matched == "example-mod");
            });
            Check("HTTP attributes register each route exactly once", () =>
            {
                var router = new Router();
                new AutoRouteRegistry(new ControllerProvider(), router).RegisterController<SingleRouteController>();
                Require(router.GetRegisteredRoutes().Count() == 1);
            });
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            Verse.Current.Game = originalGame;
        }
        if (failures.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, failures));

        void Check(string name, Action action)
        {
            try { action(); Console.WriteLine("PASS " + name); }
            catch (Exception ex) { failures.Add(name + ": " + ex.Message); Console.WriteLine("FAIL " + failures[^1]); }
        }
    }

    private static List<Item> Items() => new() { new() { Id = 1, Price = 1.5 }, new() { Id = 2, Price = 15 } };
    private static void Require(bool condition) { if (!condition) throw new InvalidOperationException("Unexpected result"); }
    private static void ExpectFormat(Action action)
    {
        try { action(); }
        catch (ParameterFormatException) { return; }
        throw new InvalidOperationException("Invalid value was accepted");
    }

    public sealed class Item { public int Id { get; set; } public double Price { get; set; } }
    public sealed class ItemGroups { public List<Item> ThingsDefs { get; set; } }
    public sealed class SingleRouteController
    {
        [Get("/one-route")]
        public Task Get(RimApiContext context) => context.SendSuccess();
    }
    private sealed class ControllerProvider : IServiceProvider
    {
        public object GetService(Type type) => new SingleRouteController();
    }

    private sealed class MemoryContext : RimApiContext
    {
        public MemoryContext(NameValueCollection query, string path = "/cache-check") { Request = new MemoryRequest(query, path); Response = new MemoryResponse(); }
        public override RimApiRequest Request { get; }
        public override RimApiResponse Response { get; }
        public JObject Json => JObject.Parse(((MemoryResponse)Response).Body);
    }

    private sealed class MemoryRequest(NameValueCollection query, string path) : RimApiRequest
    {
        public override string HttpMethod => "GET";
        public override Uri Url => new("http://localhost" + path);
        public override NameValueCollection QueryString => query;
        public override NameValueCollection Headers { get; } = new();
        public override bool HasEntityBody => false;
        public override Task<byte[]> ReadBodyBytesAsync() => Task.FromResult(Array.Empty<byte>());
        public override Encoding ContentEncoding => Encoding.UTF8;
    }

    private sealed class MemoryResponse : RimApiResponse
    {
        public string Body { get; private set; }
        public override int StatusCode { get; set; }
        public override string StatusDescription { get; set; }
        public override string ContentType { get; set; }
        public override NameValueCollection Headers { get; } = new();
        public override bool SendChunked { get; set; }
        public override Task SendAsync(byte[] body) { Body = Encoding.UTF8.GetString(body); MarkCompleted(); return Task.CompletedTask; }
        public override Task WriteChunkAsync(byte[] chunk) => throw new NotSupportedException();
        public override void Close() => MarkCompleted();
        public override void Abort() => MarkCompleted();
    }
}

// Only the lifecycle identity and clock are substituted; the cache under test is production code.
namespace Verse
{
    public enum ProgramState { Entry, Playing }
    public static class Current { public static Game Game; public static ProgramState ProgramState; }
    public sealed class Game { public TickManager tickManager = new(); }
    public sealed class TickManager { public int TicksGame; }
}

namespace RIMAPI
{
    public sealed class RIMAPI_Settings
    {
        public bool EnableCaching;
        public int serverPort = 8765;
        public string version = "test";
    }
}
