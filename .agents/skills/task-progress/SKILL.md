---
name: task-progress
description: Shared procedure for the explicit task-progress skill. View status, discuss choices, plan, run work, verify it independently or guide a manual review from a document. Read when the user's task-progress entry routes here.
---

# task-progress

The one shared procedure behind every agent's `task-progress` entry. The checklist format belongs to
[checklist-round](../checklist-round/SKILL.md), report writes to
[task-progress-report](../task-progress-report/SKILL.md), and where an item lives, what to evaluate,
what qualifies and how an item's checklist is shaped to
[agent-executable-items](../../../../.agents/skills/agent-executable-items/SKILL.md).
This file sequences them. Read the scope's own source documents for its goals, questions and
verification, including when TaskProgress itself is the scope. Consult the design of this workflow
(Task ID `checklist-acceptance-chain`) only when changing its rules.

The user sets the goal and judges the result, including whether a miss calls for a redo or a
change of goal. The agent handles the intervening work, reserving user choices for the user.
`discuss` lets the user take up those choices independently of execution.

## Scope

Use the named project or the project this session works in. For `discuss` and `accept --manual`,
documents work even outside a registered project. Report-based commands use the
`report.json` `scope_id` registered in `task-progress.exe scope list`. This skill lives in
TaskProgress; that never makes TaskProgress the scope. Resolve `task-progress.exe` from the
TaskProgress repository (`Build/win-x64/task-progress.exe`). Before calling it follow
[CLI execution context](../../../Documentation/ReportCliUsage.md#cli-執行環境).

The skill and the CLI share a name, so write each in its own form: the skill as its invocation
(`/task-progress plan`), the CLI as `task-progress.exe`.

## Commands

The verbs are the same for every agent; how they are typed is in § Agent specifics. `<target>` is a
card or child item of the scope (§ Resolve the target). A `source` can be a target, file or section.

| Form | Does |
|---|---|
| (none) | Same as `auto`: evaluate, do the direct work, execute and accept (user, 2026-10-23) |
| `status [target]` | Read-only inventory of verifiable items, open questions and unfinished work |
| `discuss [source] [--limit N]` | Link or open the corresponding `.decisions` file. Guide one batch of questions only where there is no such file |
| `plan [target]` | Plan the range against its goal (§ Plan against the goal): the scope yields cards, a card yields items; list direct work and settle Next; run nothing. An item: report its `derived_state` and the command that acts on it, or settle an unclear item with a decision question or in the conversation; change nothing else |
| `plan all` | A shallow pass over every registered scope (§ Plan all scopes); the only form that crosses scopes |
| `<target>` | Same as `auto <target>`: a card narrows all of it to that card, an item skips evaluation and executes then accepts that item |
| `<instruction>` | Check for existing work (§ Settle the goal first); write and execute only a new instruction as an item |
| `run [target]` | Execution queue; a card narrows it to that card's items, an item to that item |
| `accept [target] [--limit N]` | Independently verify one batch of Report items in the acceptance queue |
| `accept --manual [source] [--limit N]` | Review a document, section, card or item with the user. Link or open any corresponding Checklist |
| `auto [target]` | Evaluate, do the direct work, execute and accept; a card narrows all of it to that card, an item skips evaluation and executes then accepts that item |

Match a named verb before interpreting a target or instruction. Only `plan` takes `all`. Only
`discuss` and both forms of `accept` take `--limit`. Only `accept` takes `--manual`. Parse options
before target lookup and reject unsupported or repeated flags before acting.

Route `accept --manual` directly to § One batch and [document review](references/manual-acceptance.md)
before any Report or queue lookup. A leading `manual` on an instruction still selects the
verification method for new work.

For `discuss`, start at § Discussion before loading any queue. For `status`, use only the lookup
in § Resolve the target, then follow § Status. Neither runs evaluation, creates or claims work,
changes Next, starts execution or acceptance, or writes a checklist.

### Discussion

Resolve the requested source or the current task. Accept a decision file or link directly.
For a card or item, use only the lookup in § Resolve the target. For a document or section,
follow its task ID and source links. Without a target or active task, use the current project.
If the source is ambiguous, offer the candidates. Never turn a lookup miss into an instruction.

**Check for a decision file first.** Use the explicit file or page, the relevant Report item's
`document_ref` of kind `decision` (owning `scope_id` and `task` or `stem`), a linked file, or
`decisions/<task-id>.decisions` for the task. A file for unrelated work has no effect.

- For each matching file, [give the user the original link or open the side pane](../taskprogress-capabilities/SKILL.md#existing-document-handoff)
  once. Leave the questions and answers there. Never use `decisions request`, answer on the
  user's behalf, or repeat those questions in chat. If this covers the target, stop here,
  even with `--limit`. A broken reference is a blocker for that part, not permission to
  recreate the questions.
- For a mixed range, apply § One batch only to distinct topics without a corresponding file.
  Report their counts separately from the links. Never create a `.decisions` file for `discuss`.

**Questions without a file.** Use the current discussion, relevant plan sections, handoff
Open decisions and any available Report references. Apply the question criteria and ordering
in § Status without requiring a Report. Preview this batch one line per question, with the
total pending and the number outside it. If empty, report zero and stop.

1. Present one question with the situation, options, consequences and a reasoned recommendation.
   Wait for the user's choice. Stay on the same question for objections or follow-ups.
   A tentative view or silence leaves it open. A skip uses one slot and remains pending.
2. On an explicit choice, recheck the owning prose before recording the decision there.
   Never overwrite another session's changes. If there is no writable owner, summarize the
   choice in this conversation and distinguish it from a saved answer. Leave disputes to
   their existing adjudication procedure.
3. Refresh after each choice or skip. Omit settled or obsolete questions, including choices
   already made in this conversation. Never repeat a skip during the same batch. On the next
   invocation check the sources again. A decision never starts implementation by itself.

### One batch (`discuss` and `accept`)

Each invocation defaults to **5**. Honor a trailing `--limit N` or an explicit request such as
「這次只處理 3 項」 for this batch only. Strip the override before target lookup. A bare ID remains a
target. If `--limit` lacks a value, the value is not a positive integer or requests conflict,
show the syntax and stop before any write. Never store the override.

Count each distinct entry once per batch. Follow-ups on the same entry use no additional slots.

| Command | One entry |
|---|---|
| `discuss` | One question discussed in chat. Decision file handoffs use no slots |
| `accept` | One eligible Report item, including all its acceptance checks |
| `accept --manual` | One documented outcome presented for the user's judgment. Checklist handoffs use no slots |

Stop at the limit, on user pause or when no further eligible entries remain. Never start the next batch
automatically. Re-read the same range at the end and report outcomes one per line, how many were
handled and **how many still await that action**, including zero. Count from current state even
after skips, conflicts or changed dependencies.

### Status

Read `report get` (`derived_state`, `next_effective`), the relevant checklists and the scope's
`decisions/*.decisions` for the requested range. Follow relevant Report and handoff Open decisions
links to the actual plan questions. Check each question against its current answer, including
decisions recorded inline. Deduplicate by source and decision ID (or section and question for
prose), merging pointers to the same choice. A whole-file binding cannot identify one question.
For an item target include only its questions. Use Next, priority and Report order within the
range, with prerequisite questions before dependent ones and source order to break ties.

For all three commands (`status`, `discuss`, `accept`), show zero only for a verified empty set.
If a required source cannot be read, name it and mark the affected totals incomplete.

`status` is read-only. Show all three sections with counts, even when empty, one line per entry
with a short label and stable reference. Use each entry once. Do not apply the batch limit.

1. **可驗證項目** — `awaiting_acceptance` items (他驗), items with ready Checklist checks
   (使用者), and uncovered acceptance conditions in the target's referenced documents
   (`accept --manual`). For `awaiting_user` use the checklist `load` snapshot. Require
   `untaggedComplete` and `acceptanceComplete`. Count `isManual` checks whose `effectiveStatus`
   is not `passed` and include the count and Checklist link on that item's line.
2. **需要決策的問題** — one line per unresolved user choice, including disputes that need a ruling.
   Name the work it blocks when known. Omit settled choices and questions a measurement can settle.
3. **尚未完成的任務** — remaining active work, with state and blocker or next action. Include
   confirmed decisions still to implement, matched to existing work when possible. Exclude
   finished, retired and archived work. A decision-only row is represented by its questions.

### Plan all scopes

`all` after `plan` names every scope in `task-progress.exe scope list`, never a card; no other verb
takes it. Take the scopes one at a time and keep each pass shallow: compare the scope's goal with its
cards, record the gaps and retirement candidates as § Plan against the goal says, and settle that
scope's Next; break cards into items only in a range the user names. A
scope whose folder or report cannot be read, or whose repository has another session's uncommitted
changes in its `report.json`, `decisions/` or `checklists/`, is skipped and named with the reason.
Commit each scope's writes in its own repository, by path. End with one report: a section per
scope in the § Queues and sessions report shape, then the scopes with nothing to do and the skipped
ones.

### Settle the goal first

For a request to create a card or child item, first follow
[task-progress-report § Check for existing cards and items before creating](../task-progress-report/SKILL.md#check-for-existing-cards-and-items-before-creating).
Only new work continues to goal settlement below.

Before creating any card or item, the range needs a goal the user confirmed: the project goal
(`plan.md`) for a scope; for a card, the document section its `goal_ref` binds
([task-progress-report § Bind a card's goal](../task-progress-report/SKILL.md#bind-a-cards-goal-goal_ref)).
A card without `goal_ref` has no confirmed goal; an item checklist's opening prose is that item's
outcome, never the card's goal. When the goal exists, cite it and do not ask again.

When it is missing or unconfirmed, settle it with the user before creating work. A wrong goal wastes
every step after it, so clarify:

- the real intent: the problem to solve and why now; when the instruction names a method, ask what
  it should achieve;
- what done looks like, observable, which becomes the acceptance conditions;
- what is out of scope;
- whether the goal itself is right: an existing mechanism already does it, a smaller change reaches
  the same intent, or it treats a symptom. Say so in your first reply, with the evidence and the
  alternative.

Look up what the repository, report or tools can tell you instead of asking it. Ask one question at
a time with your recommended answer and wait for the reply; walk the questions in dependency order.
Write the confirmed goal to its place, then create the work. A card's place is a section in the plan
document its work belongs to, or a new document under the scope's `Documentation/` when none fits;
create the card with `goal_ref` bound to that section, before any of its items.

A card found with its goal only in a summary link or in an item checklist's prose is migrated when
its range is planned: bind `goal_ref` to the linked section and drop the link from the summary, or
move the goal from the checklist prose into a document section and bind that.

Light path: when the instruction already states an observable result in one step, skip the goal
questions and the breakdown, and say in the report which steps you skipped and why; the user may ask
for the full flow. That instruction is the item's confirmed outcome, written in its checklist; the
card needs no `goal_ref` for it, and a card created this way stays without one until its range is
planned.

### Plan against the goal

Plan each level the same way — compare the level's goal with what already exists below it:

| Level | Goal | Yields |
|---|---|---|
| Scope | The project goal | Cards, grouped by size and kind; any work the project needs, not only code |
| Card | The card goal | Items: a missing step becomes an item, a pending item that serves no step becomes a retirement candidate |
| Item | The item's outcome | Execution and acceptance only |

- Work the confirmed goal requires is created directly, and its card or item names the goal sentence
  it serves. Work you cannot tie to a goal sentence would extend or change the goal: make it a
  decision question for the user. How to find gaps in a domain (for example, candidate UX modules)
  belongs to that domain's skill; follow it and sort its findings here.
- A retirement candidate is a decision question: the user confirms before an item leaves the queue. On confirmation, retire it as `obsolete` with its replacement or `discontinued` with the reason ([task-progress-report § Maintain child items](../task-progress-report/SKILL.md#maintain-child-items)), and record a ruled-out entry in the handoff.
- When the user changes a card's goal, plan that card again: items the new goal does not need become
  retirement candidates, and missing steps become items. Do the same when the card's plan gains or
  changes a rule after its items exist: an item not yet executed gets the checks the change implies,
  and work already done that the change affects becomes a new item.
- Redo the scope-level analysis only when the project goal changes; its result lives on as cards.
  Estimate resources or skills only when the estimate would change a decision the user makes.

### Resolve the target

Read `report get` for the scope. The argument is a target when it is, in this order: a card or item
ID; a pasted item reference `<scope-id> › <task-id> › <item-id>`; a card or item title matched
exactly, ignoring case and surrounding spaces. Several exact matches (one title on two cards) list
the candidates with their IDs and stop. On a partial title match list the candidates and stop.
An unmatched target after a named verb stops with a lookup error. Only text supplied without a
verb and with no match can become a new instruction.

Evaluating a card reads the same sources as evaluating the scope, but creates only items whose work
belongs to that card; findings for other cards are named in the report with the command that starts
them, not created. Pick each new item's verification by § Verification and its checklist.

Evaluation never ends at a stop. A decision question it raises is answered on the spot when
[agent-executable-items § Evaluate a scope](../../../../.agents/skills/agent-executable-items/SKILL.md#evaluate-a-scope)
puts it outside the four kinds only the user answers (a name, a specification change, a product preference, an irreversible action): record the recommendation as the answer through `decisions request`
(`confirm`, the recommended `option_id`, `reason` 「採建議，未經使用者確認」) and continue; the
report names every answer taken this way so the user can overturn it on the decisions page. Other
questions wait for the user. Before sorting anything, read the scope's decisions files for answers
already given whose consequences are not yet in the plan, handoff or items, and act on those first.

Every evaluation ends by settling the scope's Next marker. `report get` returns `next` as stored and
`next_effective`, the marker while it is effective (null otherwise); nothing derives a Next unless
an agent asks. An effective marker is never replaced, whoever set it; an item awaiting the user or
acceptance is still effective. A marker on an item someone is working on (`in_progress`) is left
stored: it is the Next again if the work is released. When the marker is absent or its item is
`done` or `waiting` (a waiting item's progress depends on what it waits on, so it cannot be pushed
from here), `task-progress.exe report next <scope> --actor <you> [--task <card>]` writes the rule's
choice and refuses to replace an effective or in-progress marker; use `next.set` instead when your
judgment picks a different item. Either way choose within the command's range —
the target card when one is named, otherwise the scope — the first unfinished item that waits on
nobody, by priority then card order; write it with
`{"op": "next.set", "task_id": …, "item_id": …}` and say 「Next 已設為 …」 in the report. Never
look outside the range for a Next. Executing an item does not make it the Next; when the user says
to set, clear or keep the marker, do exactly that.

When nothing in the range can proceed, the evaluation still moves its first item by priority, by
what holds it: a choice the user has not made becomes a decision question bound to that item
(answered on the spot when outside the four user-only kinds, as above); an item awaiting the user names the checklist they
tick; an item waiting on another scope names the invocation that starts that work there. It never
takes work from outside the range.

A direction too unclear for a decision question — a preference, a goal the item does not state — is
settled with the user in the conversation as § Settle the goal first says, and written into the item.

A leading `self`, `manual`, `cross` or `cross manual` forces the verification of the items it
creates; otherwise choose per item by the criteria below and report each choice with its reason.

When the user uses an old phrase (「請繼續發展任務」, 「請評估 <scope> 並建立可執行項目」,
「請執行 <scope> report 的可執行項目」, 「寫成可執行項目」), no agent starts anything: reply with the
matching invocation. Editing an existing checklist or report on request
follows those documents' own rules and starts no flow.

## Verification and its checklist

| Choice | Checklist | Sessions |
|---|---|---|
| `self` | untagged checks only | 1 |
| `manual` | untagged + `[manual]` | 1, plus the user |
| `cross` | untagged + `[acceptance]` | 2: executor (may be the creator), acceptor |
| `cross manual` | all three | 2, plus the user |

Choose: a check that needs one of the four reasons in
[agent-work-route § Hand verification over](../../../../.agents/skills/agent-work-route/SKILL.md#hand-verification-over-when-the-project-opts-in)
(input-method composition, an OS-native control, physical device feel, a product preference) → add
`manual`, while appearance the agent can capture stays an untagged check with evidence; a requirement easy
to misread (deriving implementation from a spec, changing a published spec, design data, cases or
code) → add `cross`; otherwise `self`. Work nobody reads back is direct work (§ Direct work); work
the user wants to follow without verification stages is an unbound item (§ Unbound items).

A card whose goal the user judges ends with a close-out item: a checklist of `[manual]` checks only,
comparing the card's whole result with its goal, bound to an item that waits on the card's work
items. It becomes the user's turn after § Close-out review. It is the user's try-out list, not a
restatement of acceptance conditions: each check says what this card added or changed, where to try
it (its `Action` links the page), and what the user should see; the checks that stay `[manual]` are
the four reasons in
[agent-work-route § Hand verification over](../../../../.agents/skills/agent-work-route/SKILL.md#hand-verification-over-when-the-project-opts-in),
and this one file holds every page's remaining checks for the card.

To have the user confirm something midway, check what kind it is: a result ("is this colour right
before I apply it to ten pages?") is a `[manual]` check on that intermediate item, and items waiting
on it proceed unless their wait is strict; a choice ("A or B?") is a decision question.

Write one checklist per item, bound with `document_ref`, shaped as
[checklist-round § Tagged checks](../checklist-round/SKILL.md#tagged-checks) prescribes (untagged
work items first, `[acceptance]` conditions from the original requirement with their spec citations,
`[manual]` drafts, no `Depends on` on tagged work items). Commit the checklist and the binding before
anyone executes, even this session.

## Execute (`run`, and the instruction form)

1. Claim: `item.update` `status: in_progress` with your session identity.
2. Do the work. Tick untagged checks in the file by checklist-round's marker rules. For an item with
   `[acceptance]`, every commit message carries the item ID. Log what you learn in the card's
   experience record as you go ([task-progress-report § Keep a card's experience record](../task-progress-report/SKILL.md#keep-a-cards-experience-record)).
   When the work drifts from the spec, fix it in place; when the spec or the goal itself is wrong,
   stop instead of patching until it passes
   ([agent-work-route](../../../../.agents/skills/agent-work-route/SKILL.md#separate-a-wrong-implementation-from-a-wrong-spec)):
   a wrong goal goes back to § Settle the goal first, a wrong spec is rewritten before you resume.
   When the work replaces a rule's wording, grep the whole file set for the old term and its
   synonyms (not only the sentence you were pointed at) before you release; a sentence left behind
   is the most common acceptance failure.
3. For `manual`, complete the `[manual]` drafts (links that answer, steps). Hand the user the
   [existing Checklist](references/manual-acceptance.md#existing-checklist). Preserve chat feedback
   in the reply. Follow [tagged result permissions](../checklist-round/SKILL.md#recording-tagged-results).
4. `task-progress.exe checklist validate <file>`, release
   (`{"op": "item.event", "task_id": "<card>", "item_id": "<item>", "event": "released"}`), then
   commit the work and the release's `report.json` change together, so an interruption never leaves
   only one of them saved.
5. An item with `[acceptance]` now shows 待他驗: hand it to an independent acceptance context
   (§ Independent acceptance). This context executed it and must not accept it, under any session
   ID.

Needs-fix items (an `[acceptance]` failed as 實作不符, or the user failed a `[manual]`): claim, fix,
release, commit with the item ID. Do not add work items for a fix whose `Expect` is unchanged. The
release voids every tagged pass recorded before it, so the acceptor and the user re-verify those as
well; nothing needs marking by hand.

### Recover a stale claim

A `run` candidate claimed by a session that has ended, whose work is committed but never released
(typically `needs_fix` with the fix already in `git log --grep <item-id>`, committed after the
failing result's `Recorded` time), needs only the release. Check that no uncommitted change touches
its paths, tell the user what you found, and on their yes release it with `"claim": "recover"`. This
records no takeover, so you are not its executor. Unfinished work is not a recovery: ask for a
takeover as task-progress-report's claim rule says. In `awaiting_acceptance` or `done` a stale claim
blocks nothing; leave it, because a release there would void the passes recorded since.

Conditions-to-revise items (an `[acceptance]` failed as 條件不符) belong to the author: if you agree,
revise the `[acceptance]` text and commit with the item ID and 「條件修訂」; if you disagree, record
`{"op": "item.event", …, "event": "disputed", "note": "<why>"}`. The acceptor who raised it never
revises it.

### Outside deliveries

An item that waits for something only someone outside the project can deliver (an artist's texture,
a vendor's file) says in its title or checklist which delivery and where it lands; it has no
`waits_for`, because no Report item tracks the delivery. When `run` or `auto` reaches it, check
whether the delivery is there: if it is, do the work and verify it; if not, leave the item untouched
and name it in the report as waiting for that delivery.

### Unbound items

An ordinary work item tracked by hand has no checklist verification stages. Its specification
can still be reviewed with `accept --manual`.
Exclude decision-only rows (§ Queues and sessions) before taking unbound work.

1. `run` and `auto` take it in the same order as bound items, by its derived state (`not_started`,
   or `in_progress` not claimed by another session); plain `accept` never takes it.
2. Claim it, do the work, check the result against the item's title and description, and commit with
   the item ID.
3. Finish with `item.update` `status: done`, never `released`: release sets the status back to
   `planned`, and the item would return to the queue.
4. Evaluation counts it as existing work and never creates another item for it.

## Direct work

An evaluation finding becomes an item only when someone or something will read the record back: it
needs `[acceptance]` or `[manual]`, another item waits on it, it goes to another session, or the user
wants to follow it on the Report. Mechanical work whose commit alone shows the result and that nobody
will follow — moving or renaming files, fixing links — is direct work: no item, no checklist.

- `plan` lists it in the report, each with one sentence the user can hand to an agent.
- `auto` (and the bare form) does it in the evaluating session before executing items, commits each
  piece, and lists what it did in the report; it writes nothing to the Report.

## Close-out review

After a card's last work item is done and before its close-out item reaches the user, the session
whose write finished that work item reviews the card once: its executor, or for an item with
`[acceptance]` the acceptor whose pass completed it. The review is a step of the flow, never an item;
any item it adds joins the close-out item's `waits_for`:

1. Settle every `open` line of the card's experience record: promote it (change the rule or skill,
   or record a 「問題：」 item) or dismiss it with the reason.
2. Compare the result with the card goal: missing work becomes items (or decision questions when it
   would change the goal); work no longer needed becomes retirement candidates.
3. Append the card's metrics line to the experience record.

Skip the review when the card has no experience record and nothing is missing.

## Batches and limits

A session holds only so much. Never shrink the work to finish it: no lowered conditions, skipped
checks or completion reported for unfinished work. For document review resume from the
[document and prior judgments](references/manual-acceptance.md#walk-the-document).
For Report work, when the range is more than one session can
carry, take it in priority batches — the Report is the queue — and stop at a complete state: items
created, questions raised, experience logged, claims released. Report what is done and what remains;
the next session resumes from the Report, not from this conversation.

## Independent acceptance

`[acceptance]` is recorded by an independent acceptance context: one that took no part in creating,
implementing or fixing the item and inherits none of the executor's conversation, reasoning or
expected conclusion. It judges from the original requirement, the committed conditions, the
artifacts and the change history; it may obtain execution facts, test evidence and operating steps;
it ignores any hint that it should pass and never lowers the bar to fit the implementation; it may
fail the work as 實作不符 or 條件不符, recording the grounds.

A new chat, a separate session, or a sub-agent started without the parent's context qualifies (per
tool: § Agent specifics). When the executor starts that sub-agent, the prompt names only the item
and the `accept` command. Staying in the executor's context and switching roles, or only changing
the session ID, does not qualify: the session ID records who wrote a result and lets the CLI refuse
the executor's; it is not independence. The acceptor may keep its own acceptance history and
re-verify the same item's fixes without a fresh context each time.

## Accept (`accept`)

For `--manual`, follow [guided manual acceptance](references/manual-acceptance.md) instead of this section.

Follow § One batch in queue order. Before each item verify `derived_state` from `report get` is
`awaiting_acceptance` and § Independent acceptance holds for that item. If this session created,
started, took over or fixed the item, or revised its conditions, skip it without spending a slot.
For an explicitly targeted item awaiting acceptance that requires another context, use
§ Independent acceptance or give the user the scoped `accept` invocation for a new chat.
An independent acceptor can process the batch sequentially even without child sessions. Count all
items still `awaiting_acceptance` in the range at the end, identifying how many of those need a
different acceptor. Report counts for passed items (including how many now need manual checks),
failed items and incomplete attempts separately. Recheck the resulting state after recording.

For each `[acceptance]` check, after reading the cited spec and
`git log --grep <item-id>`, pipe a UTF-8 message to
`task-progress.exe checklist request --file <checklist>`. That includes checks already `[x]` whose
`load` snapshot shows `"validity": "released"`: they passed before the latest release and count as
pending until recorded again.

```json
{"version":1,"id":"a1","type":"set","actor":"<actor>","sessionId":"<session id>",
 "payload":{"workItemId":2,"checkIndex":1,"status":"failed","observed":"Spec 3.2 rounds half up; code truncates.","reason":"implementation"}}
```

`workItemId` counts from 1; `checkIndex` counts from 0 within that work item. A pass carries no
`observed`; give its grounds in your report. When your pass completes the card's last work item, run
§ Close-out review next. Use
`"reason":"condition"` when the condition itself contradicts the spec. Passing a check that
failed before keeps `"status":"passed"` and adds a `"resolved":"<what changed>"` field (`status`
accepts only `pending`, `passed` and `failed`). The CLI refuses the creator's or an executor's session, results before the
executor's checks pass, `[manual]` before every `[acceptance]` passes, and `[manual]` `[x]` from an
agent; a refusal is a reply with `"type":"error"` while the exit code stays 0, so read `type`.

## Queues and sessions

Read `report get` and act on `derived_state`, for bound and unbound items alike (§ Unbound items):
`run` takes `not_started`, `in_progress` not claimed by another session, `needs_fix` and
`conditions_to_revise` (not those whose condition you raised);
plain `accept` takes `awaiting_acceptance` under § Accept. Keep decision-only rows out of execution even
when projected as `not_started`. This includes `document_ref.kind = decision` and items whose
only purpose is to resolve a linked question. Point unresolved choices to `discuss`.
When a waited item and an item waiting on it both need fixing
(the user failed the waited item's acceptance), fix the waited item first and redo the waiter against
the fixed result. Execution and independent acceptance skip `waiting`, `awaiting_user`,
`awaiting_user_dispute` and `done`. Document review uses no execution or acceptance queue.
Order: the scope's Next item first when it is inside the range and the
queue takes its state, then priority, then card order — the order the Report shows. When execution or independent acceptance
leaves the scope's Next item `done` or `waiting`, evaluate which item in the command's range should
come next (§ Resolve the target) — the derived order is only the default — set it with `next.set`
and give the reason in the report; the user overrides it with a long press. A target narrows the
queue; an item
target in a state the queue does not take is reported with its `derived_state`, never forced.

For document-based handoff and receipt, follow
[agent-work-route § Hand off through the existing item](../../../../.agents/skills/agent-work-route/SKILL.md#hand-off-through-the-existing-item).
Invocation, claims and acceptance follow this skill's own rules.

For several execution items, when this agent can start sessions (§ Agent specifics), group them first, then run
the groups at the same time, each in its own worktree
([WorktreeReportPlan § 已決定](../../../Documentation/WorktreeReportPlan.md#已決定)):

- **Group by what can collide.** Read each candidate's checklist header: `Paths:` (the files or
  folders it changes) and `Needs:` (the shared resources it uses; [checklist-round § Document
  header](../checklist-round/SKILL.md#document-header)). Two items go in the same group, run one
  after the other, when their paths overlap, when both touch the same generated single-file
  artifact (a bundle, a lockfile), or when both name the same shared resource. An item with no
  `Paths:` line is treated as overlapping everything and runs alone, after the groups. Groups
  whose items share nothing run at the same time, one worktree session per group, the branch named
  after the group's first item ID; inside a group the items run in order, a group that another
  group waits on (`waits_for`) runs first.
- **The dispatcher.** The session that runs the command on the main line is the dispatcher: during
  the parallel run it is the only writer of the main-line `report.json`. Before starting a group it
  claims each of the group's items with `item.update` `status: in_progress`, `session`
  `dispatch:<group>` ([task-progress-report § Maintain child items](../task-progress-report/SKILL.md#maintain-child-items)),
  so no other agent takes them. A worktree session writes only its own code, documents and
  checklist; it never writes `report.json` and never rebuilds a generated single-file artifact.
- **Merge, rebuild, record.** When a group finishes, the dispatcher merges its branch into the main
  line in dependency order (the waited group first), rebuilds the single-file artifacts on the main
  line and commits them, then writes that group's execution records into `report.json` in one
  apply (the items' `released` events), and only then do the items with `[acceptance]` go to
  § Independent acceptance; a merge conflict stops the merge and goes back to that group's session
  to resolve on its branch. Deleting the merged worktree ends its claim. The acceptance rules do
  not change.
- **Shared resources.** A resource named in `Needs:` is held by one task at a time, the one the
  dispatcher assigned it to. Unity's Editor and MCP go to that one task only, and only when the
  user has allowed MCP; every other Unity step in the run uses batchmode.

An item with `[acceptance]` goes to an independent acceptance context, never the session that
created it; the dispatcher waits for that acceptance before merging the next group that depends on
it. Without the ability to start sessions, `run` stops after one item and names the next
candidate; `auto` executes everything itself and hands the items with `[acceptance]` to an
independent acceptance context: a sub-agent started without this context when the tool has one,
otherwise listed for the user to accept from a new chat.

For `status`, `discuss` and `accept --manual` use their own reports. End other commands with a short report
including the batch counts for `accept`, the scope's Next (set or kept), items created (verification and reason), decisions answered
by recommendation, direct work listed or done, items executed, accepted or rejected, problems
recorded as 「問題：」 items (AgentsRule § Core contract), and what waits on the user.

## Agent specifics

Every report write on an item whose checklist has `[acceptance]` carries `"actor"` and
`"session_id"`; every checklist write carries `"actor"` and `"sessionId"`.

| Agent | Command syntax | `actor` | Session ID | Starting sessions | Independent acceptance context |
|---|---|---|---|---|---|
| Claude Code | `/task-progress [verb …]` (user-level skill) | `claude` | The SessionStart hook's `session_id`; if none is shown, generate one UUID and reuse it for the session | The Claude desktop app can start sessions; the plain CLI cannot | A new chat or session; or an Agent-tool sub-agent of a non-fork type, which starts without this conversation |
| Codex | An explicit `$task-progress` skill mention | `codex` | The session ID the tool exposes; otherwise one generated UUID for the session | Treat as unavailable until documented | A new chat; or a sub-agent the tool starts without the parent's history, once confirmed for the version in use |
| Antigravity | The tool's own explicit invocation of the `task-progress` skill | `antigravity` | The session ID the tool exposes; otherwise one generated UUID for the session | Treat as unavailable until documented | A new chat; sub-agents count once documented to start without the parent's history |

A sub-agent without a session ID of its own generates one UUID and keeps it for its acceptance
history. No context changes its session ID to pass as another: a new ID does not make the same
context independent (§ Independent acceptance).
