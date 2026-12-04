# LAAV-1: Optimize JobGrid API for agent pulls (reduce token usage)

Source: https://chrisjmitroka.atlassian.net/browse/LAAV-1  
Status: To Do | Type: Task | Priority: Medium  
Spec date: 2026-12-03

Related: [LAAV-7](https://chrisjmitroka.atlassian.net/browse/LAAV-7) (relates to; separate triage/bulk-ignore story — see `specs/LAAV-7-triage-view-and-bulk-ignore.md`).  
Note: LAAV-1 has **no Jira subtasks**. LAAV-7 is the only linked related issue; LAAV-2–6 are a separate skills-tracking epic.

## Summary / Problem

Agents (rating passes, fit checks, applied-status updates) call the local JobGrid API at `GET /api/jobs`. Confirming a saved rating or checking a few rows today often means pulling a large list, and `jobDescription` dominates the payload. That burns tokens on data the agent does not need for the immediate step.

In the current code, `fields=rating` already builds a slim anonymous projection and excludes ignored rows, but it **does not include `rating`**, still **includes `jobDescription`**, and there is **no `ids=` filter** and **no `includeJd` flag**. Callers cannot ask for “these IDs, with rating, without JD.”

## Goals

- Include saved `rating` (and keep `resumeUsed`) in the `fields=rating` slim response so agents can confirm writes without a full pull.
- Add `ids=` (comma-separated `linkedInJobId`s) to return only those rows; unknown IDs skipped (no error).
- Add `includeJd=false` to omit `jobDescription` and `jobDescriptionRaw` from the response. Default remains include JD (`true` / omitted).
- Keep the `{ jobs, count }` wrapper and preserve default behavior when none of the new parameters are passed.

## Non-goals

- Capture/parse bugs (e.g. applicant-count quirks) — separate tickets.
- Auth changes, deployed Azure DB, write-endpoint changes.
- Title-triage / bulk ignore (`LAAV-7`).
- Optional later `limit=` beyond existing `take` — out of scope for this ticket (ticket notes as future).

## Current behavior

- Endpoint: `GET /api/jobs`
- Auth: `X-Api-Key` via `IsAuthorized` (`CjmApplyApi/Program.cs`)
- Relevant files:
  - `CjmApplyApi/Program.cs` — route params `take`, `unrated`, `hasDescription`, `fields`; slim projection when `fields=rating`
  - `CjmApplyApi/JobStore.cs` — `JobListQuery`, `ListAsync`, `SlimRatingSelectColumns`, `MapSlimRatingDto`
  - `CjmApplyApi.Tests/JobApiTests.cs` — `Get_SlimRatingQueue_FiltersAndOmitsFatFields`
  - `web/src/app/services/api.service.ts` — `listJobsForRating` uses `unrated=true&hasDescription=true&fields=rating`
  - `README.md` — documents rating queue query string

**Query params today**

| Param | Behavior |
| --- | --- |
| `take` | Default 500, clamped 1–2000 |
| `unrated=true` | `Rating IS NULL`; also forces exclude ignored |
| `hasDescription=true` | Non-empty `JobDescription` |
| `fields=rating` | Slim SELECT + slim JSON projection; excludes ignored; **omits** `rawPaste` / `rawPasteJd`; **includes** JD; **does not include** `rating` |
| `ids` | Not implemented (silently ignored if passed) |
| `includeJd` | Not implemented (silently ignored if passed) |

**Slim `fields=rating` response fields today** (from `Program.cs`):  
`linkedInJobId`, `jobTitle`, `company`, `location`, `jobDescription`, `jobDescriptionCapturedAt`, `postedDate`, `isTopApplicant`, `applyCount`, `compMin`, `compMax`, `remote`, `resumeUsed` — **no `rating`**.

**Request / response today** (shape from tests + code):

```http
GET /api/jobs?unrated=true&hasDescription=true&fields=rating&take=50
X-Api-Key: …

→ 200 { "jobs": [ { "linkedInJobId": "5001", "jobTitle": "…", "jobDescription": "…", "resumeUsed": null, "compMin": 150000, … } ], "count": N }
```

`GET /api/jobs` or `GET /api/jobs?take=500` returns full `JobDto` list (includes JD, pastes, flags, etc.) with `{ jobs, count }`.

## Proposed design

Extend `GET /api/jobs` only (read path). Compose filters: existing flags continue to work; `ids` and `includeJd` are additive.

### API contract

**New or changed parameters**

| Param | Type | Default | Behavior |
| --- | --- | --- | --- |
| `fields` | string | (none) | Unchanged: `rating` → slim projection. **Change:** slim projection **must include `rating`**. |
| `ids` | string | (none) | Comma-separated `linkedInJobId`s. Restrict result to those IDs that exist. Unknown IDs skipped; empty effective match → `{ jobs: [], count: 0 }`. Whitespace around IDs trimmed; empty tokens ignored. |
| `includeJd` | bool | `true` (omit or `true`) | When `false`, omit **`jobDescription` and `jobDescriptionRaw`** from the JSON response (full and slim). Project away in the response mapper if needed so the wire payload stays small. Default / omitted = current behavior (JD present when selected by the query). |

**Unchanged params:** `take`, `unrated`, `hasDescription`, API key auth, `{ jobs, count }` wrapper.

**Interaction notes**

- `fields=rating` continues to exclude ignored rows (current `ExcludeIgnored = slimRating \|\| unrated`). Confirmation of a rated row via `ids=` works as long as that row is not ignored.
- `unrated=true` is **not** implied by `fields=rating` alone (already true today) — so `fields=rating&ids=<ratedId>&includeJd=false` can return a rated row for confirmation.
- When both `ids` and other filters apply, AND them (ids ∩ filter set).

**Request examples**

```http
# Agent confirmation: one row, rating + resumeUsed, no JD
GET /api/jobs?fields=rating&ids=4482756753&includeJd=false

# Rating queue (existing web client) — JD still included by default
GET /api/jobs?unrated=true&hasDescription=true&fields=rating&take=500

# Full list unchanged
GET /api/jobs?take=500

# Several IDs, full DTO, no JD
GET /api/jobs?ids=4482756753,4495128852&includeJd=false
```

**Response examples**

```json
{
  "jobs": [
    {
      "linkedInJobId": "4482756753",
      "jobTitle": "Software Engineering Manager",
      "company": "Truckstop.com",
      "location": "Boise, ID",
      "rating": 8,
      "resumeUsed": "Chris_Mitroka_Resume.pdf",
      "applyCount": 83,
      "compMin": 149000,
      "compMax": 175000,
      "remote": true,
      "postedDate": "2026-11-28",
      "isTopApplicant": false,
      "jobDescriptionCapturedAt": "2026-12-02T20:57:41.0000000Z"
    }
  ],
  "count": 1
}
```

(`jobDescription` and `jobDescriptionRaw` absent when `includeJd=false`.)

**Backward compatibility**

- No new params → same filtering and response shape as today (spot-check ≥3 rows).
- `fields=rating` callers gain a new `rating` property (additive). Existing consumers that ignore unknown fields remain fine; any that assumed rating was absent only for “unrated queue” semantics still get `null` for unrated rows.
- Default remains JD included.

**Error handling**

| Case | Behavior |
| --- | --- |
| Unknown IDs in `ids` | Skip; do not 400 |
| `ids=` empty / only commas | **Empty list** `{ jobs: [], count: 0 }` — never treat as “all jobs” |
| Invalid `includeJd` (non-bool) | Prefer ASP.NET model binding 400; if bound as string, treat only `false`/`0` as false |
| Unauthorized | 401 (unchanged) |

## Data / DB impact

None for schema — response shaping / query filter only.  
`Rating` and `ResumeUsed` already exist on `Jobs` (`JobStore` / `JobRecord`).  
`SlimRatingSelectColumns` must **add `Rating`** so the slim map can populate it (today Rating is not selected in the slim SQL).

## Test plan

**Unit / integration**

- Extend `Get_SlimRatingQueue_FiltersAndOmitsFatFields` (or add cases):
  - Slim response includes `rating` (null for unrated; set value after PATCH).
  - `ids=` returns only matching rows; unknown ID ignored; count matches.
  - `includeJd=false` → no `jobDescription` / `jobDescriptionRaw`; `includeJd` omitted → JD present when row has one.
  - Combined: `fields=rating&ids=<id>&includeJd=false` → one row, has `rating` + `resumeUsed`, no JD.
  - No new params → spot-check parity with prior full-list shape for 3 seeded rows.

**Manual**

- Against local DB: run agent-style PowerShell calls before/after for the benchmark workloads below.
- Confirm web `listJobsForRating` still works (JD still returned by default).

## Benchmark / measurement plan

Required by AC.

**Method**

- Capture response size in bytes (PowerShell `.RawContentLength` or UTF-8 JSON length).
- Approximate tokens ≈ bytes ÷ 4.
- Count API calls per workload.
- Optionally record agent-reported total tokens if the agent run exposes them.
- Snapshot or fix the local DB so before/after use the same rows.

**Workload**

1. **Rating pass:** same set of unrated rows; save ratings; then **confirm** saved ratings (today: likely full/slim list pulls; after: `fields=rating&ids=…&includeJd=false`).
2. **Applied check:** look up and mark 2 specific rows (e.g. Crane and OnTrac) as applied — measure lookup GETs before/after (`ids=` + `includeJd=false`).

**Results** (fill after both runs)

| Call / workload | Before bytes | After bytes | Before tokens (bytes / 4) | After tokens | API calls before | API calls after |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Rating pass + confirm | | | | | | |
| Applied lookup (2 rows) | | | | | | |

**Pass bar**

- Total tokens for each workload lower after the change.
- Confirmation and lookup calls drop by **at least 80% in bytes**.

## Rollout / rollback

- Ship as additive query params on the existing local API; no feature flag required.
- Rollback: revert the API commit; clients that never sent `ids` / `includeJd` are unaffected.
- Document new params + examples in `README.md` (AC).

## Decisions (locked)

1. **`includeJd=false`:** omit both `jobDescription` and `jobDescriptionRaw` from the JSON. Leaving raw in would keep the payload large and defeat the flag.
2. **Empty `ids=`:** return `{ jobs: [], count: 0 }`, never the full list — treating empty as “all” risks accidental full pulls by agents.

## Open questions

1. LAAV-7 may also touch `GET /api/jobs` parsing (reject vs ignore unknown params). Coordinate so misspelled `ids`/`includeJd` are not silently ignored if that story hardens parsing — not a blocker for LAAV-1.

## AC traceability

| Jira acceptance criterion | How verified |
| --- | --- |
| `GET /api/jobs?fields=rating&ids=<id>&includeJd=false` returns only that row, with `rating` and `resumeUsed` and no JD | Integration test + manual call |
| Existing calls with no new parameters return the same output as before (spot-check 3 rows) | Integration test comparing shape/fields for 3 seeded jobs; manual spot-check |
| Before/after benchmark for rating-pass+confirm and 2-row applied lookup; report bytes, tokens≈bytes/4, call counts; pass = lower tokens and ≥80% byte drop on confirm/lookup | Manual PowerShell benchmark on snapped DB; paste numbers into ticket comment when done |
| README/API docs list the new parameters with an example of each | README update in same PR |
