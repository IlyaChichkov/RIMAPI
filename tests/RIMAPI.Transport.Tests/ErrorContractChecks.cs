using System.Net;
using System.Text;
using System.Text.Json;
using RIMAPI.Core;
using RIMAPI.Http;

public static class ErrorContractChecks
{
    public static Router CreateRouter()
    {
        var router = new Router();
        router.AddRoute("GET", "/contract/internal", c => c.SendJsonResponse(ApiResult.Fail("validation unauthorized not found")));
        router.AddRoute("GET", "/contract/generic-internal", c => c.SendJsonResponse(ApiResult<int>.Fail("resource not found")));
        router.AddRoute("GET", "/contract/not-found", c => c.SendJsonResponse(ApiResult.NotFound("Ресурс отсутствует")));
        router.AddRoute("GET", "/contract/generic-not-found", c => c.SendJsonResponse(ApiResult<int>.NotFound("validation unauthorized")));
        router.AddRoute("GET", "/contract/validation", c => c.SendJsonResponse(ApiResult.ValidationFail("resource not found")));
        router.AddRoute("GET", "/contract/generic-validation", c => c.SendJsonResponse(ApiResult<int>.ValidationFail("resource not found")));
        router.AddRoute("GET", "/contract/forbidden", c => c.SendError(HttpStatusCode.Forbidden, "resource not found"));
        router.AddRoute("GET", "/contract/unauthorized", c => c.SendError(HttpStatusCode.Unauthorized, "Credentials required"));
        router.AddRoute("GET", "/contract/conflict", c => c.SendJsonResponse(ApiResult.Fail("Busy", HttpStatusCode.Conflict)));
        router.AddRoute("GET", "/contract/validation-list", c => c.SendValidationError(new[] { "id is required", "name is required" }));
        router.AddRoute("GET", "/contract/not-implemented", c => c.SendJsonResponse(ApiResult.Unimplemented()));
        router.AddRoute("GET", "/contract/custom", c => c.SendJsonResponse(ApiResult.Fail("Busy", HttpStatusCode.ServiceUnavailable, "game_busy")));
        router.AddRoute("GET", "/contract/success", c => c.SendJsonResponse(ApiResult<int>.Ok(42)));
        router.AddRoute("GET", "/contract/partial", c => c.SendJsonResponse(ApiResult<int>.Partial(42, new[] { "Some items were skipped" })));
        new AutoRouteRegistry(new TestProvider(), router).RegisterController<ContractController>();
        return router;
    }

    public static async Task Run(HttpClient client)
    {
        var cases = new[]
        {
            ("internal", 500, "internal_error"), ("generic-internal", 500, "internal_error"),
            ("not-found", 404, "not_found"), ("generic-not-found", 404, "not_found"),
            ("validation", 400, "validation_error"), ("generic-validation", 400, "validation_error"),
            ("forbidden", 403, "forbidden"), ("unauthorized", 401, "unauthorized"),
            ("conflict", 409, "conflict"), ("validation-list", 400, "validation_error"),
            ("not-implemented", 501, "not_implemented"), ("custom", 503, "game_busy"),
            ("required", 400, "validation_error"), ("required?id=wrong", 400, "validation_error"),
            ("required-async", 400, "validation_error"), ("required-async?id=wrong", 400, "validation_error"),
            ("throws", 500, "internal_error"), ("unknown", 404, "not_found"),
        };
        foreach (var (path, status, code) in cases)
        {
            using var response = await client.GetAsync("/contract/" + path);
            await CheckFailure(response, status, code);
            Console.WriteLine($"PASS explicit HTTP status and error code: {path} => {status}/{code}");
        }
        foreach (var body in new[] { "{broken", "{\"id\":\"wrong\"}", "", "null" })
        {
            using var invalidJson = await client.PostAsync("/contract/json", new StringContent(body, Encoding.UTF8, "application/json"));
            await CheckFailure(invalidJson, 400, "validation_error");
        }
        using (var validJson = await client.PostAsync("/contract/json", new StringContent("{\"id\":42}", Encoding.UTF8, "application/json")))
        {
            validJson.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await validJson.Content.ReadAsStringAsync());
            Require(json.RootElement.GetProperty("data").GetProperty("id").GetInt32() == 42, "Typed JSON reader preserves valid data");
        }
        foreach (var path in new[] { "success", "partial", "required?id=42", "required-async?id=42" })
        {
            using var response = await client.GetAsync("/contract/" + path);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var value = json.RootElement;
            Require(value.GetProperty("success").GetBoolean(), "Success envelope");
            Require(value.GetProperty("data").GetInt32() == 42, "Success data");
            Require(!value.TryGetProperty("error_code", out _), "Success omits error_code");
            Require(!value.TryGetProperty("status_code", out _), "HTTP status is not serialized");
            if (path == "partial") Require(value.GetProperty("warnings").GetArrayLength() == 1, "Partial result preserves warnings");
        }
        Require(typeof(ApiResult).GetMethod("Fail", new[] { typeof(string) }) != null, "Existing one-argument Fail method remains available");
        Console.WriteLine("Error contract regression checks passed.");
    }

    private static async Task CheckFailure(HttpResponseMessage response, int status, string code)
    {
        var body = await response.Content.ReadAsStringAsync();
        Require((int)response.StatusCode == status, $"Expected HTTP {status}, received {(int)response.StatusCode}: {body}");
        using var json = JsonDocument.Parse(body);
        var value = json.RootElement;
        Require(!value.GetProperty("success").GetBoolean(), "Failure envelope");
        Require(value.GetProperty("error_code").GetString() == code, "Machine-readable error code");
        Require(value.GetProperty("errors").GetArrayLength() > 0, "Human-readable errors remain available");
        Require(!value.TryGetProperty("status_code", out _), "HTTP status is not serialized");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class TestProvider : IServiceProvider
    {
        public object GetService(Type type) => type == typeof(ContractController) ? new ContractController() : null;
    }
}

public sealed class ContractController
{
    [Get("/contract/required")]
    public Task Required(RimApiContext context) => context.SendSuccess(RequestParser.GetIntParameter(context, "id"));

    [Get("/contract/required-async")]
    public async Task RequiredAsync(RimApiContext context)
    {
        await Task.Yield();
        await context.SendSuccess(RequestParser.GetIntParameter(context, "id"));
    }

    [Get("/contract/throws")]
    public Task Throws(RimApiContext context) => throw new InvalidOperationException("validation unauthorized not found");

    [Post("/contract/json")]
    public async Task Json(RimApiContext context)
    {
        var parsed = await context.Request.ReadBodyAsync<Dictionary<string, int>>();
        if (parsed == null)
        {
            await context.SendJsonResponse(ApiResult.ValidationFail("request body is required"));
            return;
        }
        await context.SendSuccess(parsed);
    }
}
