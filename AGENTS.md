# Working on RIMAPI

These instructions apply throughout this repository. This file contains the
development workflow, project map and current API contracts for agents.

RIMAPI embeds an HTTP API into RimWorld so scripts, dashboards and agents can
inspect and control a running game. The default address is
`http://localhost:8765/`. Discover the current API with a single
`GET /api/v1/docs?format=json`; use controller metadata and YAML reference docs
for body fields and preconditions rather than assuming reflected parameters
describe every request field.

## Scope and workflow

- Development targets RIMAPI 2.x for **RimWorld 1.7 / .NET 10 / Harmony 3**.
  RIMAPI 1.12.0 remains the legacy release for RimWorld 1.5/1.6. Release metadata targets 2.0.0;
  change it only as part of explicit release preparation.
- Inspect `git status` before editing. Preserve existing work and unrelated
  untracked files. Stage explicit paths rather than everything in the workspace.
- Follow the owner's current scope. Record decisions requiring owner input in
  an appropriate `QUESTIONS_*.md` file and continue independent work. Existing
  decisions are in [QUESTIONS_2.0.md](QUESTIONS_2.0.md) and
  [QUESTIONS_AUDIT_2.0.md](QUESTIONS_AUDIT_2.0.md). Cache defaults are agreed:
  caching disabled, statistics logging disabled, expiration 60 seconds.
- When committing, use `type: lowercase imperative summary`, for example
  `feat: add game time stepping` or `fix: preserve shared API paths`.
  Keep commits focused and include meaningful validation details in the body.
- A local code change or commit is not a request to push, publish a release,
  upload to Workshop, or rewrite remote history. Follow explicit owner instructions
  for those operations.

## Implementation rules

- Keep controllers thin: parse input, call a service, send an `ApiResult`.
  Services/helpers own RimWorld access; public DTOs must not expose game objects.
  Use the existing `RIMAPI.Controllers`, `RIMAPI.Services`, `RIMAPI.Models` and
  `RIMAPI.Core` namespaces rather than deriving namespaces from folder names.
- Requests enter through Watson, are queued, and are dispatched on the game
  thread by `RIMAPI_GameComponent.ProcessServerQueues()`. Preserve this guarantee
  when adding awaits or deferred work. Never use `Task.Run` or timer callbacks
  to access `Verse`, `RimWorld`, Unity objects, or mutate the game.
- Keep long-running operations responsive across frames. Use the existing
  completion/stepping patterns, distinguish acceptance from completion, and
  document whether a timeout stops work or merely stops waiting.
- Controllers use `RimApiContext` / `RimApiRequest` / `RimApiResponse` and
  `context.SendJsonResponse(result)`. Keep Watson-specific types inside the
  transport adapter. Do not reintroduce HttpListener or legacy build branches.
- Preserve compatible `/api/v1` routes and extension contracts. Do not rename
  public types or members just to fix spelling without a planned migration.
- Use explicit result factories/statuses: `Ok`, `Partial`, `ValidationFail`,
  `NotFound`, or `Fail(reason, status, errorCode)`. A one-argument `Fail` means
  HTTP 500. Never guess status codes by searching error text. Keep JSON parsing
  errors visible to the router so malformed input returns 400.
- JSON DTO properties serialize to `snake_case`. Query names are exactly those
  read by the controller. Parse numeric input with invariant culture, reject
  non-finite values, and use ordinal comparisons for identifiers and defNames.
  IDs are integers; obtain map IDs from `/api/v1/maps`, not an assumed map index.
- Response filtering must not mutate cached results, envelopes, DTOs or nested
  collections. Include input selections in cache keys and retain game-identity
  invalidation even when two loaded games have the same tick counter.
- Logging endpoints must remain quiet when polled: avoid logging their request
  traces or response payloads back into the captured log history.

## Adding or changing an endpoint

1. Inspect the nearest controller/service and
   [API conventions](docs/developer_guide/api_conventions.md).
2. Add DTOs under `Source/RIMAPI/RimworldRestApi/Models/` and business logic under
   `Services/`. Register required dependencies in `ApiServer`.
3. Use a route attribute on a `Task Handler(RimApiContext context)` method.
   HTTP-specific attributes inherit `RouteAttribute`; register them only once.
   Add `EndpointMetadata`, including body fields, preconditions, completion
   behavior and error semantics. Add a response example where useful.
4. Update English YAML in `docs/_api_macroses/controllers/<Controller>.yml` and
   Russian YAML in `docs/_api_macroses/controllers/ru/<Controller>.ru.yml`.
   When methods share a path, use distinct keys such as `GET /path` and
   `POST /path`, each with the matching `method`. Duplicate YAML keys are errors.
   Generated reference pages and LLM indexes consume this source.
5. Add a concise `[Unreleased]` changelog entry and appropriate regression or
   integration coverage. Add a Bruno request when useful for manual testing.

## Validation

Run commands from the repository root with a .NET 10 SDK. All three build
configurations write to `1.7/Assemblies/`, so run builds **sequentially**.

```bash
dotnet build Source/RIMAPI/RimApi.sln -c Debug --nologo
dotnet build Source/RIMAPI/RimApi.sln -c Release --nologo
dotnet build Source/RIMAPI/RimApi.csproj -c Release-1.7 --nologo
dotnet run --project tests/RIMAPI.Transport.Tests -c Release
python3 -m unittest discover -s tests -p test_package_release.py
python3 -m unittest discover -s tests -p test_api_docs.py
python3 scripts/docs/mkdocs_check_api.py
git diff --check
```

The documentation commands need PyYAML. Use the available Python environment;
CI installs it with `python -m pip install pyyaml`. The full site's dependency
list and build command are in [.github/workflows/deploy.yml](.github/workflows/deploy.yml).
YAML formatting/method-fixing scripts modify files: inspect their diff.

Choose checks appropriate to the change. Pure prose edits need link/path/content
review, not game launches or a full C# rebuild. Transport tests link production
code with limited game substitutes; they do not prove behavior inside RimWorld.
For changes depending on game ticks, loading, saving, rendering or lifecycle,
also validate against the real game when available. Clearly report unavailable
checks and separate intentional fixture errors from unexpected game errors.

For packaging, finish with a Release build and use the version currently in
metadata (or the explicitly requested release version):

```bash
dotnet build Source/RIMAPI/RimApi.csproj -c Release --nologo
python3 scripts/package_release.py --version <metadata-version> --output dist
```

Do not run angle-bracket placeholders literally. The packager validates metadata,
the required runtime DLLs and the absence of legacy version directories.

## Runtime testing

- If present, read the local `REMOTE_PC_HANDOFF.md` before using the remote PC;
  the newest numbered section describes the latest test setup and cleanup.
  Recheck connectivity, processes and ports rather than trusting an old snapshot.
- Reuse the isolated test installation/profile. Preserve the normal Steam
  installation, user settings and saves. Do not recursively delete game junctions
  or edit files shared through hard links.
- Keep private hosts, paths, credentials, fixture mods, screenshots and runtime
  logs out of tracked documentation and release packages. `agent_tools/` and
  `REMOTE_PC_HANDOFF.md` are local materials; verify Git exclusions before adding
  artifacts. Do not commit generated DLLs, ZIPs or rendered documentation.
- Record the tested source/build identity and DLL hash, requested operations,
  actual responses and meaningful postconditions. A queued save or screenshot
  response alone does not establish that a file was written.
- Close test game processes and remove only the temporary tasks/tunnels you
  created. Preserve the VPN connection and unrelated processes. Update the local
  handoff with the final state; report any unfinished cleanup.

## Releases

Only perform release work when requested. Use `scripts/bump_version.py` instead
of manually editing version strings. It also updates the changelog and stages
only its changed metadata/changelog files; inspect the staged diff carefully.
Use `--no-stage` when staging manually. Dependency/tool pins are independent. Follow
[release_flow.md](docs/contributors_guide/release_flow.md) and the owner's current
branch/publishing instructions. Keep a mod-version bump separate from an HTTP
API version change; compatible routes remain `/api/v1`.

## Platform and repository map

RIMAPI 2.0 targets RimWorld 1.7, .NET 10, Harmony 3 and the Watson HTTP
transport. JSON uses the bundled `Libraries/Newtonsoft.Json.dll` with
`SnakeCaseContractResolver`; check the actual library before using newer APIs.
RIMAPI 1.12.0 is the legacy release for RimWorld 1.5/1.6. Release metadata is
2.0.0; compatible endpoints remain under `/api/v1`.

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
| `POST /api/v1/game/speed?speed=0` | Success confirms the requested speed was applied. Undefined speeds return 400; no Playing game, screen fades/loss of player control, active stepping or rejected changes return 409. Start/load completion can precede the end of a fade. |
| `POST /api/v1/game/step` | Required JSON integer `ticks`, 1–60000. Requires a Playing game explicitly paused with `speed=0`, without blocking dialogs, long events or fast ecology. Executes normal ticks across frames and returns `start_tick`, `end_tick`, `ticks_advanced`, `is_paused`. Interruption or the 120-second timeout stops further ticking and returns partial data. While active, step/speed/save/start/load/menu/quit conflict with 409. |
| `GET /api/v1/dev/debug-actions?filter=...` and `POST /api/v1/dev/debug-actions/run?id=...` | Discover stable IDs, then run eligible parameterless, non-generic static void `DebugActionType.Action` methods. Tools/targets are not runnable. Program state and DLC restrictions are checked at invocation; `is_runnable` alone does not guarantee availability now. |
| `GET /api/v1/dev/logs` | Read bounded, non-destructive game/engine/mod history with optional stacks. Follow `next_after_id` while `has_more`, reuse `session_id`, and inspect `cursor_lost`/`dropped_count`. A process restart changes session (409 / `log_session_changed`); save/load and API restart retain it. Old Player.log contents are not imported. |
| `/api/v1/camera/screenshot` and `/api/v1/camera/screenshot/native` | Require an available rendered map; unavailable rendering returns 503 / `capture_unavailable`, concurrent captures 409. Native success confirms scheduling, not completed disk writing. |
| `POST /api/v1/mods/workshop/upload` and `GET /api/v1/mods/workshop/uploads/{operation_id}` | Update an existing local mod using the native uploader; required JSON `package_id` and matching `published_file_id` string. No new items. POST success acknowledges an operation; only `data.status=succeeded` confirms Steam completion. Unknown outcomes block new uploads; do not retry automatically. History survives API restart, not game-process restart; last 100 operations retained. Native baking, dialogs, metadata and generated change notes follow the game's behavior. |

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
