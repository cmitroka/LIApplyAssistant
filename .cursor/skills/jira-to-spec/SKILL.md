---
name: jira-to-spec
description: Use when given a Jira issue key or URL and you need to produce an implementation spec from that ticket.
---

# jira-to-spec

Turn a Jira ticket into a grounded implementation spec in the current repo. Do not invent behavior, file names, or API details you have not confirmed in the ticket or the code.

## Steps

1. **Parse the issue.** Accept a key (`LAAV-1`) or a browse URL. Extract the issue key.

2. **Fetch the ticket (read only).** Use the Atlassian MCP:
   - `getJiraIssue` with view `full` or `evidence`
   - `listJiraIssueComments` if the issue has comments
   Capture summary, description, acceptance criteria, comments, issue links, and subtasks.
   Do not edit the issue, add comments, transition it, or create Confluence pages unless the user explicitly asks for that write.

3. **Ground it in the repo.** Find the code the ticket changes (endpoints, handlers, existing query params, response shape, tests, docs). Record current behavior from the code, not from memory. If a file, type, or parameter is not found, mark it `TODO: confirm in repo` rather than guessing.

4. **Ask only about real gaps.** If the ticket and code disagree, or a decision would change the contract (error cases, defaults, scope), ask the user before writing that part as decided. Do not block the draft on minor wording.

5. **Write the spec.** Copy [spec-template.md](spec-template.md) to `specs/<KEY>-<slug>.md` in the repo (create `specs/` if needed). The slug is a short kebab-case summary, for example `LAAV-1-jobgrid-agent-pull-optimization.md`. Fill every section you can. Keep the Benchmark/measurement section when the AC asks for metrics; otherwise note that it is not required. Fill the AC traceability table with every acceptance criterion from the ticket.

6. **Stop.** Show the user the path and a short list of open questions. Do not implement the change unless they ask.
