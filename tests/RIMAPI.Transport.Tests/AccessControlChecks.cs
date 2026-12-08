using System.Net;
using RIMAPI.Core;

public static class AccessControlChecks
{
    private static int _handlerCalls;

    public static Router CreateRouter()
    {
        var allowed = CorsUtil.ParseAllowedOrigins("https://dashboard.example:443/, http://localhost:3000");
        Require(allowed.Count == 2 && allowed.Contains("https://dashboard.example"), "Origins normalize default ports");
        var router = new Router(allowed);
        foreach (var method in new[] { "GET", "POST" })
            router.AddRoute(method, "/restricted", context =>
            {
                Interlocked.Increment(ref _handlerCalls);
                return context.SendSuccess();
            });
        var noBrowserOrigins = new Router(CorsUtil.ParseAllowedOrigins(""));
        noBrowserOrigins.AddRoute("GET", "/restricted/disabled", context => context.SendSuccess());
        router.AddRoute("GET", "/restricted/disabled", noBrowserOrigins.RouteRequest);
        return router;
    }

    public static async Task Run(HttpClient client)
    {
        foreach (var origin in new[] { "https://dashboard.example", "http://localhost:3000" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/restricted");
            request.Headers.Add("Origin", origin);
            using var response = await client.SendAsync(request);
            response.EnsureSuccessStatusCode();
            Require(response.Headers.GetValues("Access-Control-Allow-Origin").Single() == origin, "Allowed origin is returned exactly");
            Require(response.Headers.GetValues("Vary").Contains("Origin"), "CORS responses vary by Origin");
            Require(response.Headers.GetValues("Access-Control-Allow-Credentials").Single() == "true", "Allowed dashboard retains credential support");
        }
        var before = Volatile.Read(ref _handlerCalls);
        foreach (var origin in new[] { "https://evil.example", "https://dashboard.example.evil", "null" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/restricted");
            request.Headers.Add("Origin", origin);
            using var response = await client.SendAsync(request);
            Require(response.StatusCode == HttpStatusCode.Forbidden, "Disallowed browser request returns 403");
            Require(!response.Headers.Contains("Access-Control-Allow-Origin"), "Disallowed origin is never echoed");
            Require(Volatile.Read(ref _handlerCalls) == before, "Disallowed origin cannot execute a state-changing handler");
        }
        foreach (var (origin, status) in new[] { ("https://dashboard.example", HttpStatusCode.NoContent), ("https://evil.example", HttpStatusCode.Forbidden) })
        {
            using var request = new HttpRequestMessage(HttpMethod.Options, "/restricted");
            request.Headers.Add("Origin", origin);
            request.Headers.Add("Access-Control-Request-Method", "POST");
            request.Headers.Add("Access-Control-Request-Headers", "content-type, authorization");
            using var response = await client.SendAsync(request);
            Require(response.StatusCode == status, "Preflight uses the same origin policy");
            if (status == HttpStatusCode.NoContent)
                Require(response.Headers.GetValues("Access-Control-Allow-Headers").Single().Contains("authorization"), "Preflight permits requested dashboard headers");
            Require(Volatile.Read(ref _handlerCalls) == before, "Preflight does not execute the handler");
        }
        using (var response = await client.GetAsync("/restricted"))
            response.EnsureSuccessStatusCode();
        Require(Volatile.Read(ref _handlerCalls) == before + 1, "Non-browser clients work without Origin");
        using (var request = new HttpRequestMessage(HttpMethod.Get, "/restricted/disabled"))
        {
            request.Headers.Add("Origin", "https://dashboard.example");
            using var response = await client.SendAsync(request);
            Require(response.StatusCode == HttpStatusCode.Forbidden, "Empty policy blocks browser origins");
            Require(!response.Headers.Contains("Access-Control-Allow-Origin"), "Stricter policy removes an earlier CORS grant");
        }
        using (var request = new HttpRequestMessage(HttpMethod.Get, "/contract/success"))
        {
            request.Headers.Add("Origin", "https://arbitrary.example");
            using var response = await client.SendAsync(request);
            response.EnsureSuccessStatusCode();
            Require(response.Headers.GetValues("Access-Control-Allow-Origin").Single() == "https://arbitrary.example", "Default policy retains dashboard compatibility");
        }
        Require(CorsUtil.ParseAllowedOrigins("*") == null, "Wildcard keeps the existing unrestricted browser policy");
        Require(CorsUtil.ParseAllowedOrigins("").Count == 0, "Empty configuration permits no browser origins");
        foreach (var invalid in new[] { "https://dashboard.example/path", "https://dashboard.example?x=1", "https://user:pass@dashboard.example", "ftp://dashboard.example", "*,https://dashboard.example" })
        {
            var rejected = false;
            try { CorsUtil.ParseAllowedOrigins(invalid); }
            catch (ArgumentException) { rejected = true; }
            Require(rejected, "Invalid origin configuration fails closed");
        }
        Console.WriteLine("CORS regression checks passed.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
