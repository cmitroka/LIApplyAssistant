# JobGrid Chrome extension

Manifest V3 extension that captures LinkedIn job-search pages and open job descriptions into your JobGrid API (`CjmApplyApi`).

## Setup

```powershell
cd extension
npm install
node scripts/make-icons.mjs
npm run build
```

Load unpacked in Chrome:

1. Open `chrome://extensions`
2. Enable **Developer mode**
3. **Load unpacked** → select `extension/dist`

## Settings

Extension options (toolbar puzzle icon → JobGrid → Settings, or the Settings link in the popup):

- **Active environment** radio: `Dev` or `Prod` (this is what API calls use)
- Separate **API base URL** + **API key** fields for each environment

| Environment | Default API base URL | Default key |
| --- | --- | --- |
| Dev | `http://127.0.0.1:5088` | `dev-key` |
| Prod | `https://mango-meadow-046541c0f.4.azurestaticapps.net` (SWA HTTPS → API) | `mitrokatest` |

If Chrome blocks a host, add it under `host_permissions` in `manifest.json` and rebuild.

## Use

On `https://www.linkedin.com/jobs/...`:

1. **Import jobs from this page** (`Alt+Shift+A`, or the popup button) — sends page HTML to `POST /api/parse`, then upserts via `POST /api/jobs/import` (keyed by `linkedInJobId`; never clears `applied=true`).
2. **Save open job description** (`Alt+Shift+S`, or the popup button) — reads the open details panel and `POST /api/jobs/{linkedInJobId}` with `jobDescription`. If the job is missing, creates it from the open panel (title/company/description) then saves — useful for related jobs past the exact-match banner.

Remap shortcuts at `chrome://extensions/shortcuts`. After **Reload** on `chrome://extensions`, Chrome often leaves shortcuts blank until you assign them there (suggested keys only apply on first install).

On Windows, `Alt+Shift` is frequently reserved for keyboard-layout switching, so the Windows suggested keys are `Ctrl+Shift+A` / `Ctrl+Shift+S`. The content script also listens for those in-page on LinkedIn jobs tabs.

Success/failure shows a page toast (3s) and an extension badge (`OK` / `ERR`).

## Scripts

| Command | Purpose |
| --- | --- |
| `npm run build` | Typecheck + bundle into `dist/` |
| `npm run dev` | Rebuild on change |
| `npm run pack` | Zip `dist/` → `artifacts/jobgrid-extension.zip` |

## Layout

- `src/background.ts` — service worker / API orchestration
- `src/content.ts` — LinkedIn DOM capture
- `src/popup.*` — toolbar actions
- `src/options.*` — API URL + key
- `src/types.ts` — DTO fields mirrored from `web/src/app/models/job.ts`
