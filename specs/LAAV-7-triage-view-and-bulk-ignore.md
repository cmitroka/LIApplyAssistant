# LAAV-7: Lean title-only triage endpoint and bulk ignore for agent first pass

Source: https://chrisjmitroka.atlassian.net/browse/LAAV-7  
Status: To Do | Type: Story | Priority: Medium  
Spec date: 2026-12-03

Related: [LAAV-1](https://chrisjmitroka.atlassian.net/browse/LAAV-1) (relates to; leaner agent pulls — see `specs/LAAV-1-jobgrid-agent-pull-optimization.md`).  
Note: Not a Jira subtask of LAAV-1; linked as “relates to.” Included because the user asked for LAAV-1 and children/related work, and LAAV-1 has no subtasks.

## Summary / Problem

Agents need a first-pass **title triage**: inspect `jobTitle` + `applyCount`, ignore long-shot titles and anything over 100 applicants, then mark those rows ignored. Today there is no lean projection for that.

On 2026-12-03, a title-only pass used `GET /api/jobs?take=2000` → **325 jobs / 3,745,887 bytes / ~3.6s**, including every job description, then filtered in PowerShell. Extra query params that looked useful were **silently ignored** (`hasDescription=false`, `ignored=false`, `applied=false`, custom `fields`, `slim`, `limit`, `pageSize`). The only slim mode is `fields=rating`, which still includes `jobDescription`.

`POST /api/jobs/ignore-without-description` is a **blind** bulk ignore of rows with empty JD and must not be used for title triage (it already swept titles worth a description pull).

## Goals

1. **Triage projection** on `GET /api/jobs` via `view=triage` (preferred; ticket also allows `fields=triage`):
   - Server filter: `Ignored = 0` AND `Rating IS NULL`
   - Response fields only: `linkedInJobId`, `jobTitle`, `applyCount` (+ wrapper `count`)
   - No `jobDescription`, `rawPaste`, or other columns
   - `take` default **2000** for triage (still clamped max 2000); one call returns the whole queue
2. **Bulk ignore:** `POST /api/jobs/ignore` with `{ ids: [...], reason?: string, ignoredBy?: "agent"|"user" }`
   - Returns counts: ignored / skipped / notFound
   - Idempotent: already-ignored → skipped
   - Never ignore **applied** rows (skip)
   - Never un-ignore
3. Leave `POST /api/jobs/ignore-without-description` unchanged; document that it must not be used for title triage.
4. **Ship `ignoredReason` and `ignoredBy` now** (nullable columns + persist on bulk ignore) so agent ignores can be reviewed/undone.

## Non-goals

- Title judgment logic (which titles are long shots) — agent skill, not API.
- Job description pulling.
- Changing LAAV-1’s `ids=` / `includeJd` / `fields=rating` contracts except sharing `GET /api/jobs`.

## Current behavior

- Endpoint: `GET /api/jobs` — params `take`, `unrated`, `hasDescription`, `fields` only (`CjmApplyApi/Program.cs`).
- Slim mode: `fields=rating` still selects/returns `JobDescription` among other fields; excludes ignored when slim or `unrated=true`.
- `take` default 500, max 2000; **no** `skip`/`offset`.
- Unknown query params are ignored by minimal APIs binding (not rejected).
- `POST /api/jobs/ignore-without-description` → `JobStore.IgnoreWithoutDescriptionAsync`: sets `Ignored=1` where `Ignored=0` and JD empty; returns `{ ignored: N }`.
- Per-row ignore today: `POST /api/jobs/{linkedInJobId}` with `{ ignored: true }` (`UpdateAsync`).
- Relevant files:
  - `CjmApplyApi/Program.cs`
  - `CjmApplyApi/JobStore.cs` (`ListAsync`, `IgnoreWithoutDescriptionAsync`, `UpdateAsync`)
  - `README.md` API table
  - `web/src/app/services/api.service.ts` — `ignoreWithoutDescription()` only

**Request / response today (baseline from ticket):**

```http
GET /api/jobs?take=2000
→ ~325 rows, ~3,745,887 bytes, ~3.6s (2026-12-03 local DB), includes jobDescription
```

## Proposed design

### 1. Triage view on GET /api/jobs

**Chosen param:** `view=triage` (clearer than overloading `fields`; avoids colliding with LAAV-1 `fields=rating`). If both `view=triage` and `fields=rating` are passed → **400** with a short error (ambiguous).

| Param | Type | Default | Behavior |
| --- | --- | --- | --- |
| `view` | string | (none) | `triage` → triage filter + projection |
| `take` | int | **2000 when `view=triage`**; otherwise unchanged (500) | Clamp 1–2000. Triage payload is ID/title/apps only, so 2000 is still small and avoids paging. |

**Triage SQL filter:** `Ignored = 0 AND Rating IS NULL`  
**Triage SELECT / JSON:** only `linkedInJobId`, `jobTitle`, `applyCount`  
**Wrapper:** `{ jobs, count }` unchanged (`count` = returned row count after take, same as today).

**Request example**

```http
GET /api/jobs?view=triage&take=2000
```

**Response example**

```json
{
  "jobs": [
    { "linkedInJobId": "4482756753", "jobTitle": "Software Engineering Manager", "applyCount": 83 }
  ],
  "count": 1
}
```

### 2. POST /api/jobs/ignore

**Body**

```json
{
  "ids": ["111", "222", "333"],
  "reason": "title triage: >100 applicants",
  "ignoredBy": "agent"
}
```

| Field | Required | Behavior |
| --- | --- | --- |
| `ids` | yes (non-null array) | Empty array → `{ ignored: 0, skipped: 0, notFound: 0 }` |
| `reason` | no | Persisted to `IgnoredReason` when the row is newly ignored; leave existing reason unchanged on skip |
| `ignoredBy` | no | `"agent"` \| `"user"`; persisted to `IgnoredBy` when newly ignored; invalid values → 400 or treat as omitted (prefer 400 if present but not in enum) |

**Per-id classification**

| Row state | Result bucket | DB effect |
| --- | --- | --- |
| Missing | `notFound` | none |
| `Applied = 1` | `skipped` | none (must not set Ignored) |
| `Ignored = 1` already | `skipped` | none |
| Else | `ignored` | `Ignored=1`, `IgnoredAt=now`, set `IgnoredReason` / `IgnoredBy` from body when provided |

**Response**

```json
{ "ignored": 2, "skipped": 1, "notFound": 1 }
```

Idempotent: second call with same IDs → those IDs land in `skipped` (already ignored), `ignored: 0`.

**Never** clear Ignored / set Ignored=0 from this endpoint.

### 3. Docs / ignore-without-description

- README: document `view=triage` and `POST /api/jobs/ignore`.
- Explicit warning: do **not** use `ignore-without-description` for title triage.

### 4. `ignoredReason` / `ignoredBy` (in scope)

- Add `IgnoredReason TEXT NULL`, `IgnoredBy TEXT NULL` via `EnsureColumn` on `Jobs`.
- Map onto `JobDto` / `JobRecord` as `IgnoredReason`, `IgnoredBy` (JSON: `ignoredReason`, `ignoredBy`).
- Set on **bulk** `POST /api/jobs/ignore` when classifying a row as newly ignored.
- Also allow the existing per-row `POST /api/jobs/{id}` patch to set/clear these when `ignored` is updated (if cheap; otherwise bulk path is enough for agents and grid can follow up).
- Include on **full** job GET/list responses so the UI can review/filter; triage view stays ID/title/applyCount only.
- README documents both fields.

### Unknown / conflicting GET params

Ticket: params that are silently ignored today should not stay silently ignored **if this work touches request parsing** — honor or reject.

For this story, at minimum:

- Honor `view=triage` (must not be swallowed).
- If `view` is present and not `triage` → **400** `{ "error": "view must be triage or omitted" }` (don’t silently ignore typos).
- Conflict `view=triage` + `fields=rating` → **400**.

Broader rejection of all unknown query keys is optional and can wait; do not expand scope to a full strict query parser unless cheap.

**Backward compatibility**

- No `view` → unchanged from today’s GET (plus any LAAV-1 params if already shipped).
- `ignore-without-description` unchanged.

**Error handling**

| Case | Behavior |
| --- | --- |
| Missing/invalid body on POST ignore | 400 |
| `ids` not an array | 400 |
| Unauthorized | 401 |
| Mix of valid/applied/ignored/unknown | 200 with counts (not 404) |

## Data / DB impact

- Existing: `Ignored` / `IgnoredAt` / `Rating` / `ApplyCount` / `JobTitle`.
- **New columns:** `IgnoredReason TEXT NULL`, `IgnoredBy TEXT NULL` (+ DTO/API fields).

## Test plan

**Unit / integration**

- `GET ?view=triage`: only non-ignored unrated; only three fields; no `jobDescription`/`rawPasteJd`; count matches DB query `Ignored=0 AND Rating IS NULL` (respecting take).
- `POST /api/jobs/ignore` with mix of valid, already-ignored, applied, unknown → correct counts; applied remain applied and unignored; already-ignored stay ignored; second identical POST idempotent.
- Endpoint never un-ignores.
- `ignore-without-description` still only touches empty-JD rows.

**Manual**

- Benchmark triage GET vs `GET ?take=2000` on same DB snapshot.
- Agent-style: 1 triage GET + 1 bulk POST vs old 1 fat GET + N per-id POSTs.

## Benchmark / measurement plan

Required by AC.

**Method**

- Response bytes, row count, elapsed time for old vs triage GET.
- HTTP call count for full ignore pass.
- Same DB snapshot for both runs (baseline cited: 325 rows / 3,745,887 bytes / ~3.6s).

**Workload**

Full title-triage ignore pass on the same data.

**Results** (fill after both runs)

| Call / workload | Before bytes | After bytes | Rows | Elapsed before | Elapsed after | API calls before | API calls after |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| List for triage | 3745887 | | 325 | ~3.6s | | 1 | 1 |
| Full ignore pass | | | | | | 1 + N | 2 |

**Pass bar**

- Triage payload dramatically smaller than the 3,745,887-byte / 325-row baseline.
- Ignore pass uses **two** HTTP calls (1 GET + 1 bulk POST).

## Rollout / rollback

- Additive GET param + new POST route; revert commit to roll back.
- Agents switch to triage URL + bulk ignore when ready; old paths remain until removed deliberately.

## Decisions (locked)

1. **Triage default `take` = 2000** (max clamp unchanged). Projection is tiny; one call should get the whole queue without paging.
2. **Ship `ignoredReason` and `ignoredBy` in this story** — two nullable columns; required to review/undo agent ignores.
3. **Ordering:** `ORDER BY datetime(UpdatedAt) DESC` (same as `JobStore.ListAsync`).

## Open questions

1. Coordination with LAAV-1: implement LAAV-1 filters first or in parallel; triage view v1 only needs `view` + `take` (no `ids` on triage).

## AC traceability

| Jira acceptance criterion | How verified |
| --- | --- |
| `GET /api/jobs?view=triage` returns only non-ignored, unrated rows; only `linkedInJobId`, `jobTitle`, `applyCount`, plus `count`; no JD/rawPaste; count matches DB filter | Integration test + SQL cross-check |
| `POST /api/jobs/ignore` with mixed IDs returns correct ignored/skipped/notFound; only valid not-applied rows change; applied untouched; already-ignored stay ignored; unknown IDs no error; second call idempotent | Integration test |
| Applied rows never ignored by this endpoint; never un-ignores | Integration test |
| Before/after benchmark on same dataset; report bytes/rows/time and call counts; pass = much smaller triage payload and 2 HTTP calls for ignore pass | Manual PowerShell; comment results on LAAV-7 |
| README documents triage view + bulk ignore + warning not to use `ignore-without-description` for title triage; document `ignoredReason` / `ignoredBy` | README in PR |
