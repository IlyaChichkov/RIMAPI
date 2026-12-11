# RIMAPI 2.0.0

RIMAPI 2.0.0 targets **RimWorld 1.7 only**, using .NET 10, Harmony 3 and Watson.
For RimWorld 1.5 or 1.6, use [RIMAPI 1.12.0](https://github.com/IlyaChichkov/RIMAPI/releases/tag/v1.12.0).
Existing HTTP routes remain under `/api/v1`.

## For agents and automated testing

- Discover the running API with `GET /api/v1/docs?format=json`.
- List mod debug actions with `GET /api/v1/dev/debug-actions?filter=...` and run
  eligible actions through `POST /api/v1/dev/debug-actions/run?id=...`.
- Read game, engine and mod logs, including exception stacks, through
  `GET /api/v1/dev/logs`. Session IDs, cursors and eviction markers support polling.
- Advance an explicitly paused game using `POST /api/v1/game/step` with
  `{"ticks":60}`. Accepts 1–60000 normal simulation ticks, keeps the game paused
  and returns the completed interval. Interruptions/timeouts stop further ticks
  and include partial progress.
- Set optional JSON `wait_for_completion:true` on start/load requests to wait
  until the requested game is ready. Set `wait_for_write:true` on saves to confirm
  a written file and obtain its path, size and tick.

[Agent usage skill](https://github.com/IlyaChichkov/rimapi-agent-skills/tree/develop)
· [API documentation](https://ilyachichkov.github.io/RIMAPI/api.html)

## Reliability and migration

- Failures include explicit HTTP statuses and machine-readable `error_code`.
  Existing `success`, `errors`, `warnings` and `timestamp` fields remain.
- Screenshot capture handles frame/camera timing and hidden UI; unavailable
  rendering returns 503, and concurrent capture returns 409. Native screenshot
  success confirms scheduling, not completed disk writing.
- Speed changes report a conflict during screen fades or other loss of player
  control; success confirms the speed was applied.
- Response filtering preserves cached data; loading a different game invalidates
  colony caches even at the same tick. Numeric queries and JSON names are
  independent of host locale.
- Caching and cache statistics logging default to disabled; the default cache
  expiration is 60 seconds. Missing XML fields use these defaults, while
  explicitly saved settings are retained.
- Fixed growing-zone lookup, route templates, extension discovery/documentation
  and reference entries for paths supporting multiple HTTP methods.
- Browser origins are configurable. CORS controls browser access; it does not
  authenticate HTTP clients.
- Rebuild extension mods for the RimWorld 1.7/.NET 10 platform. The HTTP context
  remains `RIMAPI.Http.RimApiContext`.

Do not blindly retry mutations after a timeout or lost response. Start/load/save
may still finish after a timeout; time stepping stops further ticking and reports
progress. Check the game state or returned progress before deciding what to repeat.

See [CHANGELOG.md](CHANGELOG.md) for all changes. For manual installation, extract
`RIMAPI-2.0.0.zip` into a RIMAPI folder under RimWorld's `Mods` directory, then enable
Harmony and RIMAPI in that order. The package contains only the RimWorld 1.7 runtime.
