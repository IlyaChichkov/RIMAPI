# Creating Extensions

This guide covers how to create RIMAPI extensions to add custom functionality, endpoints, and events to the API. Extensions allow other mods to seamlessly integrate with RIMAPI without modifying the core system.

## Runtime requirements

RIMAPI 2.0 targets RimWorld 1.7, .NET 10 and Harmony 3 only. Build extensions against `1.7/Assemblies/RIMAPI.dll` with `TargetFramework` set to `net10.0`. The existing `RimApiContext` interfaces and `/api/v1` routes are retained. For RimWorld 1.5/1.6, use RIMAPI 1.12.0 and matching legacy extension builds.

## Error results in RIMAPI 2.0

Error status no longer depends on message text. Return `ApiResult.NotFound(reason)` for a missing resource, `ValidationFail(reason)` for invalid input, or `Fail(reason, HttpStatusCode.Forbidden)` for an explicit status. The existing one-argument `Fail(reason)` is retained and now always returns 500. Failed responses include `error_code`; successful response shapes are unchanged. See [API conventions](api_conventions.md#migrating-error-responses-for-rimapi-20).

## Migrating to RIMAPI 1.12.0

!!! warning "HTTP context migration introduced in RIMAPI 1.12.0"
    Rebuild extensions against RIMAPI 1.12.0. `IExtensionRouter` callbacks and controller methods now accept `RIMAPI.Http.RimApiContext` instead of `System.Net.HttpListenerContext`. This also changes request and response helper signatures.

1. Add `using RIMAPI.Http;` and change handler parameters to `RimApiContext`.
2. Replace `Request.InputStream` reads with `await context.Request.ReadBodyBytesAsync()`. Decode bytes with `context.Request.ContentEncoding` if needed, or use `await context.Request.ReadBodyAsync<MyDto>()` for JSON.
3. Keep using `Request.QueryString`, `Request.Headers`, `Response.StatusCode` and RIMAPI's response helpers. For raw responses, set `Response.ContentType` and call `await context.Response.SendAsync(bytes)`; this sends and completes the response. For streaming, set `Response.SendChunked = true`, await `WriteChunkAsync(bytes)` for each chunk, and call `Close()` when finished.
4. For current releases, build against `1.7/Assemblies` using .NET 10.

Do not cast the context to a transport-specific type. RIMAPI uses Watson on RimWorld 1.7. HTTP clients continue to use the existing URLs and JSON formats.

## Extension Architecture Overview

Extensions are discovered automatically by RIMAPI and integrated into the API lifecycle:

```mermaid
    graph TB
        A[Mod Loads] --> B[ExtensionRegistry Scan]
        B --> C[Create Extension Instance]
        C --> D[Register Services]
        D --> E[Register Events]
        E --> F[Register Endpoints]
        F --> G[Ready for Requests]
        
        H[Game Events] --> I[Event Registry]
        I --> J[Extension Event Handlers]
        J --> K[SSE Broadcasting]
        
        L[HTTP Requests] --> M[Extension Endpoints]
        M --> N[Extension Services]
        N --> O[Game Integration]
```

## Basic Extension Structure

### Core Interface

All extensions must implement `IRimApiExtension`:

```csharp
    public interface IRimApiExtension
    {
        string ExtensionId { get; }
        string ExtensionName { get; }
        string Version { get; }
        
        void RegisterServices(IServiceCollection services);
        void RegisterEvents(IEventRegistry eventRegistry);
        void RegisterEndpoints(IExtensionRouter router);
    }
```

### Minimal Extension Example

```csharp
using System.Threading.Tasks;
using RIMAPI.Core;
using RIMAPI.Http;

public sealed class ExampleExtension : IRimApiExtension
{
    public string ExtensionId => "example";
    public string ExtensionName => "Example API";
    public string Version => "1.0.0";

    public void RegisterServices(IServiceCollection services) { }
    public void RegisterEvents(IEventRegistry events) { }

    public void RegisterEndpoints(IExtensionRouter router)
    {
        router.Get("/ping", Ping);
    }

    private static async Task Ping(RimApiContext context)
    {
        await ResponseBuilder.SendSuccess(context.Response, new { message = "pong" });
    }
}
```

This endpoint is available at `GET /api/v1/example/ping`.

## Extension Discovery

RIMAPI automatically discovers extensions by scanning all loaded assemblies for types implementing `IRimApiExtension`. The discovery process:

- Runs automatically when RIMAPI initializes
- Scans all loaded RimWorld mod assemblies
- Creates instances of found extensions
- Isolates errors - one broken extension won't affect others
- Logs all discovered extensions for debugging

## Service Registration

### Dependency Injection in Extensions

Extensions can register their own services using RIMAPI's DI container:

```csharp
    public void RegisterServices(IServiceCollection services)
    {
        // Singleton - one instance for entire application
        services.AddSingleton<IMyConfigService, MyConfigService>();
        
        // Transient - new instance for each resolution
        services.AddTransient<MyExampleController>();
    }
```

### Service Lifetime Guidelines

| Lifetime | Use Case | Example |
| --- | --- | --- |
| **Singleton** | Configuration, shared state, event publishers | `MyConfigService`, `EventAggregator` |
| **Transient** | Business logic, stateless services, request handlers | `DataProcessor`, `ValidationService` |

### Accessing RIMAPI Core Services

Extensions can consume core RIMAPI services through dependency injection:

```csharp
    public class MyService : IMyService
    {
        private readonly IEventPublisher _eventPublisher;
        private readonly IGameStateService _gameState;

        public MyService(IEventPublisher eventPublisher, IGameStateService gameState)
        {
            _eventPublisher = eventPublisher;
            _gameState = gameState;
        }

        public void DoSomething()
        {
            // Use core RIMAPI services
            var state = _gameState.GetGameState();
            if (state.Success)
                _eventPublisher.Publish("my-extension.action-completed", new { tick = state.Data.GameTick });
        }
    }
```

## Event System Integration

### Registering Custom Events

Extensions can define and publish their own SSE events:

```csharp
    public void RegisterEvents(IEventRegistry eventRegistry)
    {
        // Register custom events
        eventRegistry.RegisterEventType("my-extension.item-crafted");
        eventRegistry.RegisterEventType("my-extension.quest-completed");
        eventRegistry.RegisterEventType("my-extension.error-occurred");
        eventRegistry.RegisterEventType("my-extension.game-tick");
    }
```

### Publishing Events

Use the `IEventPublisher` to broadcast events to SSE clients:

```csharp
    public class MyCraftingService
    {
        private readonly IEventPublisher _eventPublisher;

        public MyCraftingService(IEventPublisher eventPublisher)
        {
            _eventPublisher = eventPublisher;
        }

        public void OnItemCrafted(Thing item, Pawn crafter)
        {
            _eventPublisher.Publish("my-extension.item-crafted", new
            {
                itemId = item.thingIDNumber,
                itemName = item.Label,
                crafterName = crafter.Name.ToString(),
                crafterId = crafter.thingIDNumber,
                timestamp = DateTime.UtcNow
            });
        }
    }
```

### Listening to Game Events

Use a game component for periodic work, or Harmony patches for specific game
methods. RimWorld's tick methods are not C# events to which you can subscribe:

```csharp
    using System;
    using Verse;

    public class MyGameEventComponent : GameComponent
    {
        public MyGameEventComponent(Game game) { }

        public override void GameComponentTick()
        {
            // Publish periodic events
            if (Find.TickManager.TicksGame % 60 == 0) // Every 60 ticks
            {
                EventPublisherAccess.Publish("my-extension.game-tick", new
                {
                    tick = Find.TickManager.TicksGame,
                    time = DateTime.UtcNow
                });
            }
        }
    }
```

## Endpoint Registration

Use `router.Get`, `router.Post`, `router.Put`, `router.Delete` or `router.AddRoute`. Every callback has the signature `Task Handler(RimApiContext context)`.

```csharp
using System.Threading.Tasks;
using RIMAPI.Core;
using RIMAPI.Http;

public sealed class EchoRequest
{
    public string Message { get; set; }
}

public static class EchoEndpoint
{
    public static void Register(IExtensionRouter router)
    {
        router.Post("/echo", Echo);
    }

    private static async Task Echo(RimApiContext context)
    {
        var body = await context.Request.ReadBodyAsync<EchoRequest>();
        if (string.IsNullOrWhiteSpace(body?.Message))
        {
            await context.SendJsonResponse(ApiResult.ValidationFail("message is required"));
            return;
        }

        await ResponseBuilder.SendSuccess(context.Response, new { message = body.Message });
    }
}
```

### Controller-Based Endpoints

For complex APIs, use controller classes with auto-routing:

```csharp
    using System.Net;
    using System.Threading.Tasks;
    using RIMAPI.Core;
    using RIMAPI.Http;

    // Register with router.RegisterController<ItemsController>().
    public class ItemsController
    {
        private readonly IItemsService _itemsService;

        public ItemsController(IItemsService itemsService)
        {
            _itemsService = itemsService;
        }

        [Get("/item")]
        public async Task GetByItemId(RimApiContext context)
        {
            var id = context.Request.QueryString["id"];
            var item = _itemsService.GetItem(id);
            if (item == null)
            {
                await ResponseBuilder.SendError(context.Response, HttpStatusCode.NotFound,
                    $"Item {id} not found");
                return;
            }
                
            await ResponseBuilder.SendSuccess(context.Response, item);
        }
    }
```

### Endpoint Namespacing

All extension endpoints are automatically namespaced to prevent conflicts:

???+ warning
    Your extension registers: `/items`

    Becomes available at: `/api/v1/your-extension-id/items`

    Example URLs:

    **GET** `/api/v1/my-crafting-mod/items`

    **POST** `/api/v1/my-crafting-mod/items`

    **GET** `/api/v1/my-crafting-mod/items?id=123`

## Complete Example: Crafting Extension

### Extension Definition

```csharp
    public class CraftingExtension : IRimApiExtension
    {
        public string ExtensionId => "crafting-mod";
        public string ExtensionName => "Advanced Crafting API";
        public string Version => "1.0.0";

        public void RegisterServices(IServiceCollection services)
        {
            services.AddSingleton<ICraftingService, CraftingService>();
            services.AddSingleton<ICraftingEventService, CraftingEventService>();
            services.AddTransient<IRecipeService, RecipeService>();
            services.AddTransient<CraftingController>();
        }

        public void RegisterEvents(IEventRegistry eventRegistry)
        {
            eventRegistry.RegisterEventType("crafting.recipe-started");
            eventRegistry.RegisterEventType("crafting.recipe-completed");
            eventRegistry.RegisterEventType("crafting.recipe-failed");
            eventRegistry.RegisterEventType("crafting.materials-low");
        }

        public void RegisterEndpoints(IExtensionRouter router)
        {
            // Manual endpoint registration
            router.RegisterController<CraftingController>();
            
            // Register the controller and its service dependencies in RegisterServices.
        }
    }
```

### Supporting Services

```csharp
    public class CraftingService : ICraftingService
    {
        private readonly IEventPublisher _eventPublisher;
        private readonly IGameStateService _gameState;

        public CraftingService(IEventPublisher eventPublisher, IGameStateService gameState)
        {
            _eventPublisher = eventPublisher;
            _gameState = gameState;
        }

        public bool StartCrafting(string recipeDefName, string colonistId = null)
        {
            try
            {
                // Implementation logic here
                _eventPublisher.Publish("crafting.recipe-started", new
                {
                    recipe = recipeDefName,
                    colonist = colonistId,
                    timestamp = DateTime.UtcNow
                });
                
                return true;
            }
            catch (Exception ex)
            {
                _eventPublisher.Publish("crafting.recipe-failed", new
                {
                    recipe = recipeDefName,
                    error = ex.Message,
                    timestamp = DateTime.UtcNow
                });
                
                return false;
            }
        }
    }
```

## Error Handling and Isolation

### Extension Error Isolation

RIMAPI provides error isolation to prevent one broken extension from affecting others:

- Exceptions in extension initialization are caught and logged
- Failed service registration doesn't affect other extensions
- Endpoint errors return proper HTTP status codes
- Event publishing failures are logged but don't crash the system

### Proper Error Handling in Extensions

```csharp
    public class RobustCraftingService
    {
        public ApiResult<CraftingResult> StartCrafting(string recipeDefName)
        {
            try
            {
                if (string.IsNullOrEmpty(recipeDefName))
                    return ApiResult<CraftingResult>.ValidationFail("Recipe definition name is required");
                    
                var recipeDef = DefDatabase<RecipeDef>.GetNamed(recipeDefName, false);
                if (recipeDef == null)
                    return ApiResult<CraftingResult>.NotFound($"Recipe {recipeDefName} not found");
                    
                // Business logic here
                return ApiResult<CraftingResult>.Ok(new CraftingResult { Success = true });
            }
            catch (Exception ex)
            {
                LogApi.Error($"Crafting failed for {recipeDefName}: {ex}");
                return ApiResult<CraftingResult>.Fail($"Crafting failed: {ex.Message}");
            }
        }
    }
```

## Testing Your Extension

### Development Testing Checklist

- [ ] Extension is discovered and registered by RIMAPI
- [ ] Services are properly registered and resolvable
- [ ] Events are registered and can be published
- [ ] Endpoints respond correctly to HTTP requests
- [ ] Error handling works as expected
- [ ] No unacceptable performance impact on the game
- [ ] Works alongside the mods you intend to support

### Versioning

```csharp
    public string Version => "1.2.3"; // Major.Minor.Patch

    // Update version when:
    // - Major: Breaking changes to API
    // - Minor: New features, backward compatible
    // - Patch: Bug fixes, no API changes
```

## Next Steps

- Start with the [minimal extension example](#minimal-extension-example).
- Learn about [creating endpoints](../contributors_guide/creating_endpoints.md).
- Review the [API conventions](api_conventions.md).
- Check the [API reference](../api/index.md) for available endpoints.
