# Personal Health CV

Offline-first frontend concept for a personal health examination CV.

## Included

- Single-file HTML dashboard with responsive layout
- Virtual patient demonstration data only
- Dashboard-only layout with a reserved local AI assistant panel
- Blood metrics snapshot and historical trend charts
- Examination timeline, status grouping, report modal, and print view
- Local read-only frontend architecture for future project-managed data integration

Open `index.html` directly in a current desktop Chrome or Edge browser to preview the dashboard and use the local AI panel.

## Local AI branch

The `codex/webllm-local-ai` branch includes an optional WebLLM assistant in `webllm-ai.js`.
It uses virtual demonstration data only, keeps conversations in the browser's IndexedDB,
and has no cloud fallback. The first model install requires network access; after the model
is cached, supported desktop Chrome or Edge can answer locally through WebGPU.

If WebGPU or the WebLLM module is unavailable, the dashboard remains usable and the AI panel
reports that it is unavailable. Personal folders are not read or uploaded by this prototype.

Personal examination files are intentionally excluded from this repository.
