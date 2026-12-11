# Working on RIMAPI

These instructions apply throughout this repository. Read [CLAUDE.md](CLAUDE.md)
for the project map and current agent-facing API contracts.

## Scope and workflow

- This branch prepares RIMAPI 2.0 for **RimWorld 1.7 / .NET 10 / Harmony 3**.
  RIMAPI 1.12.0 remains the legacy release for RimWorld 1.5/1.6. Metadata still
  says 1.12.0 until the release version bump; do not infer missing 2.0 features
  from that number or bump it during ordinary feature work.
- Inspect `git status` before editing. Preserve existing work and unrelated
  untracked files. Stage explicit paths rather than everything in the workspace.
- Follow the owner's current scope. Record decisions requiring owner input in
  an appropriate `QUESTIONS_*.md` file and continue independent work. Existing
  decisions are in [QUESTIONS_2.0.md](QUESTIONS_2.0.md); the cache-defaults choice
  in [QUESTIONS_AUDIT_2.0.md](QUESTIONS_AUDIT_2.0.md) remains unresolved.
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
of manually editing version strings. It also updates the changelog and runs
`git add -u`, so inspect staged changes carefully. Follow
[release_flow.md](docs/contributors_guide/release_flow.md) and the owner's current
branch/publishing instructions. Keep a mod-version bump separate from an HTTP
API version change; compatible routes remain `/api/v1`.
