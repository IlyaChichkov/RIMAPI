# API Conventions

To ensure a consistent and standard RESTful experience, RIMAPI enforces the following rules globally across all endpoints.

## Response Envelope

All responses are wrapped in a standardized envelope. The structure depends on whether the endpoint returns data:

**With data** (`ApiResult<T>`):
```json
{
  "success": true,
  "data": { ... },
  "errors": [],
  "warnings": [],
  "timestamp": "2026-03-21T23:26:03.876Z"
}
```

**Without data** (`ApiResult`):
```json
{
  "success": true,
  "errors": [],
  "warnings": [],
  "timestamp": "2026-03-21T23:26:03.876Z"
}
```

**Partial success** (some operations succeeded, some failed):
```json
{
  "success": true,
  "errors": [],
  "warnings": ["Pawn 42 could not accept job"],
  "timestamp": "2026-03-21T23:26:03.876Z"
}
```

Always check the `success` field. The `data` field is only present on endpoints that return data and is omitted (not `null`) when `NullValueHandling.Ignore` applies.

### HTTP Status Codes

Failures include an additive `error_code` field. Existing `success`, `errors`, `warnings` and `timestamp` fields remain available; successful responses omit `error_code`. HTTP status is explicit metadata, not inferred from message text.

```json
{
  "success": false,
  "error_code": "not_found",
  "errors": ["Pawn 42 does not exist"],
  "warnings": [],
  "timestamp": "2026-12-08T09:00:00Z"
}
```

| Status | Error code | How to return it |
|--------|------------|------------------|
| 200 | omitted | `Ok(...)` or `Partial(...)` |
| 400 | `validation_error` | `ValidationFail(reason)`, missing/invalid query parameters, malformed JSON |
| 401 | `unauthorized` | `Fail(reason, HttpStatusCode.Unauthorized)` |
| 403 | `forbidden` | `Fail(reason, HttpStatusCode.Forbidden)` |
| 404 | `not_found` | `NotFound(reason)` or an unknown route |
| 409 | `conflict` | `Fail(reason, HttpStatusCode.Conflict)` |
| 500 | `internal_error` | `Fail(reason)` or an unexpected exception |
| 501 | `not_implemented` | `Unimplemented()` |

Both `ApiResult` and `ApiResult<T>` expose a `[JsonIgnore] StatusCode` property. `ResponseBuilder.SendError(response, statusCode, message)` honors the supplied status. Advanced callers can use `Fail(reason, statusCode, "custom_error_code")`; clients should tolerate unknown codes and retain the human-readable `errors` list for display.

A thrown action whose message contains `not found`, `validation` or `unauthorized` still returns 500. A validation failure whose message contains `not found` returns 400. Text and localization never change the HTTP status.

### Migrating error responses for RIMAPI 2.0

The HTTP API remains under `/api/v1`. Clients can continue checking `success`, and may additionally branch on `error_code` rather than parsing `errors` strings. Services and extensions must replace `Fail("...not found...")` with `NotFound(...)` when they mean a missing resource; the original one-argument `Fail` method is retained and now always means an internal error. Validation uses `ValidationFail`, and other statuses must be provided explicitly.

## Browser Origins (CORS)

`allowedOrigins` is persisted in mod settings and applies after a server restart. `*` retains the existing unrestricted browser policy; an empty value permits no browser origins; otherwise provide comma-separated HTTP(S) origins such as `http://localhost:3000, https://dashboard.example`. Origins are normalized by scheme, host and port and cannot include credentials, a path, query or fragment.

Both OPTIONS preflight and actual requests enforce the same allowlist. Disallowed origins return 403 before the handler executes and receive no CORS grant. Allowed origins are echoed with credentials support; responses include `Vary: Origin`. Non-browser clients without `Origin` remain supported. CORS is not an authentication mechanism.

## Request Bodies

Numeric query parameters use a decimal dot regardless of the host's language
settings (for example, `radius=1.5`). Non-finite values such as `NaN` and
`Infinity`, numeric overflow and thousands separators are rejected with HTTP 400.
Parameters consumed by `RequestParser` select the requested data; they are not
reapplied as generic filters on the returned DTOs.

RIMAPI uses Watson on RimWorld 1.7. Requests with `Content-Length` and chunked request bodies are supported. Query-only POST endpoints can receive an empty body; endpoints with JSON input still validate their required fields.

For JSON requests, set `Content-Type: application/json`. Most HTTP clients set `Content-Length` automatically. For example:

```bash
curl -X POST -H "Content-Type: application/json" \
  -d '{"file_name":"Baseline","wait_for_write":true}' \
  http://localhost:8765/api/v1/game/save
```

The `411 Length Required` behavior of the old HttpListener transport applies only to legacy RimWorld 1.5/1.6 builds of RIMAPI 1.12.0 and earlier.

## Waiting for game transitions

`POST /api/v1/game/load`, `/api/v1/game/start`, and `/api/v1/game/start/devquick`
accept optional JSON `wait_for_completion` (default `false`). Add it to the
existing load/start body; devquick accepts `{"wait_for_completion":true}` or
an empty body. Without the flag, successful responses retain their existing
scheduling acknowledgment and omit `data`.

With `true`, HTTP 200 / `success: true` includes `data` shaped like
`GET /api/v1/game/state`: `game_tick`, `program_state`, `map_count`, `is_paused`,
and the other state fields. It describes the requested game after successful
initialization and all pending long events, including pause-on-load
finalization. A previous `Playing` session does not satisfy the wait. Start
requires a generated map; load also supports a valid mapless/caravan game.

The wait lasts at most **300 seconds**. HTTP **504** / `operation_timeout`
means completion could not be established in time; it does not cancel the
operation. Do not blindly repeat start/load after a timeout. Version/mod
mismatch dialogs retain their normal behavior and may need user input. Loading
errors produce failed responses; a missing save returns 404 before waiting.

Another API start/load returns HTTP 409 / `conflict` while a completion request
is pending, including calls without the wait flag. Read-only requests and SSE
remain available. Await dependent transitions sequentially. An HTTP client
timeout does not cancel an in-progress wait or the game operation.

For `game/save`, use its existing `wait_for_write` contract instead: a confirmed
save returns `path`, `bytes`, and `tick`; the maximum wait is 120 seconds.
Paths returned by either the API or screenshots belong to the game's host.

## JSON Naming Standard (`snake_case`)

All JSON request bodies and response payloads use **`snake_case`**. This is enforced by `SnakeCaseContractResolver` which converts C# `PascalCase` property names at the API boundary.

**How conversion works:**

| C# Property | JSON Key |
|-------------|----------|
| `MapId` | `map_id` |
| `PlantDef` | `plant_def` |
| `PointA` | `point_a` |
| `IsDrafted` | `is_drafted` |
| `X`, `Y`, `Z` | `x`, `y`, `z` (single-letter properties stay lowercase) |

**Example request:**

```json
{
  "map_id": 0,
  "plant_def": "Plant_Potato",
  "point_a": {"x": 115, "y": 0, "z": 130},
  "point_b": {"x": 120, "y": 0, "z": 135}
}
```

### `[JsonProperty]` Override

A small number of DTOs use explicit `[JsonProperty("name")]` attributes that **override** the snake_case resolver. In these cases, use the exact key specified in the attribute, not the snake_case conversion.

Currently, only `WorkPriorityRequestDto` uses this pattern:

```json
// POST /api/v1/colonist/work-priority
// Uses [JsonProperty("id")], [JsonProperty("work")], [JsonProperty("priority")]
{"id": 184, "work": "Growing", "priority": 1}
```

All other DTOs use the standard snake_case convention.

### `MissingMemberHandling.Ignore`

The deserializer ignores unknown JSON fields without raising errors. You can include extra fields in your request body and they will be silently discarded. This allows forward compatibility — clients can send fields that older RIMAPI versions don't recognize.

### `NullValueHandling.Ignore`

Null values are omitted from both serialization (responses) and deserialization (requests):

- **Responses**: Fields with `null` values are not included in the JSON output.
- **Requests**: If a DTO property has no matching JSON key and no default initializer, it remains at its C# default (`null` for reference types, `0` for integers, `false` for booleans).

This means **optional fields can simply be omitted** from the request body rather than set to `null`.

## Query Parameters

Some endpoints accept parameters via the URL query string instead of (or in addition to) the request body. Query parameters are **not** affected by the snake_case resolver — use the exact parameter name.

```bash
# Query parameters use their original names
GET /api/v1/colonist?id=184
GET /api/v1/map/weather?map_id=0
POST /api/v1/research/target?name=Electricity
POST /api/v1/map/building/power?buildingId=42&powerOn=true
```

Query parameter names are defined by the `RequestParser` methods in the controller. Check the endpoint documentation or controller source for the exact parameter names.

## ID Types

Pawn, building, zone, and map identifiers are **integers** in the RIMAPI system (corresponding to RimWorld's internal `thingIDNumber`).

```json
// Correct: integer ID
{"pawn_id": 184}

// Incorrect: string ID (will deserialize as 0)
{"pawn_id": "184"}
```

To discover valid IDs:

- **Pawn IDs**: `GET /api/v1/colonists` returns each colonist's `id` field
- **Building IDs**: `GET /api/v1/map/buildings?map_id=0` returns each building's `thing_id` field
- **Zone IDs**: `GET /api/v1/map/zones?map_id=0` returns each zone's `id` field
- **Map IDs**: `GET /api/v1/maps` returns each map's `id` field (usually `0` for the player's home map)

## RimWorld Definition Names

Many endpoints accept RimWorld `defName` strings (research projects, plants, jobs, work types, etc.). These are case-sensitive and must match RimWorld's internal naming.

```bash
# Correct defNames
Plant_Potato        # not "PlantPotato" or "potato"
Electricity         # research project defName
Growing             # work type defName
Goto                # job defName
```

To discover valid definition names:

- **Research projects**: `GET /api/v1/research/tree` lists all research `defName` values
- **Work types**: `GET /api/v1/colonists/work-list` lists all work type names
- **Job definitions**: `GET /api/v1/def/all` includes all registered `JobDef` entries
- **Plant definitions**: Check RimWorld's XML data or use trial and error with the growing zone endpoint (invalid plant defs return a descriptive error)

## Position Coordinates

RimWorld uses a 3D coordinate system, but the map is a 2D grid. The `Y` axis is always `0` for ground-level positions.

```json
{
  "position": {"x": 120, "y": 0, "z": 130}
}
```

For rectangular areas, use `point_a` and `point_b` to define opposite corners:

```json
{
  "point_a": {"x": 115, "y": 0, "z": 130},
  "point_b": {"x": 120, "y": 0, "z": 135}
}
```

The server normalizes the rectangle regardless of which corner is `point_a` vs `point_b`.

## Thread Safety

RIMAPI uses a producer-consumer queue to safely bridge the HTTP server thread and Unity's main game thread. HTTP requests arrive on a background thread, are enqueued, and processed on Unity's main thread during `Update()` (up to 10 requests per frame). This means:

- All game state mutations happen on the correct thread automatically
- Rapid consecutive requests are queued, not dropped
- Response times depend on game frame rate and queue depth
- The game must be running (not frozen on a dialog) for requests to be processed


## Stepping game time

For an agent's observe/action/advance loop, pause with `POST /api/v1/game/speed?speed=0`,
issue game commands, then `POST /api/v1/game/step` with `{"ticks":60}`. Await its response
before reading the next observation. A successful response confirms the exact tick interval
and that the game remains paused. Counts range from 1 to 60000 and must be JSON integers.

Stepping uses normal simulation ticks across frames, without setting the tick counter or
unpausing normal playback. Read endpoints remain available. Concurrent steps and
speed/save/start/load/menu/quit requests return 409 while the operation is active.
Blocking dialogs, long events, loss of player control and fast ecology prevent stepping.
External mods or UI actions can interrupt it; this API does not isolate a world from other writers.

Failures after acceptance include partial `data` (`start_tick`, `end_tick`, `ticks_advanced`,
`is_paused`). A 504 / `operation_timeout` stops further ticks after 120 seconds; inspect
partial progress before retrying. This differs from start/load timeouts, which only stop waiting.
Disconnecting the client does not cancel accepted ticks. A blocked game-thread tick cannot
be preempted; logged errors swallowed by the game are available through `/api/v1/dev/logs`.

After start/load completion, a screen fade can briefly prevent player control.
`/game/speed` then returns 409 without applying the change. Wait for control before
setting pause; check its result before stepping. A successful speed response confirms
the requested speed was applied. A forced-pause dialog can still block stepping.
