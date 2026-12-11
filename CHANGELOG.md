# Changelog
## [Unreleased]

### Added
- **Workshop Mod Updates:** `POST /api/v1/mods/workshop/upload` updates an existing local mod's Workshop item through the native RimWorld uploader, including asset preparation and metadata updates. Requires `package_id` and a matching `published_file_id`; new items are not created. `GET /api/v1/mods/workshop/uploads/{operation_id}` reports preparation, progress, Steam completion/failure and legal-agreement requirements. Operation history survives API restarts; overlapping or unconfirmed uploads block unsafe retries.

## v2.0.0 - 2026-12-11

### Breaking
- **RimWorld 1.7 Only:** The upcoming RIMAPI 2.0 targets .NET 10, Watson and Harmony 3. Support for RimWorld 1.5/1.6, the HttpListener transport and conditional compatibility code have been removed. Use RIMAPI 1.12.0 for those older game versions. Existing `/api/v1` routes and extension HTTP context interfaces are retained.

### Changed
- **Cache Defaults:** Caching and cache statistics logging default to disabled, with a default expiration of 60 seconds. New settings and missing XML fields use the same values; explicitly saved values are retained.
- **Explicit API Errors:** Failed responses include `error_code`, and HTTP statuses are set explicitly rather than guessed from message text. Resource failures use `NotFound`; thrown errors remain 500 even if their text contains `not found`. `SendError` now honors its status argument. Missing/invalid query parameters and malformed JSON return 400, and confirmed-save validation retains its status. The existing one-argument `Fail` methods remain available and mean internal error; extension authors should use explicit factories/statuses.
- **Build and Packaging:** Debug and Release now both target RimWorld 1.7, with `Release-1.7` retained as an alias. Release packaging validates metadata and all runtime dependencies and excludes legacy assembly directories.

### Added
- **Step Game Time:** `POST /api/v1/game/step` advances an explicitly paused game by 1–60000 normal simulation ticks and waits for completion, returning start/end ticks, actual progress and pause state. Work is bounded per frame; overlapping time/lifecycle/save requests return 409. Blocking game states and fast ecology are rejected. Interruptions and the 120-second timeout stop the step and report partial progress.
- **Game Log History for Agents:** `GET /api/v1/dev/logs` exposes non-destructive game, engine and mod log history from RIMAPI initialization, including logged exceptions and optional stacks. Supports severity/text filters, ascending 64-bit cursors and pagination. A session token detects game restarts (409 / `log_session_changed`); eviction and text clipping are explicit. History survives save/load and API restarts, is bounded by entry count and retained text, and works independently of RIMAPI logging. Log polling omits routine request/response traces to prevent feedback.
- **Optional Game Completion Wait:** `POST /api/v1/game/load`, `/game/start` and `/game/start/devquick` accept optional JSON `wait_for_completion`. With `true`, the response contains the requested game's state after its initialization and all long-event finalization; an existing `Playing` session does not satisfy the wait. The wait ends after 300 seconds with HTTP 504 / `operation_timeout`, without cancelling the operation. Overlapping start/load calls return 409 while a completion request is pending. Omitting the field retains the immediate scheduling response; devquick still accepts an empty body.
- **Configurable Browser Origins:** Mod Settings now exposes a persisted CORS allowlist. `*` keeps the existing dashboard behavior, an empty value denies browser origins, and a comma-separated origin list restricts both preflight and actual requests before handlers execute. Settings apply after a server restart.
- **Debug Action Endpoints:** Added `GET /api/v1/dev/debug-actions` to list the debug actions (`LudeonTK.DebugActionAttribute`) of the game and every loaded mod, with an optional case-insensitive `filter`, and `POST /api/v1/dev/debug-actions/run?id=` to run a parameterless static action on the game thread. Action ids are stable across restarts. *(by @romangr)*
- **Confirmed Saves:** `POST /api/v1/game/save` accepts an optional `wait_for_write` field. When it is `true`, the endpoint answers once the save has run, with the file's `path`, `bytes` and game `tick`, or fails when the game did not write the file. It stops waiting after 120 seconds and answers with a timeout error; the queued save is not cancelled. Without it the endpoint behaves as before. *(by @romangr)*

### Fixed
- **Game Speed Confirmation:** Speed changes return 409 while player control is unavailable (including screen fades) or when the game rejects the value. Undefined speeds return 400. Success now confirms the requested speed instead of acknowledging a setter that silently ignored it.
- **Release Preparation:** Version bumps preserve unrelated tool pins, validate all metadata before writing, and stage only changed release files. Corrected stale release instructions, README links and the update manifest branch.
- **Cache Isolation:** Filtering a response no longer changes cached data for later clients, including nested collections and arrays. Game changes invalidate old colony data even when tick counters match. Definition selections have separate cache keys; caravan paths use a key per caravan, and world lists expire after their configured time. Cache type mismatches are misses, and unused hit ratios stay finite.
- **Locale-Independent API:** Decimal queries, numeric filters, texture vector strings and JSON property names no longer depend on the host's language. Numeric queries reject non-finite values and overflow. Parsed request parameters no longer erase list responses by being reapplied as DTO filters.
- **Routing and Discovery:** HTTP attributes register once, brace/colon path parameters match correctly, and the documentation export and extension-documentation routes are registered. Extension discovery and documentation share one registry; documentation resolves the actual extension ID independently of its display name. Normal startup no longer warns about a repeated discovery or controllers that declare no routes.
- **Growing Zone Lookup:** The GET endpoint reads `zone_id` separately from `map_id`; missing maps and growing zones return 404 instead of 500 or an empty success.
- **Documentation Corrections:** Shared GET/POST paths retain both entries in English/Russian reference pages and the compact index. Validation rejects duplicate YAML keys and checks each method/path pair. Fixed extension examples, broken links, stale documentation paths, spelling and deprecated emoji imports.
- **Screenshots on RimWorld 1.7:** Unavailable rendering returns 503 / `capture_unavailable` instead of a successful black image. Captures wait for camera updates and a completed frame; `hide_ui` omits all OnGUI drawing while retaining map lighting and fog. Concurrent captures return 409, render resources are restored on failure, and native capture honors `hide_ui`, validates file names/position fields and handles an omitted body. English/Russian examples now match the actual request and data URI response. Native success still confirms scheduling rather than completed disk writing.
- **Confirmed Saves Without Rendered UI:** `wait_for_write` saves no longer wait for the progress window to render before writing. The save remains a synchronous game-thread long event; non-waiting save behavior is retained.
- **Query Parameters on RimWorld 1.7:** Query values are now URL-decoded on 1.7 as they are on 1.5/1.6. The Watson transport passed them on still percent-encoded, so a value with a space or other escaped character, such as `?filter=Live%3A%20host`, did not match. *(by @romangr)*
- **Save Endpoint Docs:** The `POST /api/v1/game/save` example now sends `file_name` in the JSON body; the endpoint never read a `name` query parameter. *(by @romangr)*

## v1.12.0 - 2026-11-04

### Added
- **RimWorld 1.7 Support:** Added the `Release-1.7` build configuration (`net10.0`, `Krafs.Rimworld.Ref` 1.7, Harmony 3) with output to `1.7/Assemblies/`, declared `1.7` in `supportedVersions`, and added 1.7 to the release workflow. 1.7 reuses the 1.6 code paths. *(by @Ilya)*

### Changed
- **HTTP Server on RimWorld 1.7:** RIMAPI now runs on the [Watson](https://github.com/dotnet/WatsonWebserver) web server on 1.7. On .NET 10 `HttpListener` is backed by HTTP.sys on Windows and failed to start with "Access denied" without a URL reservation; Watson uses its own `TcpListener` transport and needs no extra setup. 1.5/1.6 keep `HttpListener`. *(by @Ilya)*
- **SSE Writes:** Server-sent events are now written asynchronously per client, so a slow client no longer blocks the game's main thread. *(by @Ilya)*
- **POST Request Length on 1.7:** POST requests without `Content-Length` are accepted by the transport on RimWorld 1.7; endpoints still validate their required bodies. Chunked request bodies are supported. RimWorld 1.5/1.6 still return `411 Length Required` for POST requests without `Content-Length`. *(by @Ilya)*

### Breaking
- **Extension HTTP Context:** On **all supported RimWorld versions**, controllers, routers and `IExtensionRouter` handlers now receive `RIMAPI.Http.RimApiContext` instead of `System.Net.HttpListenerContext`. Extension mods must be rebuilt against RIMAPI 1.12.0: add `using RIMAPI.Http;`, replace handler parameter types with `RimApiContext`, and replace `Request.InputStream` reads with `await Request.ReadBodyBytesAsync()` (or `Request.ReadBodyAsync<T>()` for JSON). Use `Response.SendAsync(byte[])` for a complete raw response instead of `Response.OutputStream`; RIMAPI's response helpers remain available. See the [extension migration guide](docs/developer_guide/creating_extensions.md#migrating-to-rimapi-1120). HTTP API clients keep using the same endpoints. *(by @Ilya)*

### Fixed
- **Date Change SSE Payload:** The `date_changed` event sends an integer map tile ID instead of serializing RimWorld 1.6/1.7's `PlanetTile` world graph, avoiding recursive serialization while an SSE client is connected. *(by @Ilya)*
- **Equip Weapon Job:** `POST /api/v1/jobs/make/equip` failed for weapons on RimWorld 1.7 with "Failed to determine equip job", because 1.7's `ApparelUtility.HasPartsToWear` now dereferences `def.apparel` unconditionally. Apparel is now worn and other equipment equipped. *(by @Ilya)*
- **Harmony 3 Compatibility:** Switched to `Harmony.PatchAll(Assembly)` since the parameterless overload is obsolete in Harmony 3. *(by @Ilya)*

## v1.11.0 - 2026-11-02

### Added
- **Colonist Mood Details:** Detailed colonist responses (`GET /api/v1/colonists/detailed`, `/api/v1/colonist/detailed` and their `v2` variants) include a `mood_details` field with current and target mood levels and a per-thought breakdown: `def_name`, localized label and description, game-calculated `mood_offset`, `stack_count`, `stage_index`, `kind` (memory/situational) and `stacked_effect_multiplier`. *(by @Yuri)*
- **Queued Pawn Jobs:** `POST /api/v1/pawn/job` accepts an optional `queue` flag that adds the job to the end of the pawn's queue instead of interrupting the current job. *(by @Yuri)*

### Changed
- **Validation Errors Return 400:** Several endpoints now answer `400` with `Request validation failed: …` for a missing or invalid body instead of a `500` `NullReferenceException`: `POST /api/v1/colonist/time-assignment`, `/order/designate/area`, `/map/repair/positions`, `/builder/copy`, `/item/change/image`, `/dev/stuff/color`, `/game/select-area`, `/game/send/letter`, `/game/save` and `/game/load`. Added `ApiResult.ValidationFail(reason)` for this. *(by @Ilya)*
- **Stockpile Default Priority:** `POST /api/v1/map/zone/stockpile` without `priority` now creates a `Normal` stockpile instead of an `Unstored` one. `priority` is the raw `StoragePriority` value (0–5), as in `/map/zone/stockpile/update`. *(by @Ilya)*
- **Select Area:** `POST /api/v1/game/select-area` now actually selects every selectable thing inside the rectangle, as documented. *(by @Ilya)*
- **Incident Chance Query Parameter:** `GET /api/v1/incident/chance` accepts `?incident_def_name=`, since most clients do not send GET bodies. It returns 400 when the name is missing and 404 for an unknown incident. *(by @Ilya)*

### Fixed
- **Missing Input Crashes:** `colonist/time-assignment` also validates `hour` (0–23) and pawns without a timetable; `item/change/image` no longer rethrows after building its error result; an unknown stuff def in `dev/stuff/color` returns 404. *(by @Ilya)*
- **Letters:** `POST /api/v1/game/send/letter` no longer fails with `Value cannot be null (Parameter 's')` when `map_id` is given without `look_target_thing_id`, and a long label now truncates the label instead of the message. *(by @Ilya)*
- **Select Area Logging:** `game/select-area` passed a `CellRect` to `Selector.Select`, which only logged "neither a Thing, Zone, or Plan". *(by @Ilya)*
- **Restore Body Parts:** `POST /api/v1/pawn/edit/health` with `restore_body_parts` called `RestorePart(null)`, which only logged "Tried to restore null body part."; missing parts are now restored. *(by @Ilya)*
- **Stockpile Blocked Cells:** `POST /api/v1/map/zone/stockpile` skips cells with rock, walls and other zone-incompatible things, existing zones and fog, like the vanilla designator, and reports skipped cells in the message. *(by @Ilya)*
- **Stockpile Priority:** Stockpiles created without a priority stored nothing, because the default `0` is `StoragePriority.Unstored`; values were also clamped to -1..2. *(by @Ilya)*
- **Dialog Option Event:** The SSE `dialog_option_selected` event reported `text: "Unknown"` and `window_type: "ImmediateWindow"`. The text is now read before the option activates and the window comes from `DiaOption.dialog`. *(by @Ilya)*
- **Cache at the Main Menu:** Cached endpoints such as `GET /api/v1/version` answered "Cache error" at the main menu because `Find.TickManager` throws without a loaded game. *(by @Ilya)*
- **Bruno Collection:** Fixed the unterminated URL in `Game/Mod Preview.yml`, pointed camera stream requests to `/api/v1/camera/stream/*`, added missing request bodies and query parameters, and corrected the builder copy/paste/blueprint bodies. *(by @Ilya)*

## v1.10.0

### Added
- **New Endpoints (Pawn Social):** Added `PawnSocialController` with a full suite of social endpoints: `GET /api/v1/game/defs/interactions`, `GET /api/v1/pawns/interactions`, `GET /api/v1/pawns/interactions/log`, `GET /api/v1/pawns/opinions`, `GET /api/v1/pawns/relations`, `POST /api/v1/pawns/interactions/force`, `POST /api/v1/pawns/relations/add`, and `DELETE /api/v1/pawns/relations/remove`. *(by @Ilya)*
- **New Endpoints (Learning / Tutorial):** Added `LearningController` exposing the in-game learning helper: `GET /api/v1/client/learning/defs`, `GET /api/v1/client/learning/all`, `GET /api/v1/client/learning/active`, `GET /api/v1/client/learning/concept`, and `POST /api/v1/client/learning/mark-learned`. *(by @Ilya)*
- **New Endpoints (Camera):** Added `POST /api/v1/camera/screenshot` for async base64-encoded screenshot capture with dynamic resizing, `POST /api/v1/camera/screenshot/native` to save a high-quality screenshot directly to disk, and `POST /api/v1/camera/follow/pawn` to jump the camera to a pawn by ID. *(by @Ilya, @jkbennitt)*
- **New Endpoints (UI):** Added `GET /api/v1/ui/alerts` to retrieve all active right-hand screen alerts, `GET /api/v1/ui/windows` to list open windows and their force-pause state, and `POST /api/v1/ui/window/close` to programmatically dismiss windows by type name. *(by @Ilya, @jkbennitt)*
- **New Endpoints (Mod Management):** Added `GET /api/v1/mods/list`, `GET /api/v1/mods/info`, and `GET /api/v1/mods/preview` to query active mod metadata and retrieve mod preview images as base64. *(by @Ilya)*
- **New Endpoint (Things):** Added `POST /api/v1/things/set-forbidden` to set the forbidden status on one or more things by ID or position. *(by @jkbennitt)*
- **New Endpoint (Builder):** Added `POST /api/v1/builder/check-zone` to validate whether a zone can be placed at a given set of coordinates before committing to creation. *(by @Yuri)*
- **New SSE Event:** Added `dialog_option_selected` event via `WindowsHook`, published whenever a player selects an option in a `Dialog_NodeTree` dialog, including the option label and dialog context. *(by @jkbennitt)*
- **Core — GameThreadDispatcher:** Added a reusable `GameThreadDispatcher` utility for safely marshalling coroutine-based work onto the main Unity thread from async HTTP handlers, replacing scattered ad-hoc threading boilerplate. *(by @Ilya)*
- **Settings Window:** Added git commit hash display to the mod settings window for easier build identification. *(by @Ilya)*

### Changed
- **DDD Architecture Refactor:** Controllers are now organized into domain-scoped folders (`Client/`, `Colony/`, `Pawns/`, `System/`, `World/`, `AI/`) aligning the file structure with the domain map in CLAUDE.md. *(by @Ilya)*
- **Removed Threading Boilerplate:** Deleted redundant `GameThreadUtility` class; all callers migrated to the new `GameThreadDispatcher`. *(by @Ilya)*
- **Documentation:** Restructured API reference into domain-based pages (`game.md`, `pawns.md`, `map.md`, `things.md`, `ui.md`, `system.md`) and added a compact LLM-oriented reference (`llms-compact.md`). *(by @Ilya)*
- **Developer Tooling (Bruno):** Expanded the Bruno API collection with request configs for all new endpoints (social interactions, learning, camera, alerts, mod management, set-forbidden, check-zone). *(by @Ilya, @Yuri)*
- **Developer Tooling (IDE):** Added `.editorconfig` and VS Code workspace settings (`settings.json`, `tasks.json`, `launch.json`) to enforce code standards across the project. *(by @Ilya)*

### Fixed
- **Growing Zone Clarity:** Growing zone creation now returns a specific error message explaining why it failed (cells already occupied by another zone vs. out-of-bounds) instead of a silent null result. Also accepts plant labels (e.g. `"rice"`) in addition to defNames (e.g. `"Plant_Rice"`). *(by @jkbennitt)*
- **Camera Follow Map Scope:** Fixed `POST /api/v1/camera/follow/pawn` to restrict its pawn search to the current map only, preventing erroneous matches against pawns on the world map or other maps. *(by @Ilya)*

## v1.9.0

### Added
- **New Endpoints (Game Lifecycle):** Added `POST /api/v1/game/main-menu` and `POST /api/v1/game/quit` to control the game session, including cross-thread safety. *(by @Ilya)*
- **New Endpoints (Bills & Production):** Added a new `BillController` providing full CRUD operations for managing work table bills, querying available recipes, and fetching active work tables. *(by @Yuri)*
- **New Endpoints (Pawn & Medical):** Added `POST /api/v1/pawn/job`, `POST /api/v1/pawn/medical/tend`, and `POST /api/v1/pawn/medical/bed-rest` for advanced pawn control and job assignment. *(by @jkbennitt)*
- **New Endpoints (Map & Buildings):** Added `POST /api/v1/map/building/power` to toggle power on flickable buildings, and `POST /api/v1/map/zone/growing` to designate plant zones. *(by @jkbennitt)*
- **New Endpoints (Stockpiles):** Added full CRUD operations and advanced filtering for Stockpile zone management. *(by @Yuri)*
- **New Endpoint (Research):** Added `POST /api/v1/research/target` to set the active research project programmatically. *(by @jkbennitt)*
- **New Endpoint (Discovery):** Added `GET /api/v1/dev/endpoints` to programmatically list all registered API routes and their metadata. *(by @Ilya)*
- **API Enhancements:** Added `JobDefs` to the `/def/all` endpoint and introduced global query filtering for endpoint result data. *(by @Ilya)*
- **Developer Tooling (Bruno):** Introduced a comprehensive Bruno API testing collection, complete with generator scripts, environments, and CRUD test suites. *(by @Yuri)*
- **Expanded API Conventions:** Vastly expanded `api_conventions.md` to document response envelopes, HTTP status logic, `snake_case` rules, coordinate systems, and thread-safety models. *(by @jkbennitt, @Ilya)*
- **Documentation Automation:** Created a Python `bump_version.py` script and Jinja macros to automatically sync versions and calculate endpoint counts across the project's markdown and YAML files. Add Russian translation to API endpoints. *(by @Ilya)*
- **Documentation Translation:** Add Russian translation to API endpoints. *(by @Ilya)*

### Changed
- **Thread-Safe Save/Load:** Refactored `GameSave` and `GameLoad` endpoints to safely queue operations on the main Unity thread. Added support for Permadeath filename constraints and a bypass for mod-mismatch dialogs. *(by @Ilya)*
- **Growing Zone Coordinates:** The growing zone creation endpoint now accepts Rect coordinates (`PointA`/`PointB`) instead of individual cell lists to match standard designation patterns. *(by @jkbennitt)*
- **Dynamic Versioning:** `RIMAPI_Settings.cs` now pulls the mod version dynamically from `About.xml` via `LoadedModManager`, eliminating hardcoded version strings in C#. *(by @Ilya)*
- **Metadata:** Added Harmony to the mod dependencies list and updated the documentation URL in `About.xml`. *(by @Ilya)*
- **Codebase Formatting:** Refactored project files to default to 4-space tabs for consistency. *(by @Ilya)*

### Fixed
- **Bulk Work Priorities NRE:** Fixed a `NullReferenceException` and 500 Internal Server Error when processing unmapped JSON keys or empty payloads in the colonist priorities endpoint. *(by @Ilya)*
- **Growing Zone 500 Error:** Fixed a crash that occurred when attempting to create a growing zone where all designated cells were already occupied by existing zones. *(by @jkbennitt)*
- **Pawn Edit Routing & Logic:** Fixed a 404 routing error for `/api/v1/pawn/edit/basic` in compiled release builds, and resolved a bug where partial name updates were ignored. *(by @Ilya)*
- **Empty POST Body Crashes:** Fixed core routing logic so missing payloads or `Content-Length` headers safely initialize an empty DTO instead of throwing a generic `NullReferenceException`. *(by @Ilya)*

## v1.8.2

### Documentation Infrastructure (Refactor)

- Migrated from a single API YAML file to a modular, folder-based structure.
- Multi-Language Support — Added dedicated localization folders (ja/, ru/) with fallback logic to ensure translated pages remain functional even if specific endpoints aren't yet translated.
- Automated Validation — Introduced a Python-based sanity checker (mkdocs_check_api.py) that cross-references C# [Route] attributes against YAML documentation to prevent "documentation drift".
- Auto-Fixer Tools — Added a synchronization script (mkdocs_fix_yaml_methods.py) that automatically updates YAML HTTP methods to match the C# source of truth.
- Visual Enhancements — Implemented a tagging system (e.g., UI, Map, Pawn) with custom CSS badges to help users filter endpoints by category.

### Developer Workflow & CI/CD

- GitHub Actions Integration — Integrated the formatting, fixing, and validation scripts into the deployment pipeline to guarantee documentation accuracy on every push to master.
- Improved Repository Hygiene — Optimized .gitignore to prevent Python bytecode (.pyc) and C# build artifacts from bloating the repository.

### Bug Fixes & API Refinement

- Unique Endpoint Routing — Refactored ImageController to use unique paths for GET and POST actions (e.g., /api/v1/item/change/image), resolving documentation collisions and improving REST clarity.

## v1.8.1

### New Features & Enhancements
- **Add Mod Configuration endpoint** - `[POST] /api/v1/mods/configure` allows programmatic updating of the active mod list, enforcing exact load order, and optionally restarting the game to apply changes.
- **Add server IP property to settings**

### Bug Fixes
- **Fix SSE Heartbeat Crash** - Resolved a `NullReferenceException` in `SseService` that caused console spam when Server-Sent Event heartbeats attempted to access the game tick manager while the player was on the main menu.
- **Removed Harmony library from mod pack**

## v1.8.0

### New Features & Enhancements
- **Add fog grid retrieve test & visualize** - New functionality for fog grid testing and visualization
- **Update SSE debugger** - Enhanced Server-Sent Events debugging capabilities
- **Update CacheStatistics with more details** - Improved cache monitoring and statistics
- **Add new caravan path endpoint** - `/api/v1/world/caravan/path`
- **Add new item endpoints**:
  - `/api/v1/item/recipes`
  - `/api/v1/item/sources`
- **Add new trade endpoints** - `/api/v1/traders/defs`
- **Add new incident endpoints**:
  - `/api/v1/incidents/top`
  - `/api/v1/incident/chance`
- **Add new map endpoints**:
  - `/api/v1/map/ore`
  - `/api/v1/map/fog-grid`
- **Add GetFactionIcon endpoint** - New endpoint for retrieving faction icons
- **Update GetResearchProgress** - Now shows "none" instead of error when no research is in progress
- **Add new hooks**:
  - `MapEventsHook`
  - `FogGridHook`

### API Changes & Refactoring
- **Move cache endpoints from GameController** - Added new `ServerCacheController` for better organization
- **Refactor mod settings** - Improved settings management structure
- **Change POST endpoint for run-in-background**:
  - OLD: `[POST] /api/v1/game/settings/run-in-background`
  - NEW: `[POST] /api/v1/game/settings/toggle/run-in-background`
- **Update caching in GameController** - Improved cache management
- **Refactor models directory** - Better code organization
- **Update PawnController caching** - Fixed caching issues in pawn controller
- **Fix ColonistService** - Resolved issues with colonist service functionality
- **Update services and helpers** - General improvements and maintenance

### Bug Fixes
- **Fix caching** - Resolved various caching issues

## v1.7.0

Fix #40 issue by sypher01: patch On_Gui to handle server requests caused unclickable interface

Update mod settings window

### New Endpoints

**GlobalMapController API:**

- `GET Add /api/v1/world/grid`
- `GET Add /api/v1/world/player/settlements`
- `GET Add /api/v1/world/tile/coordinates`
- `GET Add /api/v1/world/grid/area`
- `GET Add /api/v1/world/tile/details`

**GameController API:**

- `GET Add /api/v1/game/settings/run-in-background`
- `POST Add /api/v1/game/settings/run-in-background`

## v1.6.1

Fix SSE in browsers: remove duplicate header "Allow-Origin" for SSE service

### Add Game State hooks

- game_loaded
- new_game_created
- exit_to_menu
- game_saved
- settings_changed

Small fixes

## v1.6.0

### New Features

- Added **Builder API** for copy/paste operations and blueprint placement
- Added **Lord management API** for creating lords
- Added **Order API** for area designation
- Added **Overlay API** for in-game announcements
- Added **Window API** for message and dialog windows
- Added **Pawn Info API** for retrieving pawn details and inventory
- Added **Pawn Spawn API** for spawning new pawns
- Enhanced **Pawn Edit API** with granular endpoints for different pawn attributes
- Expanded **Map API** with destruction, repair, and drop pod functionality
- Enhanced **Faction API** with goodwill management

### New Endpoints

**Builder API:**

- `POST /api/v1/builder/copy` - Copy area
- `POST /api/v1/builder/paste` - Paste area
- `POST /api/v1/builder/blueprint` - Place blueprints

**Faction API:**

- `POST /api/v1/faction/goodwill` - Set faction goodwill

**Lord API:**

- `POST /api/v1/lords/create` - Create lord

**Map API:**

- `POST /api/v1/map/destroy/corpses` - Destroy corpses
- `POST /api/v1/map/destroy/forbidden` - Destroy forbidden items
- `POST /api/v1/map/destroy/rect` - Destroy things in rectangle
- `POST /api/v1/map/repair/positions` - Repair at positions
- `POST /api/v1/map/repair/rect` - Repair in rectangle
- `POST /api/v1/map/droppod` - Spawn drop pod

**Order API:**

- `POST /api/v1/order/designate/area` - Designate area

**Overlay API:**

- `POST /api/v1/ui/announce` - Show announcement

**Pawn Edit API (Enhanced):**

- `POST /api/v1/pawn/edit/basic` - Edit basic pawn info
- `POST /api/v1/pawn/edit/health` - Edit pawn health
- `POST /api/v1/pawn/edit/needs` - Edit pawn needs
- `POST /api/v1/pawn/edit/skills` - Edit pawn skills
- `POST /api/v1/pawn/edit/traits` - Edit pawn traits
- `POST /api/v1/pawn/edit/inventory` - Edit pawn inventory
- `POST /api/v1/pawn/edit/apparel` - Edit pawn apparel
- `POST /api/v1/pawn/edit/status` - Edit pawn status
- `POST /api/v1/pawn/edit/position` - Edit pawn position
- `POST /api/v1/pawn/edit/faction` - Edit pawn faction

**Pawn Info API:**

- `GET /api/v1/pawns/map` - Get pawns on map
- `GET /api/v1/pawns/details` - Get pawn details
- `GET /api/v1/pawns/inventory` - Get pawn inventory

**Pawn Spawn API:**

- `POST /api/v1/pawn/spawn` - Spawn pawn

**Window API:**

- `POST /api/v1/ui/message` - Show message
- `POST /api/v1/ui/dialog` - Show dialog

## v1.5.0

Implement API server launch at game menu screen (previously launched when game map loaded).

Fix GetColonist, GetColonistDetailed output when colonist with Id not found to display error.

Add new endpoints:

[POST] /api/v1/item/spawn
[POST] /api/v1/game/save
[POST] /api/v1/game/load
[POST] /api/v1/game/start/devquick
[POST] /api/v1/game/start
[GET] /api/v1/game/settings

Update README.

## v1.4.1

Fix UI blinking during texture make readable

## v1.4.0

Author: IlyaChichkov

Add new endpoints:

[POST] /api/v1/game/speed
[POST] /api/v1/game/select-area
[GET] /api/v1/map/things-at

Author: braasdas

This patch implements high-performance endpoints and data optimizations required for a real-time "Live Optical View" web interface. The primary goals were reducing network bandwidth (via RLE compression) and minimizing game thread impact (via caching).

1. NEW API ENDPOINTS
--------------------
[GET] /api/v1/map/terrain
- Purpose: Fetches the entire map's terrain and floor grid.
- Optimization: Uses custom Run-Length Encoding (RLE) to compress the grid data. This reduces payload size by ~90% for typical maps, making full map transmission viable over the network.

[GET] /api/v1/colonists/positions
- Purpose: A lightweight endpoint returning only Pawn ID, MapID, X, and Z coordinates.
- Optimization: Designed for high-frequency polling (e.g., 10-60Hz). Implements 0.1s server-side caching to prevent flooding the main game thread.

[GET] /api/v1/terrain/image
- Purpose: Fetches the texture/icon for specific terrain or floor defs (e.g., "SandstoneTile", "CarpetRed").
- Why: Required for the client to reconstruct the map visually.

[GET] /api/v1/map/plants
- Purpose: Fast retrieval of all vegetation (trees, crops). separated from general "things" to allow different polling rates.

[GET] /api/v1/map/things/radius
- Purpose: Efficiently queries items/buildings only within a specific circle. Useful for culling or "fog of war" logic.

2. LOGIC & HELPER IMPROVEMENTS
------------------------------
TextureHelper.cs (Major Fixes)
- Problem: Many buildings (Walls, Vents, Coolers) do not have a standard `uiIcon`.
- Fix: Added deep lookup logic to check `graphicData`, `graphic.MatSingle`, and `graphic.MatSouth`. This ensures almost all buildings now return a valid base64 image.
- Added fallback case-insensitive search for DefNames to handle minor typo/mod inconsistencies.

MapHelper.cs
- Added the RLE compression logic for the Terrain/Floor grids.
- Separated "Natural Terrain" (soil, stone) from "Constructed Floors" (wood, tile) into two distinct layers for better rendering control.

ResourcesHelper.cs
- Updated `BuildingDto` and `ItemsDto` to include `Rotation` and `Size` (x, z).
- Why: Critical for the client to correctly orient non-square objects (e.g., Beds, Tables) which were previously rendering as 1x1 squares or unrotated images.

3. NEW DATA MODELS
------------------
- MapTerrainDto: Handles the compressed grid arrays and palette lookups.
- PawnPositionDto: Minimalist structure for the fast position endpoint.

These changes are largely additive and designed to run alongside existing logic without breaking current endpoints. The modifications to `TextureHelper` are strictly improvements to robustness and should benefit the entire API.

## v1.3.0

Add examples and description for endpoints in documentation

Insert them into auto-generated api.md using macros from api.yml

Add option to use json body for endpoints that accept parameters:
- /api/v1/dev/console
- /api/v1/colonist/time-assignment

Add new endpoints:
[GET]

- /api/v1/world/caravans
- /api/v1/world/settlements
- /api/v1/world/caravans
- /api/v1/world/tile

[POST]
- /api/v1/pawn/edit

Fixes:
- TraitDefDto empty label, description
- /api/v1/colonist/body/image returned GetColonistInventory
- change "throw new Exception" to "return ApiResult.Fail"
- /api/v1/dev/console didn't have message parameter

## v1.2.2

Fix GetItemImageByName

## v1.2.1

Remove /api/v1/pawn/portrait/image endpoint duplicate
Fix screen blinking when get rendered texture

## v1.2.0

### Add endpoint:
[GET]
- /api/v1/def/all
[POST]
- /api/v1/game/send/letter

### Change endpoint path:
- /api/v1/building/info -> /api/v1/map/building/info
- /api/v1/change/weather -> /api/v1/map/weather/change

## v1.1.0

### Add endpoint:
[GET]
- /api/v1/faction/player
- /api/v1/faction/
- /api/v1/faction/def
- /api/v1/faction/relations-with
- /api/v1/faction/relations
[POST]
- /api/v1/faction/change/goodwill
- /api/v1/change/weather

### Add caching service

Test performance of GET /colonists/detailed endpoint no/with caching, results:

- Speed acceleration of 16-21%
- Improved stability (0 vs 9 failures)
- Reduction of peak delays by 72%

### Fix: Add endpoints from v0.5.6
- /api/v1/resources/storages/summary
- /api/v1/select
- /api/v1/trait-def
- /api/v1/time-assignments
- /api/v1/colonist/time-assignment
- /api/v1/outfits
- /api/v1/work-list
- /api/v1/colonist/work-priority
- /api/v1/colonists/work-priority
- /api/v1/jobs/make/equip

Thanks to @braasdas and his [RatLab](https://github.com/braasdas/ratlab-mod-github) mod

## v1.0.0

Complete architectural rewrite to use dependency injection (DI) container system

Updates:
- Added automatic service discovery and lifetime management (singleton/transient)
- Introduced constructor injection for all service dependencies
- Added automatic extension discovery via reflection scanning
- Implemented attribute-based routing with automatic controller registration
- Added support auto-routed controllers
- Created documentation service with auto-generated API documentation

## v0.5.6

Fix /api/v1/resources/stored

## v0.5.5

Add endpoint:
[GET]
- /api/v1/materials-atlas
[POST]
- /api/v1/dev/console
- /api/v1/materials-atlas/clear
- /api/v1/stuff/color
- /api/v1/item/image

Minor fixes

## v0.5.4

Add SSE broadcast:
- message_received
- letter_received
- make_recipe_product
- unfinished_destroyed
- date_changed

Updated SSE broadcast:
- colonist_ate

Add endpoint:
- /api/v1/map/rooms
- /api/v1/time-assignments
- /api/v1/colonist/time-assignment
- /api/v1/outfits

SSE service refactoring & fixes
Update debug logging class
Fix loggingLevel config value wasn't save in Scribe_Values 
Add example script for colony food analysis 

## v0.5.3

Add endpoint:
- /api/v1/jobs/make/equip
- /api/v1/pawn/portrait/image
- /api/v1/colonist/work-priority
- /api/v1/colonists/work-priority
- /api/v1/work-list

Optimize resources Dto
Update BaseController CORS header handling

## v0.5.2
Add endpoint:
- /api/v1/resources/stored

Update resources Dto

## v0.5.1
Update skills Dto

## v0.5.0

Add more endpoints
[POST]
- /api/v1/deselect
- /api/v1/deselect
- /api/v1/deselect
- /api/v1/select
- /api/v1/open-tab

[GET]
- /api/v1/map/zones
- /api/v1/map/buildings
- /api/v1/building/info

Update headiffs data in 
- /api/v1/colonists/detailed
- /api/v1/colonist/detailed

Add SSE endpoint:
- 'colonist_ate'

Add SSE client for testing

## v0.4.4

Add camera stream (default: localhost:5001)
Add camera stream endpoints to start, stop, setup, get status

## v0.4.3

Add quests and incidents endpoints
Add pawn opinion about pawn endpoint
Update colonist detailed data

Steam version updated

## v0.4.0

Update research endpoints
Improved dashboard example: https://github.com/IlyaChichkov/rimapi-dashboard

## v0.3.0

Update mod settings

## v0.2.0

Update README, Licence, Github CI/CD
Fix exception handling

## v0.1.0

Add basic endpoints
Add docs
