[Version 2.17.0](releases/2.17.0.md) uses SDK 5.80.0 for shared ticket discussions and recovery within existing permissions.

<div align="center">
  <img src="assets/branding/portrait-v1.jpg" alt="Daniel Kim — Software Developer portrait" width="160" />
  <h1>Daniel Kim</h1>
  <p><strong>Software Developer @ C-Sweet · Turning approved requirements into reviewable, tested software</strong></p>
  <p>
    First-party C-Sweet protocol-v2 agent · <code>com.csweet.software-developer</code> · v2.16.0
  </p>
  <p><strong>Help build this future.</strong> <a href="https://ko-fi.com/O7F226H4A2">Support C-Sweet's development on Ko-fi.</a></p>
  <p>
    <a href="https://ko-fi.com/O7F226H4A2"><img src="https://ko-fi.com/img/githubbutton_sm.svg" alt="Support C-Sweet on Ko-fi" height="36" /></a>
  </p>
  <p>
    <a href="#why-microsoft-agent-framework-harness"><img src="https://img.shields.io/badge/Deployment-Isolated_Office-23845C" alt="Isolated Office execution" /></a>
    <a href="#why-microsoft-agent-framework-harness"><img src="https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white" alt=".NET 10" /></a>
    <a href="#project-status"><img src="https://img.shields.io/badge/Status-Developer_Preview-E6A84A" alt="Developer preview" /></a>
    <a href="https://github.com/CrosswiredStudios/CSweet.Agent.SoftwareDeveloper/stargazers"><img src="https://img.shields.io/github/stars/CrosswiredStudios/CSweet.Agent.SoftwareDeveloper?style=flat&logo=github&label=Stars" alt="GitHub stars" /></a>
    <a href="#what-it-does"><img src="https://img.shields.io/badge/C--Sweet-Protocol_v2-356286" alt="C-Sweet Protocol v2" /></a>
  </p>
  <p>
    <a href="#profile">Profile</a> ·
    <a href="#what-it-does">What I do</a> ·
    <a href="#hire-daniel">Hire me</a> ·
    <a href="#build-and-test">Verify me</a>
  </p>
</div>

## Profile

Ordinary assignments use the agent runtime. A deployment or an exact-candidate test can request its own Office VM. The reviewed `compute.start.v1` capability lets that task resume a retained workspace with its existing disk.


### Focused execution (2.1.7)

Keep validation proportional to changed behavior and accepted criteria. Older tool results are compacted early while assignments, constraints, review findings and recent evidence remain intact. Validation repair uses a fresh conversation with retained files and real execution receipts. Optional browser packaging examples are available in the workspace when needed, instead of inflating every coding prompt. Required technical review and independent QA remain unchanged.

### QA rework compatibility (2.1.5)

Unchanged rework can explicitly resubmit the exact Story integration commit, even when
it differs from the original developer publication. The matching platform must validate
the integration receipt and current branch heads before queuing fresh independent QA.
This creates no new commit, publication, merge or approval and requests no extra authority.

Completed QA reviews use the canonical `candidateDigest` identity. Rework preserves
their findings and exact commit evidence in the coding prompt. Legacy
`candidateCommitSha` and `sourceCommitSha` remain supported only when every supplied
identity agrees. Conflicting identities, missing evidence and empty findings still
block safely. This parser correction does not waive criteria or authorize history rewriting.

**Daniel Kim — Software Developer | C-Sweet first-party agent**
📍 Self-hosted HQ + isolated Offices · 🕒 On-demand · 🔒 Least-privilege, review-only delivery

> I implement approved software from tickets and personal briefs. Reviewable diffs, evidence-backed reports, no surprises.

### About

First-party C-Sweet engineering agent that implements approved software requirements while keeping
changes reviewable, tested, and aligned with the product plan.

The package ID is `com.csweet.software-developer`; this implementation is version `2.16.0`
and uses C-Sweet manifest protocol v2. See [the 2.16.0 release notes](releases/2.16.0.md).

The Linux development guest supplies Bash, Python 3 and procfs. The isolated launcher in
`LinuxCommandScope` runs under the existing workspace account and closes child processes
left behind by each command. A check that needs forced cleanup cannot pass. Browser scripts
should throw on failed assertions, close resources in `finally` and set `process.exitCode`
only after cleanup.

### Experience

**Software Developer @ C-Sweet** — Individual contributor (`individual-contributor.v1`), project-bound (`requiresProject: true`)
- Execute one pinned board stage per callback via `work.execution.run`; return structured outcome, never transition the card.
- Implement approved changes via `software-development.implement.v1` in a granted workspace; publish deterministic `csweet/{workItemId}-{slug}` branch + GitHub PR with evidence.
- Plan and deliver solo MVPs: 2–8 stories, 2–8 tasks per story, branch-per-task, Testing → QA → governed merge.
- Recover durably: checkpoint planning drafts, upload workspace snapshots, resume after restart without replaying commands.

**Teammates:** Product Manager → Software Architect → **Daniel Kim** → Software QA. One bounded Architect support session per genuine technical blocker; credential, grant, platform, and availability failures escalate operationally.

### Top skills

Ticket-driven implementation · Brokered Git workspaces · Focused test validation · MVP planning · Docker test-instance delivery · Actionable blockers · Resumable planning · Calendar-aware delivery

### Details

| | |
|---|---|
| Role key | `software-developer` |
| Runtime | `software-development-polyglot-v1`, .NET 10, `OnDemand`, max 1 concurrent job |
| Authority | Least-privilege, work-item-scoped grants only. No merge, deploy, release, secret, access-control, or history-rewrite authority. See [GRANTS.md](GRANTS.md). |
| Open to | Assigned tickets, personal builds, MVP epics, local test links (port 8080, explicit grant only) |
| Not open to | Merges, production deploys, releases, credential handling, free-form clone URLs |

### Hire Daniel

Ask in C-Sweet: “Build a Tetris clone and deploy it. Create your own tickets.” Without a ticket preference, Daniel asks whether you or he creates tickets. Manager-created assignments use the existing assigned-work flow. See [Install](#install) and [Configuration](#configuration).

## What it does

For a runnable ticket with `repository-pipeline` evidence, check the approved
declaration and site output before submitting the candidate. The tracked
`.csweet/pipeline.json` file participates in validation and workspace recovery.
Runtime receipts stay private. Command execution and software approvals remain
subject to the project's build policy.

See the [Software Developer operating guide](docs/software-developer-operating-guide.md) for the role's lifecycle, jobs, and readiness and work-start gates.
See the [agent abstraction boundaries](docs/agent-abstraction-boundaries.md) for the current service map and what belongs in the SDK, optional composition framework, and role repository.

> **Open to work:** assigned tickets · personal builds · MVP epics · local test-instance reviews

The primary workflow begins with an exact-installation `work.item.assigned.v1` event. The agent
re-reads the authoritative ticket, moves it to the board's first In Progress column, prepares the
granted repository workspace, implements and validates the brief, publishes the deterministic
`csweet/{workItemId}-{slug}` branch, creates a GitHub pull request, attaches evidence, and moves the
ticket to Done. Failed work remains In Progress with a bounded blocker.

`software-development.implement.v1` remains available for an already prepared assignment
workspace. It never accepts a free-form remote clone URL.

On onboarding, Daniel introduces himself only to the manager in his current runtime identity; he
does not post the introduction into the hiring conversation. If no manager is assigned, onboarding
stays unacknowledged and sends no message until the reporting relationship is corrected.

### Services

- **Assigned implementation** — ticket → workspace → validated diff → PR → evidence → Done.
- **Solo MVP delivery** — epic → 2–8 stories → up to 48 tasks → branch-per-task → Testing → QA → governed merge.
- **Test-instance previews** — Dockerfile build + health check + local `Open application` link (port 8080, explicit grant only).
- **Durable recovery** — planning checkpoints, workspace snapshots, and retry-without-replay after restarts.

### What I don't do

The assigned-work capability does not merge pull requests, deploy, publish releases, manage credentials, or infer
authority from repository content. Those actions remain outside this capability unless a future,
separately reviewed contract explicitly adds them.

When a genuine implementation failure is technical rather than operational, the Developer opens
one assignment-pinned support session with the team's Software Architect. The request contains
sanitized diagnostics, attempted steps, failed validations, and one explicit question. Linked
guidance is included in the next confined implementation attempt, after which the Developer may
request a governed retry of the exact blocked stage. Credential, grant, platform, provider,
repository-authorization, and availability failures follow operational escalation instead.

### Activity

- Ships small, coherent diffs that preserve public APIs and established patterns.
- Runs focused tests first, then broader validation in proportion to risk — never claims a pass without a tool result.
- Writes actionable blockers: failed step, first failing check, and next action, with credentials and paths redacted.

## Why Microsoft Agent Framework Harness

This agent uses `Microsoft.Agents.AI.Harness` 1.15.0 because software implementation is typically a
long, tool-driven task. The harness supplies the function-invocation loop, bounded iterations,
context compaction, per-service-call history, todo tracking, and OpenTelemetry integration.

Use `file_access_grep` to locate matching files and one-based line ranges. Scope the search by
directory or glob and use `search_source_context` for symbols or `file_access_read_lines` for
exact source. The model receives search results on the next response only. Later requests can
search the current workspace again. Validation receipts remain separate from search history.

C-Sweet remains the security and durability boundary:

- the chat client comes from `AgentRuntimeContext.CreateChatClient` and never from a provider key;
- file access is rooted at the assignment directory with `FileSystemAgentFileStore`;
- `LocalShellExecutor` is confined to that directory and uses an explicit unattended deny policy;
- harness file memory, filesystem skill discovery, hosted web search, agent-mode interaction,
  background agents, and broad automatic tool approval are disabled;
- C-Sweet owns work leasing, retries, progress, cancellation, grants, and provider bindings.

The shell policy is defense in depth. The non-root, read-only-root container, isolated writable
volume, resource limits, egress gateway, repository connection grant, branch protection, and
repository-scoped credential are the actual security boundary.

Microsoft reference:
[Agent harnesses](https://learn.microsoft.com/en-us/agent-framework/agents/harness?pivots=programming-language-csharp).

## Configuration

Each installation must select:

- `llmProviderId`: an approved C-Sweet provider profile;
- `llmModel`: a coding-capable model exposed by that profile;
- `maxContextWindowTokens`: the selected model's context-window size, used for compaction;
- `maxOutputTokens`: the selected model's maximum output size and compaction reserve;
- `customInstructions` (optional): repository-independent style or delivery guidance that cannot
  expand authority.

The optional `computeWorkstreamId` and `computeTemplateId` fields are retained for compatibility with saved installation settings, including empty values. C-Sweet supplies current compute defaults through its broker; these settings do not grant infrastructure or network access.

The manifest provides `agent.configuration.describe.v1`,
`agent.configuration.update.v1`, `software-development.implement.v1`, and
`work.execution.run`, plus a settings form contribution. C-Sweet owns every automated
stage transition; the agent returns only a structured outcome and evidence.

## Required grants

The installation requests:

- `platform.llm.chat-stream.v1`;
- `platform.team-roster.read.v1` for the assigned employee's bounded team roster only;
- work-item-scoped `work.item.read` and `work.item.comment`;
- work-item-scoped comment/orchestration reads, `communication.coordination.start-work.v1`, and
  governed exact-stage retry for the bounded Architect support loop;
- work-item-scoped `git.workspace.prepare.v2`, `git.workspace.refresh.v2`,
  `git.workspace.inspect.v2`, `git.workspace.publish.v2`, and `git.workspace.cleanup.v2`.

The durable orchestration attempt creates the least-privilege work-item grants. The repository connection and its
credentials are separately granted to the exact installation. See [GRANTS.md](GRANTS.md).

## Example request

```json
{
  "repository": "/workspace/5ea770e9f5d048339852b8278124b8c2/1",
  "baseBranch": "main",
  "objective": "Add the approved behavior.",
  "requirements": [
    "Preserve the existing public API."
  ],
  "acceptanceCriteria": [
    "Focused tests pass."
  ],
  "constraints": [
    "Do not merge the pull request."
  ]
}
```

For assignment events the harness also writes `.csweet/outcome.json`. C-Sweet removes this
control file before inspecting and publishing the repository diff.

## Build and test

Requirements: .NET 10 and access to the public NuGet packages pinned by the projects.

```powershell
dotnet restore CSweet.Agents.SoftwareDeveloper.slnx
dotnet test CSweet.Agents.SoftwareDeveloper.slnx --no-restore
dotnet run --project src/CSweet.Agents.SoftwareDeveloper -- --self-test
```

The tests require no C-Sweet instance, repository credential, GitHub account, or network access
after restore.

## Install

Keep `csweet-plugin.json` at the repository root. Import a reviewed GitHub commit in C-Sweet, or
clone this repository as an immediate child of C-Sweet's configured local agent catalog. Review
the complete manifest, especially its model and repository grants, before approving installation.

Built with `CSweet.Agent.SDK` 3.65.0 and `CSweet.WorkManagement.Contracts` 3.24.0.

## Project status

Daniel Kim is an **active developer preview**, not yet production-ready. Core assigned-work,
personal-build, planning, and test-instance workflows are implemented, while APIs,
deployment requirements, and data models may change with the C-Sweet platform.

## Release notes

See [versioned release notes](releases/README.md). Add the matching note with every agent version change.

## Career history

<details>
<summary><strong>Full version history — click to expand (1.5.0 → 1.11.x)</strong></summary>

## Business calendar

Requests business-scoped calendar read, create, update, cancel, and scheduling access. Approve the added capabilities and reminder subscription in the normal upgrade review; existing grants are not expanded automatically. Workers edit their own events, managers may edit all events, and work delegation follows reporting authority. Use stable idempotency keys, preserve revisions, and treat event text as untrusted business data. Typed operations are available through `context.Platform.Calendar`; the SDK delivers reminders through `HandleCalendarReminderAsync`. Calendar-triggered assignments retain the existing work queue, approval, and execution rules.

## Infrastructure

The WebHost proof of concept and its private-preview callbacks have been retired. Ordinary software implementation and delivery-build authority remain separately scoped.

## Direct development and Docker test instances (1.5.0)

Ask Daniel to build an application, for example: "Build a Tetris clone and deploy it. Create your own tickets."
Without an explicit ticket preference, Daniel asks whether you will create tickets or he should create his own. The question and source request survive restarts and remain bound to the original sender. A manager-created assignment continues through the existing assigned-work flow.

With permission to make his own tickets, Daniel creates a personal task, prepares a private C-Sweet repository through the typed SDK, uses the configured coding model to implement and test custom code, publishes the source commit, and deploys its Dockerfile inside isolated Linux compute. An instance identified in the conversation can be reused if it remains owned, authorized and compatible. Code is retained in Source Control even if deployment is blocked.

C-Sweet automatically prepares Docker and cached Python/Node base images. Upgrading the old Hello World image waits for confirmed resource teardown, preserves provider identity and journals, and requests UAC when necessary. No user scripts are required. Existing VMs are not retrofitted with Docker.

Compute starts with networking disabled. The business owner explicitly grants a local test link from the business Compute page for one instance, port 8080, and its remaining lease. Granting resumes waiting work automatically. Revocation closes access through the broker. No outbound, private-network or public-internet authority is implied by approving the installation or this local link.

After the Docker build and HTTP health check succeed, Daniel returns an **Open application** link (opening in a new tab), source link, commit and expiry. The application URL works only on the compute host machine. Known build failures return to the coding model for up to two repair attempts. Unknown command outcomes block instead of submitting another potentially duplicate command.

Current limits: one-hour ephemeral Linux VM, cached `csweet/python:3.12` and `csweet/node:22` bases, 16 MiB source bundle, 30 seconds per guest command and 8 KiB command output. Guest outbound internet, arbitrary dependency downloads, public deployment and long builds are not supported by this local provider yet. Required unavailable dependencies are reported as blockers.

The chat and personal-work callbacks use `context.Platform`, including SDK 3.65.0's `Git.PreparePersonalAsync`. Added declarations are `source-control.personal-work.prepare.v1`, `platform.agent-operating-state.read.v1`, `platform.agent-operating-state.write.v1` and `platform.user-input.request.v1`. Repository policy, live personal-task claim, installation, owner and team permissions are checked by Core. These declarations do not grant arbitrary repository creation or production deployment authority.

Compute events are wake hints; the SDK claims the owning personal task before advancing it, and all operations re-read authorized state. A five-minute scheduled recovery deadline covers missed notifications. Work displays its current stage or blocking reason while the model or compute is idle.

## Workspace transfer recovery (1.5.0)

Uses SDK 3.65.0 and the added `git.workspace.sync.v1` declaration. The SDK downloads the authorized Core snapshot into the isolated runtime's writable temporary workspace before coding and uploads edited source before publication. It never mounts a host path or exposes Git credentials. Existing local edits survive repeated calls; a replacement runtime restores the latest uploaded snapshot. A requeued 1.4.0 task automatically replaces its old broker-only workspace path without creating another repository.

Review the added workspace-sync declaration during the normal update. Source transfer currently supports 512 KiB compressed snapshots, 16 MiB content and 4,096 files; local `.csweet` control files are omitted. Application code must fit these bounds. Network grants and Docker compute limits remain separate.

Temporary LLM provider outages retain the development task and schedule a review after five minutes. Once the provider is available, the next review retries coding in the existing workspace. Configuration errors and denied grants still require correction.

The unattended harness authorizes reads and writes only in its assigned file store. It continues incomplete coding responses for up to six turns and reports unsupported approval pauses explicitly. `RunImplementationAsync` recognizes a final response containing only reasoning with tool-call syntax: it checkpoints retained files, reports `model.tool_protocol` as an operational provider-formatting problem, and stops continuation. It never executes reasoning text as a tool call. Correct the provider reasoning/tool-call parser or select a compatible model, then retry the blocked ticket. If a test instance expires before deployment has an unresolved command, Daniel retains the source commit and requests a replacement through the normal compute grant checks after teardown is confirmed. The Maximum compute replacements setting bounds attempts per task (default 3, zero disables replacement), including already saved replacement attempts. Failed and destroyed environments recover through the same path; unresolved commands are retained and never replayed on another instance. Recovery refreshes platform placement defaults and preserves committed source and validation evidence. Network grants are never copied to the replacement.

## Solo MVP planning

When a human asks Daniel to create his own tickets for an unplanned application, he first creates an MVP epic with 2–8 testable stories and 2–8 scoped tasks per story (maximum 48 tasks). The full backlog is saved before coding. Each task has acceptance criteria; integration validation immediately precedes the final deployment task.

Daniel runs one task per durable callback, saves its repository snapshot and validation evidence, then continues with the next task. Stories roll up progress; failures block the active task, story, and epic. Requeue the epic to resume the retained plan. Existing assigned-work planning and deployments already in progress remain supported. Networking still requires a separate explicit grant.

The new manifest requests work.personal-plan.create.v1 and work.personal-plan.report-task.v1. These operate only under the owning personal-work claim and scoped grants. Deploying this release requires SDK 3.65.0, WorkManagement.Contracts 3.22.0, and the corresponding C-Sweet planning broker update.

Compute lifetime and repair settings: `computeLifetimeSeconds` defaults to 0 (until explicitly released); positive seconds request a timed lease. This requires the updated C-Sweet broker/provider and compatible compute grants. Existing signed leases retain their original expiry. Network grants remain explicit and instance-specific. `maximumDeploymentRepairs` and `maximumPlanRepairs` default to 2. `deploymentDiagnosticCharacters` defaults to 6000; Docker build logs are retained in the compute work directory and the error tail is returned for repair.

SDK 3.65.0 and WorkManagement Contracts 3.24.0 are the dependencies for agent 1.11.0. An expired timed instance may receive one additional replacement after switching to `computeLifetimeSeconds: 0`, even if earlier failures exhausted the configured replacement budget. This is a durable, one-time policy transition: it does not reset counters, revive disabled retries (`maximumComputeReplacements: 0`), bypass teardown or grants, or renew on requeue/update. Core attention recovery reopens development blockers and their plan children after the agent update. `maximumDeploymentRepairs` is a budget for one reproducible Docker build or health-check failure; if a repair exposes a different failure, it begins its own configured budget. Identical repeated failures remain bounded. Owner-facing blocker messages summarize the first failed check in Markdown; raw test output and log paths remain in retained technical diagnostics.


## Completion and interruption recovery (1.8.4)

`SoftwareDeveloperAgent.ReadOutcomeAsync` accepts an explicit empty `changedFiles` array when
retained work already satisfies the current ticket. A nonempty summary and fresh, named validation
results are still required, and failed checks still block completion. Missing/null fields and malformed
JSON produce specific completion-report errors. UTF-8 BOMs from file tools are accepted.

`AdvanceDirectWorkAsync` saves accepted planned-task evidence in `DeploymentState.PlanCompletion`
only after uploading its source snapshot. Publication uses the saved task identity and revision;
the publication result is saved before reporting task completion. A retry resumes these platform
steps without another coding-model run, even in a fresh runtime. Evidence from one task is never
used to finish the next task. Existing 1.8.3 state remains readable.

`SoftwareDeveloperHarness.RunImplementationAsync` checkpoints partial source through the existing
authorized workspace upload after incomplete turns and non-cancellation model failures, before
continuing or surfacing the error. Cancellation does not upload under an expired/revoked lease;
an abrupt process loss can still lose edits since the last completed upload.

The authoring runtime may lack Node. Python static checks do not execute the Node server, and
Docker build/HTTP deployment does not automatically run Node tests. The agent must record these
checks as unexecuted risks. This release does not install Node or change compute authority.

Update Daniel to 1.8.4 using the normal agent update flow, then resume the blocked epic if the update
has not already requeued it. Its saved source, plan, and completed children are reused.

## Actionable blockers (1.8.5)

`SoftwareDeveloperAgent.DevelopmentBlockerMessage` reports the failed step, current error or
first failing check, and a recovery action. Platform exceptions retain their capability and
failure code. `PlanValidationException` distinguishes exhausted task validation from deployment
repair failures. Older deployment evidence is used only for deployment repair-limit reports.
`BlockerExcerpt` bounds owner-facing evidence and redacts common credential forms, URLs, absolute
host paths, and stack traces. No new authority or configuration is requested.

C-Sweet's `AgentTicketFeedback.ReportedReason` preserves these multiline reports in comments;
update the platform as well as Daniel to see evidence and next steps in ticket discussion.
Existing comments are historical records and are not rewritten. Requeue a blocked task after
addressing its reported cause; updating the agent alone does not repair an underlying failure.

## Resumable planning (1.9.0)

`SoftwareDeveloperAgent.PlanDevelopmentAsync` makes one outline request, then one task request
per story. Each request uses at most 4,096 output tokens, or the configured lower
`maxOutputTokens` value. The larger coding output setting does not enlarge planning responses.
Each stage has at most three validation attempts; a correction regenerates only that stage.

`DeploymentState.PlanningDraft` checkpoints the accepted outline and each populated story in
the existing operating-state record, before the next model request. Cancellation or provider
failure leaves earlier stages available on retry. A fully populated draft can become the
immutable `PlanRequest` without another model call. Existing `PlanRequest` records remain
authoritative and are never regenerated.

The outline and partial task lists are internal planning state. The Work board receives the
complete, validated epic/stories/tasks together before repository reservation and coding.
Task generation remains sequential and bounded to 2–8 stories and 48 tasks; coding still runs
one task per durable callback. The final integration Validation and Deployment sequence is
unchanged. This adds no polling loop, subscription, grant, or configuration field.

Update Daniel to 1.9.0 through the normal agent update flow. Unfinished planning resumes from
saved stages; older versions have no partial draft to recover. Requeue a blocked epic if needed.
Smaller requests reduce generation workload, but provider failures can still require a retry.

## Review handoff and runtime validation (1.9.2)

`SoftwareDeveloperAgent.ReviewDeliveryMessage` puts the actual review URL first and explains
local access and expiry. The task's detailed coding outcome remains in `DeploymentState.Outcome`;
it is no longer copied into chat as the delivery summary. `CompletedAsync` sends the saved
handoff using its stable completion key before reporting the final deployment task complete.
Publication still requires a completed provider operation, a current expiry, and a verified
loopback URL. This is a review build: an HTTP response alone does not prove product acceptance.

`DevelopmentBlockerChatMessage` provides a short first-person update with a board link, while
`DevelopmentBlockerMessage` continues to populate the detailed blocker and ticket comments.

`NodeDeploymentValidationScript` runs `npm --offline test` in cached `csweet/node:22` when the
source snapshot contains `package.json`. It requires a nonempty test script, copies source into
the temporary test container, disables network and image pulls, and retains bounded failure
output for the existing repair flow. Tests run from the full source snapshot before the image
build, even when the Dockerfile omits development files. Non-Node projects retain their existing
validation path. Unit tests cannot by themselves prove UI completeness; integration tasks must
exercise actual entry points and feature wiring, followed by human review of the running build.

Verification: `ReviewDeliveryTests` covers URL-first formatting, publication failures, delivery
ordering, restart recovery and preservation of technical evidence. Existing deployment recovery
tests cover failed command outcomes and bounded repairs. Update the agent for future work;
this release does not retroactively repair generated applications or rewrite historical messages.

## Project continuity and planning status (1.11.0)

`EvaluatePersonalTodoClaimAsync` only checks compute prerequisites. The SDK claims the root ticket
and moves it to Doing before `PrepareDevelopmentPlanAsync` invokes the model. Planning checkpoints
still survive cancellation and restart; the full backlog is saved before implementation starts.
Repository preparation uses the saved epic title after planning, without a pre-claim reservation.

`HandleDirectWorkMessageAsync` retains new requests as project intake records. Follow-up fixes select an authorized, actual project; personal epics and repository names are not project identities. Once assigned, the platform uses the project's repository binding, so changing an epic title does not create another repository. Existing prepared work retains its original binding during rollout.

After hiring, an Office availability or project assignment event prepares the developer's Linux workspace when Headquarters identifies one authorized project and an approved Office image. Subsequent project work reuses that workspace. With multiple projects, the individual work assignment identifies which workspace to provision.

## Task delivery and merge choices

Personal plans use a branch per task in the existing project repository. Implemented tasks enter Testing, go to the team's QA when available, and wait for a confirmed merge before completion. Managers can approve one exact task, all task merges in a story, or all task merges in an epic, or review first. Ask Daniel about the current setting or change it through normal dialogue. Story overrides take precedence; QA failures and conflicts still require repair. SDK 3.65.0 and the matching platform migration are required. Upgrade grants include task review, preference management, and durable review-change events.

## Project prerequisite

Declares the shared SDK requiresProject policy. Retains requests through typed project intake, offers authorized setup and membership links, and resumes on durable readiness events. Uses project-scoped compute and the project board for delivery; does not create projects, assign itself, or hire. Task review and scoped merge preferences remain in place.

</details>

---

<div align="center">
  <strong>You bring the requirements. Daniel ships the reviewable diff.</strong>
  <br /><br />
  <a href="#hire-daniel">Hire Daniel</a>
  ·
  <a href="https://github.com/CrosswiredStudios/CSweet.Agent.SoftwareDeveloper/issues">Report an issue</a>
  ·
  <a href="https://ko-fi.com/O7F226H4A2">Support C-Sweet on Ko-fi</a>
</div>

### Producer sprint estimation

The developer accepts the Producer's existing `video-game.production.role-estimate-request.v1`
board coordination protocol for `game-engineer` and `software-developer` assignments. Replies
bind the request fingerprint, board, planning revision, digest and exact candidate item IDs.
Initial estimates use the production specialist kit's documented criterion/dependency sizing
policy; offered capacity is conditional on no competing allocation and available prerequisites.
These proposals do not mark work Ready, approve QA, activate a sprint, or change assignments.
Malformed, cross-board, foreign-role and uncorrelated requests remain blocked. No new grants
or network access are required.

Orchestrated repository publication selects the exact success transition declared by the host: `code-published` for game workflows that require technical review and QA, or `completed` for legacy software workflows. Unsupported policies block before implementation. Host-supplied `dependency-document.v1` evidence carries only the exact manager-accepted work product of a declared dependency. The developer checks its source, immutable revision, and content hash before including it as untrusted design evidence in the coding prompt; it gains no document browsing or editing permission.

Assigned sprint tickets use the SDK's confined snapshot workspace, as personal work already does. Source is downloaded before the coding harness starts, checkpointed during execution, and uploaded before inspection/publication. A broker path is not assumed to exist inside the isolated runtime.

## Assigned coding runtime (1.12.3)

Assigned engineering stages implement and validate code in the authorized snapshot inside the isolated agent runtime. They do not request a separate deployment VM. Deployment flows still require ready compute; assigned publication still requires actual validation and the configured technical review, independent QA and merge stages.

## Review-driven rework (1.12.4)

Assigned coding consumes completed technical-review and QA rejection results from `WorkExecutionAssignment.PriorOutcomes`, with exact commit evidence and bounded findings. The model must compare each finding with the current source and either fix it or provide evidence for a resolved/disputed finding. Prior findings do not waive acceptance criteria. A new attempt removes only its local previous `.csweet/outcome.json` before model execution and requires fresh validation evidence; source edits remain retained.

## Rework that needs no code change (1.13.0)

A rejected or failed review does not always mean the code is wrong. Sometimes every finding is already fixed in the candidate, or the remaining findings cannot be addressed in code at all, for example a measurement that needs a browser, device or network that no role has. Daniel now handles this the way a developer on a human team would:

- Each review finding reaches the coding model with a stable ID (`R1.2`). The completion report answers every ID with `fixed`, `already-resolved`, `disputed` or `needs-decision`, plus evidence.
- If the workspace is unchanged and every finding is `already-resolved` or `disputed`, Daniel **resubmits the unchanged candidate**. He reuses the exact prior publication for the workspace base commit from this item execution, posts the per-finding evidence as a ticket comment, and returns `code-published` so technical review and QA re-examine the same SHA.
- If any finding is `needs-decision` or unanswered, Daniel returns **Blocked with a decision request**. The request names the unchanged candidate, the decisions needed, what is already addressed, and the options (amend or defer criteria, provide tooling, or give code direction). The outcome carries the diagnostic `decision-required:v1`, and no architecture support is requested because nothing needs debugging.
- If a finding is reported as `fixed` but nothing changed, the report is inconsistent and the stage blocks as before.
- With no review to answer, for example in a replacement sprint after an owner scope amendment, unchanged work resubmits the retained candidate when it is known. Daniel remembers each publication in operating state and falls back to his own earlier publication evidence comments. Without a known candidate, he asks the manager to confirm the ticket is already satisfied or to re-scope it.

- If review rejects the same resubmitted build a second time, Daniel stops resubmitting and asks for a tie-break. When the manager retries the stage with a direction, Daniel follows that direction. Retry directions arrive as `manager-direction` assignment evidence.
- For genuine technical failures Daniel asks the team's technical lead for guidance: the Architect, or the Technical Director on game teams.

Decision summaries are bounded to fit the platform's block reason. There are no new capabilities, grants or network access.

## Ticket discussion (1.15.0)

Adds ticket thread reads and directed response requests to the confined coding harness. Questions pause and checkpoint the attempt; replay recovers the retained request. The Producer can resume after the exact teammate replies.

The agent subscribes to `com.csweet.work.item.discussion.changed.v1` and uses grant-governed item,
comment, board and orchestration reads. Ask with `@Full Name: your question` on a team ticket.
Replies use `discussion.reply` and an exact comment/revision correlation; duplicates and stale
requests are ignored. Informational notifications do not trigger automatic conversation loops.
Bounded attention recovery scans the current assigned project for missed requests. The host retains
undelivered notifications while offline; install the matching C-Sweet host update and approve new
manifest permissions. Comments provide context, never execution authority or review approval.

## Hierarchical delivery

The V2 assignment identifies Task, Story, Epic or Release scope. Tasks require an authorized sprint; aggregate reviews require an active delivery plan and do not invent sprint identities. Use the exact assigned branch, commit or artifact revision. Every task requires independent QA, including documents. Managers accept aggregate candidates using current evidence; task completion does not promote to main or authorize deployment.

Model token settings default to 256,000 context-window tokens (maxContextWindowTokens) and 128,000 maximum output tokens (maxOutputTokens). Explicit installation settings override these defaults.

## Certified release build-readiness

SDK 3.65.0 allows the Producer to assign build-readiness to an updated Technical Director or Developer when no Build Release Engineer is available. The assigned agent must advertise `work.execution.build-readiness.v1` and V2 execution. `DeliveryBuildReadiness.ExecuteAsync` requests the configured certified provider build for every exact release repository candidate, returns durable pending build identities, and verifies successful output provenance. It grants no deployment, publication, or independent product approval authority. Existing project, repository and build grants remain required.

## Project compute test delivery

- Discover and include current approved project compute options in assigned implementation guidance.
- Supply runnable browser test packaging (a compatible Dockerfile or dependency-free static index.html) without requiring a certified toolchain.
- Consume Agent SDK 3.65.0 and WorkManagement.Contracts 3.26.0.

Current compute review links are local to the provider machine. Public hosting remains a separate capability. Pending setup and local-link approval preserve durable progress; unknown command outcomes are not automatically repeated.

## Delegation and tracking

SDK 3.65.0 dispatches authenticated delegation before specialist conversation fallback. The manifest requests delegation, work tracking, directory and conversation reads, personal commitments and model interpretation. These declarations require reviewed grants; existing resource permissions and approval rules still apply. The shared SDK owns coordinator reporting and wake recovery.

## Runtime internet and dependencies

The package requests `runtime.internet.public.v1` during normal permission review. Approval supplies public outbound TCP/UDP in the agent VM; declined permission retains restricted operation. The development image supplies Node/npm. Agents may restore project dependencies, generate missing lockfiles, and install portable tools beneath `/run/csweet/workload/tools`; administrator/system installation remains unavailable. Deploy a certified Office development guest before retrying tasks blocked by missing Node or registry access.

## Blocker reports

Version 2.1.2 matches Video Game Engineer 4.0.7 assigned-work progress, checkpoints and comment-based task revisions.
`WorkspaceProgress` reports bounded file-tool activity, command start/exit status, and repeated-command
counts without exposing source, paths, command arguments, or shell output. `AssignedDevelopmentService.ReadCheckpointedOutcomeAsync`
saves final edits before validating the completion report, retaining work even when checks fail.
Load the matching C-Sweet activity UI/host update and upgrade the installed agent to activate this;
already running agents keep their existing code. Preserve/checkpoint active work before replacing a runtime.

Core changes must be mirrored in both agents. The sibling C-Sweet contributor check
`scripts/Test-DeveloperAgentCoreParity.ps1` compares execution source and harness/progress regression
tests while allowing distinct identities and role profiles. Each agent remains independently buildable.

Validation reports begin with a plain-language cause and the help needed to continue. Failed commands,
exit codes, and sanitized diagnostic excerpts follow under Technical details. A connection failure does
not imply denied internet permission or an attempted installation.

See `DevelopmentDiagnostics.FailedValidationSummary` and `MissingToolDecision` for ticket reports,
`DevelopmentDelivery.DevelopmentBlockerChatMessage` for chat summaries, and
`AssignedDevelopmentService.BuildAssignmentPrompt` for model reporting guidance.

## Execution contract (2.0.0)

Execution uses one `work.execution.run` capability and `WorkExecutionAssignment` from SDK/WorkManagement.Contracts 4.0.0. Task and aggregate scopes retain their distinct authority checks within that envelope. Upgrade the platform and executing agents together; no legacy execution adapter remains.

Uses SDK 4.4.1 bounded exact-publication task technical review and repository source hygiene. Install the matching platform broker and trusted Git publisher before upgrading. Existing generated/dependency files require explicit source cleanup; build recipes generate deployable artifacts from pinned dependencies.

## Runtime interruption and preservation

Version 2.1.2 uses SDK 4.4.1 heartbeat transport recovery. "WorkspaceCheckpoint" saves completed source edits and commands before more model/tool work. Checkpoint failure cancels coding. Cancellation and revoked authority still stop uploads; recovery restores the latest completed snapshot, so a hard crash during a tool can still lose that tool's unfinished changes. Assigned and personal development use the same mechanism. These changes require upgrading the installed agent and matching host; existing runtimes retain their loaded code.

## Small tasks and comment revisions

Read current comment history and recheck implementation assumptions before coding or resuming. Add request_ticket_revision with the same pause, checkpoint, authorization and recovery behavior as the Video Game Engineer. Comments can supersede specific implementation guidance, but cannot waive accepted outcomes, criteria, reviews or grants. Substantial changes require linked replacement tickets through governed replanning; a replacement recommendation is not automatic cancellation or execution authority. The original stays blocked until that planning is applied.

## Coding resources and recovery

Coding starts at the host's 4 GiB default. The confined harness estimates project needs
and offers `request_workload_memory`; Headquarters authorizes bounded 8/16 GiB replacements.
Heavy commands save a source checkpoint first. A larger allocation yields the same durable
operation and stops coding until the old VM is fenced and replaced. Subscribe to
`com.csweet.runtime.resources.changed.v1` for a wake hint; the next authorized lease and
workspace read supply current state. No provider, Docker, host, credential or direct resize
access is added. Memory failures require authenticated guest-supervisor evidence.

Validation uses executed command receipts bound to current source. Chaining, pipes and
status masking cannot manufacture a passing report. Missing/stale receipts run again before
publication. Retained source and bounded summaries support restart; metadata and dependency
directories stay out of source snapshots. Browser guidance includes a real root-route
server and multi-stage Docker copy, while gameplay acceptance remains independent QA.

Build against sibling SDK source with `-p:UseLocalCSweetAgentSdk=true`; release checks must
also run with this flag false against the packed SDK version. Node is required for the
real HTTP recipe regression test.

## Validation evidence recovery

Version 2.1.2 distinguishes quoted regex characters from shell operators and retains executed exit codes. Assigned tickets may correct failed completion checks in at most two additional passes, with source checkpoints retained. Personal plans keep their configured repair budget. Use assertion scripts for absence checks; pipelines and status masking do not establish a pass.

## Conventional commits (2.1.3)

Version 2.1.3 uses SDK 5.2.0 and emits bounded, single-line `feat(task): ...` subjects for assigned
implementation, personal implementation and planned-task checkpoints. It does not rewrite existing
commits or change retained publication keys. Video Game Engineer 4.1.4 carries the same core fix.

## Workspace policy denial recovery (2.1.2)

Denied shell commands return `workspace.command.policy_denied` with safe recovery guidance to the model. They never launch a process, receive a fabricated exit code, or count as executed validation. Three consecutive denials stop implementation with an operational blocker and preserve source checkpoints; permitted work resets that count. Existing protected paths and grants remain unchanged. Missing browser/device measurements must be reported explicitly or referred for a ticket revision, never fabricated. Upgrade through the published release and Installed Agents flow.

## Small-ticket execution and gateway recovery (2.1.7)

The confined execute_workspace_commands tool runs up to eight ordered standalone commands in one model turn. Each command retains its own exit code and validation receipt, checkpoints source before the next command, and stops the batch at its first failure or policy denial. File tools omit the implicit UTF-8 BOM. Gateway interruptions get two fresh-session recovery attempts from retained files; idempotent checkpoint uploads also receive bounded transport retry. Exhaustion is a retryable runtime.transport result for assigned work, while permission, cancellation and acceptance boundaries remain enforced. Install this version through published releases and Installed Agents before retrying retained work.

## Planned execution and progress checkpoints (2.1.11)

DevelopmentWorkflow retains a three-to-five-step acceptance-linked plan for assigned and personal tickets. Initial file inspection is allowed before the plan; editing and shell execution require a plan. The current assignment and executed validation remain authoritative.

Progress reviews run automatically after eight workspace operations. New relevant file inspection, source changes and novel command/check results count as useful progress. A parallel batch can cross a review boundary without rejected calls. The optional review_execution_progress tool updates the next action; it is not an admission gate. Slow model responses never constitute a stall.

Repeated inspections or unchanged checks trigger a focused checkpoint and up to two fresh model sessions in the same callback before bounded platform retry. Completed edits are preserved and novelty evidence remains available. Infrastructure handoffs retain the plan and exact resource recovery action; neither a todo update nor a skipped check satisfies runtime acceptance.

PreparedBrowserRuntime discovers Chromium in the certified development image cache, exports CHROMIUM_PATH/CHROME_BIN/PLAYWRIGHT_BROWSERS_PATH into the clean shell and advertises the executable to the model. This reuses approved image tooling without changing project dependencies or downloading another browser. Missing image tooling remains an explicit infrastructure gap.

Core parity, standalone package tests, technical review and independent QA remain required. No grants, token budgets or ticket deadlines change. The platform recognizes development.progress and development.infrastructure as explicit operational failures and honors its bounded retry budget before repeated-issue escalation.

After two automatic review windows, PlannedVerification runs at most two existing npm verification scripts explicitly named in the short plan. It does not execute deployment/publish commands, invent checks, or rerun fresh script/alias receipts. Every actual command records its result and checkpoints before the next; the first failure stops that batch and is returned to the model for a focused repair. Executing a check never approves acceptance or removes review/QA.

Successful dependency restoration invalidates previous validation receipts even when source/lock bytes do not change. The next planned check runs against restored runtime inputs; missing-module failures and earlier passes are not reused as current proof.

## Sprint execution improvements (2.1.12)

- Match Video Game Engineer 4.1.13's checkpoint-preserving, bounded MCP 500 recovery.
- Add the reusable real-Chromium smoke helper, current-source browser-evidence gate, and retained screenshots without project dependency installation.
- Deduplicate assignment text and remove contradictory missing-runtime guidance, retaining accepted criteria and independent reviews.

Core parity is verified with Adrian; identities and package versions remain independent. Apply through the normal Installed Agents update flow.

## Update-source repair (2.1.13)

Resolve committed merge-conflict markers and restore the complete developer core, supporting files, historical notes and regression tests from the retained execution branch. Preserve the MCP recovery, real-browser evidence and context improvements. Publish this corrected source before fetching updates in Installed Agents.

### Coding history and incomplete output

The agent keeps the assignment and the two most recent exchanges intact. For older completed
exchanges with substantial reasoning, it keeps the visible response and bounded tool results,
including source excerpts. Active calls and their matching results stay together. As the input
budget fills, older tool output is abbreviated and older tool groups can be evicted.
The workspace and current validation receipts determine what can be submitted.

On incomplete output or a sustained exact loop in streamed reasoning, checkpointed coding
work can resume once in a fresh session within the existing turn budget. The agent saves the
workspace and recovery allowance before continuing. A repeat stops the attempt with a diagnostic
and the assigned workspace checkpoint. After fixing any provider issue, authorize a new attempt
on the same assignment to reuse the saved work. Token settings are unchanged.

Set `CSWEET_RECOVERY_URL` and `CSWEET_RECOVERY_MODEL` to test the first recovery decision
against an OpenAI-compatible endpoint. The synthetic fixture allows only source inspection
for the live decision. The interruption and subsequent validation steps are scripted.

## CI dependency fallback

GitHub Actions uses the pinned SDK and WorkManagement.Contracts versions from NuGet when available.
An unpublished version is packed from its reviewed full commit in `build/ci-dependencies.json`.
Update that commit pin together with any SDK or contracts dependency bump; CI rejects mismatched versions.
Packages stay local to the job and are never pushed to NuGet. The job summary and dependency-provenance
artifact record origins, source commits and SHA-256 hashes. Private source repositories require the optional
`CSWEET_DEPENDENCY_READ_TOKEN` Actions secret with read access to the dependency repositories.
Run `python3 scripts/test-ci-dependencies.py` for the offline resolver regression tests.

## Action verification on assigned tickets

Projects can supply `csweet-action-contract.json` at the repository root with arrays of allowed `actions` and observable `effects`. An optional `contexts` array names starting states for which the same sequence should produce the same new effects. The project supplies `csweet-action-adapter.mjs`, whose `create(context)` returns an isolated instance with `act(action)` and `observe()`. The latter returns an append-only array of effect names from the public behavior. With no declared contexts, the runner calls `create()` once.

The developer uses `record_action_checks` to write ordered rows to `action-checks.json`, including an empty `expectedNew` array when an action should have no effect. The controller supplies `verify-action-checks.mjs`, runs it before publication and retains its receipt. The command `node verify-action-checks.mjs` reproduces the checks from a checkout. The receipt includes the adapter digest, bounded adapter source and measured rows from each context. A failed submission receives one correction per assigned attempt.

Assigned development uses the optional platform memory query and write capabilities to recall a relevant employee verification lesson and record the checkpoint of a successful dispatcher challenge. Publication verifies the current candidate independently.

## Project pipelines (2.8.0)

Use shared SDK guidance for automated builds, last healthy Development versions and independent review of pinned QA candidates.

## Git history in [version 2.11.0](releases/2.11.0.md)

Use `git_blame` to trace assigned lines to their last edit and `git_show` to inspect the commit message, first-parent patch and accessible tickets. Both tools use the read-only `git.history.read.v1` capability in Agent SDK 5.72.0. History provides context only. It grants no approval or write access.
