# 🛠️ System & Developer Tools API

This section contains utility endpoints for developers, including cache management, API discovery, and general system diagnostics.

{% from 'api/_api_template.md' import render_controllers with context %}
{{ render_controllers([
    'DevToolsController',
    'GameLogController',
    'WorkshopController',
    'ServerCacheController',
    'DocumentationController',
    'General'
]) }}

## Log cursors for agents

1. Before an operation, read `GET /api/v1/dev/logs?limit=1` and save `data.session_id`
   and `data.latest_id`. This bookmarks the current end without downloading all history.
2. Perform the intended operation, then request
   `/api/v1/dev/logs?after_id=<saved_latest_id>&session_id=<saved_session_id>&level=warning,error&include_stack_trace=true`.
3. Read further pages using `next_after_id` with the same filters while `has_more` is true.
   Reuse the final cursor for later polls. Omit `level` to include informational messages.

If `cursor_lost` is true, report the gap: evicted messages cannot be recovered from this
buffer. A `409/log_session_changed` means the game process restarted; obtain a new session
without the old token and cursor. Logs are diagnostic evidence; the absence of an error
is not proof that a gameplay command finished or achieved its intended result.
