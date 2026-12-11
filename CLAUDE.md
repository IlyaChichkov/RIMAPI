# RIMAPI project guide

Read and follow [AGENTS.md](AGENTS.md) for repository workflow, implementation
rules, validation commands, runtime testing and release boundaries. This file
provides the project map and current API behavior; keep the two complementary.

RIMAPI embeds an HTTP API into RimWorld so scripts, dashboards and agents can
inspect and control a running game. The default address is
`http://localhost:8765/`. Discover the current API with a single
`GET /api/v1/docs?format=json`; use controller metadata and YAML reference docs
for body fields and preconditions rather than assuming reflected parameters
describe every request field.

## Platform and repository map

The upcoming 2.0 targets RimWorld 1.7, .NET 10, Harmony 3 and the Watson HTTP
transport. JSON uses the bundled `Libraries/Newtonsoft.Json.dll` with
`SnakeCaseContractResolver`; check the actual library before using newer APIs.
RIMAPI 1.12.0 is the legacy release for RimWorld 1.5/1.6. Current metadata remains
1.12.0 until release preparation; compatible endpoints remain under `/api/v1`.

| Location | Purpose |
|---|---|
| `Source/RIMAPI/RimApi.sln`, `Source/RIMAPI/RimApi.csproj` | Solution and .NET 10 project |
| `Source/RIMAPI/RIMAPI_Mod.cs` | Mod initialization, Harmony setup, settings UI |
| `Source/RIMAPI/RIMAPI_GameComponent.cs` | Static server lifecycle and frame queue processing |
| `Source/RIMAPI/RIMAPI_Settings.cs` | Persisted server/cache/logging settings |
| `Source/RIMAPI/RimworldRestApi/Core/` | Transport, routing, DI, response envelopes, cache, SSE, logs and docs |
| `Source/RIMAPI/RimworldRestApi/Controllers/` | Thin HTTP controllers grouped by domain |
| `Source/RIMAPI/RimworldRestApi/BaseControllers/` | Runtime documentation controller |
| `Source/RIMAPI/RimworldRestApi/Services/` | Game operations and their interfaces |
| `Source/RIMAPI/RimworldRestApi/Models/` | Public request/response DTOs |
| `Source/RIMAPI/RimworldRestApi/Helpers/`, `Hooks/`, `Camera/` | Game adapters, Harmony patches and camera streaming |
| `1.7/Assemblies/` | Ignored build output for every supported configuration |
| `About/`, `Languages/` | Mod metadata and translations |
| `docs/_api_macroses/controllers/` | English API YAML and `ru/` translations |
| `docs/api/` | MkDocs reference pages, templates and compact LLM index |
| `scripts/docs/` | Strict YAML loading, generation and route consistency checks |
| `tests/RIMAPI.Transport.Tests/` | Executable transport and regression checks |
| `tests/test_package_release.py`, `tests/test_api_docs.py` | Packaging and documentation tests |
| `tests/bruno_api_collection/` | Manual HTTP request collection |

Use full paths under `Source/RIMAPI/RimworldRestApi/` for the abbreviated core
paths below. Folder names do not always match namespaces or historical public
type spellings.

## Execution and extension model

`Core/HttpContext/WatsonTransport.cs` adapts HTTP requests into `RimApiContext`.
`Core/ApiServer.cs` queues them, and the persistent `RimApiServerProcess.Update()`
calls `RIMAPI_GameComponent.ProcessServerQueues()` even at the main menu or on
pause. A frame dispatches up to ten queued requests. The router checks CORS before
handlers execute, then an attributed controller parses input and calls a service.
Keep game reads/mutations on the game thread, including deferred operations.

DI uses the repository's `ServiceCollection` / `ServiceProvider`. Controllers are
transient; services can be singletons. `ApiServer` discovers matching service
interfaces/implementations and also registers explicit instances. Inspect its
registration code before adding a dependency. Extension discovery, endpoint
registration and documentation must share the same `ExtensionRegistry` instance.

Other mods implement `IRimApiExtension` to register services, routes and SSE events.
Start with [creating_extensions.md](docs/developer_guide/creating_extensions.md).
`Core/SSE/SseService.cs` publishes events through the event registry/publisher;
Harmony hooks live in `Hooks/`.

`Core/Caching/CachingService.cs` supports absolute, sliding, never and game-tick
expiration. Response filtering must preserve cached objects. Cache keys must
include selections; a game identity change invalidates colony data independently
of tick equality. Disable response caching when observations must reflect each
individual simulation step.

## API contracts for agent workflows

Regular JSON endpoints use `ApiResult` / `ApiResult<T>`: `success`, optional
`data`, `errors`, `warnings`, `timestamp`, and `error_code` on failure. Streaming,
image and documentation export routes can have their own content formats.
`Core/HttpContext/ResponseBuilder.cs` contains result factories/serialization;
`ApiErrorCodes.cs` defines default status mappings. Use
`await context.SendJsonResponse(result)` in ordinary handlers.

| Operation | Completion and failure behavior |
|---|---|
| `POST /api/v1/game/load`, `/api/v1/game/start`, `/api/v1/game/start/devquick` | Optional JSON `wait_for_completion`. Default/false acknowledges scheduling. True waits for the requested game's initialization and long events, then returns `GameStateDto`. A 300-second timeout returns 504 / `operation_timeout` without cancelling the underlying operation. Overlapping start/load requests return 409 while a completion wait is pending. |
| `POST /api/v1/game/save` | Optional `wait_for_write`. True waits for the save event and confirms a written file with `path`, `bytes` and `tick`; timeout does not cancel the queued save. Without it, success acknowledges scheduling. |
| `POST /api/v1/game/step` | Required JSON integer `ticks`, 1–60000. Requires a Playing game explicitly paused with `speed=0`, without blocking dialogs, long events or fast ecology. Executes normal ticks across frames and returns `start_tick`, `end_tick`, `ticks_advanced`, `is_paused`. Interruption or the 120-second timeout stops further ticking and returns partial data. While active, step/speed/save/start/load/menu/quit conflict with 409. |
| `GET /api/v1/dev/debug-actions?filter=...` and `POST /api/v1/dev/debug-actions/run?id=...` | Discover stable IDs, then run eligible parameterless, non-generic static void `DebugActionType.Action` methods. Tools/targets are not runnable. Program state and DLC restrictions are checked at invocation; `is_runnable` alone does not guarantee availability now. |
| `GET /api/v1/dev/logs` | Read bounded, non-destructive game/engine/mod history with optional stacks. Follow `next_after_id` while `has_more`, reuse `session_id`, and inspect `cursor_lost`/`dropped_count`. A process restart changes session (409 / `log_session_changed`); save/load and API restart retain it. Old Player.log contents are not imported. |
| `/api/v1/camera/screenshot` and `/api/v1/camera/screenshot/native` | Require an available rendered map; unavailable rendering returns 503 / `capture_unavailable`, concurrent captures 409. Native success confirms scheduling, not completed disk writing. |

The timeout semantics differ: start/load/save may still complete after a timeout;
time stepping stops further work and reports progress. Never blindly retry a
mutation after a timeout or lost response. A client disconnect does not cancel
accepted ticks, and a tick stuck inside the game thread cannot be preempted.
Read [API conventions](docs/developer_guide/api_conventions.md) for the full loop.

Numeric queries use a decimal point regardless of host locale. IDs are integers;
map IDs are `Map.uniqueID`, not list indexes. Discover them through `/api/v1/maps`.
defNames are case-sensitive (`Plant_Potato`, `Equip`); ground coordinates use
`{"x":120,"y":0,"z":130}`. Query names follow the exact controller parser names.

`serverIP` defaults to `localhost`. `allowedOrigins` is a comma-separated CORS
allowlist: `*` allows all browser origins, empty denies them. Both settings take
effect on server restart. CORS is not authentication; clients without Origin are
unaffected.

## Further references

- [API reference](docs/api/index.md) and [compact LLM index](docs/api/llms-compact.md).
- [Endpoint guide](docs/contributors_guide/creating_endpoints.md) and
  [architecture](docs/contributors_guide/architecture.md).
- [Changelog](CHANGELOG.md) for implemented changes; local plans can include
  proposals that have not been implemented. Verify behavior in source/runtime.
- The separate `rimapi-agent-skills` repository contains client-side usage skills;
  this repository's `AGENTS.md` governs development of the mod itself.
