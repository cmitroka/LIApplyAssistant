# <KEY>: <title>

Source: <Jira URL>
Status: <status> | Type: <issuetype> | Priority: <priority>
Spec date: <YYYY-MM-DD>

## Summary / Problem

What is broken or missing, and why it matters. 1-2 short paragraphs from the ticket, grounded in current code.

## Goals

- ...

## Non-goals

- ...

## Current behavior

What the code does today. Name the endpoint, params, response shape, and the files you inspected.

- Endpoint:
- Relevant files: `TODO: confirm in repo` if unknown
- Request / response today:

```
TODO: paste a real example from the running API or tests
```

## Proposed design

Describe the change. For API work, include the contract below. Drop subsections that do not apply.

### API contract

**New or changed parameters**

| Param | Type | Default | Behavior |
| --- | --- | --- | --- |
| | | | |

**Request examples**

```
TODO
```

**Response examples**

```
TODO
```

**Backward compatibility**

What stays the same when callers pass no new parameters.

**Error handling**

Invalid input, unknown IDs, empty lists, and anything the ticket leaves unspecified.

## Data / DB impact

Schema, indexes, migrations, or "none - response shaping only." Mark `TODO: confirm in repo` if you have not checked the model.

## Test plan

**Unit / integration**

- ...

**Manual**

- ...

## Benchmark / measurement plan

Required when the AC asks for metrics. Otherwise write "Not required for this ticket."

**Method**

How you will measure (for example response bytes, approximate tokens as bytes / 4, call count). Use the same data set before and after.

**Workload**

What you will run.

**Results** (fill after both runs)

| Call / workload | Before bytes | After bytes | Before tokens (bytes / 4) | After tokens | API calls before | API calls after |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| | | | | | | |

**Pass bar**

Copy the ticket's pass condition here.

## Rollout / rollback

How to ship, and how to undo if something breaks (feature flag, revert, default-preserving params).

## Open questions

- ...

## AC traceability

| Jira acceptance criterion | How verified |
| --- | --- |
| | |
