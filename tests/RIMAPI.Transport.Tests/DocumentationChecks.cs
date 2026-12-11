using System.Net;
using System.Reflection;
using System.Text.Json;
using RIMAPI.Core;

public static class DocumentationChecks
{
    public static Router CreateRouter()
    {
        var registry = new ExtensionRegistry();
        registry.Extensions.Add(new TestExtension());
        var service = new DocumentationService(registry, new RIMAPI.RIMAPI_Settings());
        var controller = new DocumentationController(service);
        var router = new Router();
        new AutoRouteRegistry(new Provider(controller), router).RegisterController<DocumentationController>();
        if (router.GetRegisteredRoutes().Count() != 5)
            throw new InvalidOperationException("All five documentation endpoints must register exactly once");
        return router;
    }

    public static async Task Run(HttpClient client)
    {
        using (var response = await client.GetAsync("/api/v1/docs/extensions/example-mod"))
        {
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var data = json.RootElement.GetProperty("data");
            if (data.GetProperty("extension_id").GetString() != "example-mod" ||
                data.GetProperty("name").GetString() != "A different display name")
                throw new InvalidOperationException("Extension lookup must use its ID, not its display name");
        }
        using (var response = await client.GetAsync("/api/v1/docs/extensions/missing"))
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (response.StatusCode != HttpStatusCode.NotFound ||
                json.RootElement.GetProperty("error_code").GetString() != "not_found")
                throw new InvalidOperationException("Missing extension documentation must return 404/not_found");
        }
        using (var response = await client.GetAsync("/api/v1/docs/export?format=json"))
        {
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (json.RootElement.GetProperty("Sections").GetArrayLength() != 2)
                throw new InvalidOperationException("Documentation export must return core and extension sections");
        }
        Console.WriteLine("PASS all documentation routes register once; extension ID lookup, 404 and export work over HTTP");
    }

    private sealed class Provider(DocumentationController controller) : IServiceProvider
    {
        public object GetService(Type type) => type == typeof(DocumentationController) ? controller : null;
    }
}

// Test-only substitutes for the game/mod registry. Documentation generation,
// reflection, routing, controllers and HTTP transport all use production code.
namespace RIMAPI.Core
{
    public sealed class ApiServer { }
    public sealed class ExtensionRegistry { public List<TestExtension> Extensions { get; } = new(); }
    public sealed class TestExtension
    {
        public string ExtensionId => "example-mod";
        public string ExtensionName => "A different display name";
        public string Version => "1.0";
    }
}

namespace Verse
{
    public static class GenFilePaths { public static string ModsFolderPath => Path.GetTempPath(); }
    public static class LoadedModManager { public static List<ModContentPack> RunningMods { get; } = new(); }
    public sealed class ModContentPack
    {
        public string RootDir;
        public ModAssembliesHandler assemblies = new();
    }
    public sealed class ModAssembliesHandler { public List<Assembly> loadedAssemblies = new(); }
}
