# RIMAPI Compact Endpoint Index
*This file is optimized for LLM context windows and RAG ingestion.*

For debugging, bookmark `session_id` and `latest_id` from `GET /api/v1/dev/logs?limit=1`
before an operation. Read new diagnostics with `after_id=<latest_id>&session_id=<session_id>&level=warning,error&include_stack_trace=true`.
Continue using `next_after_id` while `has_more`; report gaps when `cursor_lost` is true.
A `409/log_session_changed` requires a new session and cursor. This history starts at
RIMAPI initialization and does not import old Player.log files. See [the full contract](system.md#log-cursors-for-agents).

{# FORCE ENGLISH: Bypasses the i18n overwrite loop and fixes Windows encoding bugs #}
Workshop uploads require JSON `package_id` and matching `published_file_id` string.
POST `/api/v1/mods/workshop/upload` acknowledges an operation; poll
`/api/v1/mods/workshop/uploads/{operation_id}` until its status is known. Only
`succeeded` confirms completion; `unknown` blocks new uploads. History survives API
restart, not game-process restart. Native metadata, baking and generated change notes
follow the game; unknown request fields are rejected.

{% set current_api = api_data['en'] %}

{% for controller_name, controller in current_api.controllers.items() %}
{% for path, data in controller.items() %}
{% if path.startswith('/') %}
{{ data.method | default('GET') | upper }} {{ data.path | default(path) }} - {{ data.desc | striptags | replace('\n', ' ') | truncate(150) }}
{% endif %}
{% endfor %}
{% endfor %}
