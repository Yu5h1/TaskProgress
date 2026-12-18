# Guided review from a document

`accept --manual` is a conversation about the documented result. The agent can be the
executor. The user performs the checks and judges them. Use [One batch](../SKILL.md#one-batch-discuss-and-accept).
No Report, registered scope, CLI, checklist, tag or queue state is required to review a document.
Do not create any of them, change Next, implement fixes or run independent acceptance.

## Find the source

- Use the requested document, link or section (for example `Documentation/Player.md#播放列`).
  With no argument, use the document for the current task or the review already in progress.
  Follow the project's handoff or plan to its relevant specification if needed.
- For a card or item, use [target lookup](../SKILL.md#resolve-the-target) in the existing
  Report and follow its goal, specification and acceptance references. A task ID can also
  identify its owning document directly. If the target itself has a Checklist, route that
  work to [Existing Checklist](#existing-checklist) even if there is no other document.
  Keep to the requested range. When the source is ambiguous, offer the candidates. If it is
  missing, ask for the document or section. Never turn a lookup miss into a work instruction.
- Use explicit acceptance conditions or observable requirements and examples in the approved
  text. Preserve prerequisites, order and thresholds. Give each distinct outcome a short name
  and a source reference (document, section and condition). Merge duplicate descriptions.
  Flag missing criteria or unresolved choices separately. Do not invent a pass condition.

## Existing Checklist

Check for a corresponding Checklist via the request, source links, task context and any
existing checklist binding. A checklist for unrelated work in the same project does not count.

For covered work, [link the original Checklist or open the side pane](../../taskprogress-capabilities/SKILL.md#existing-document-handoff).
If a referenced checklist cannot be located, leave that portion pending and continue with
known document-only conditions.

Leave those checks for the user to operate there. Do not copy, quiz, mark or count them in
the document batch. If the whole target is a Checklist or covered by one, hand it off and stop
without implying completion. For partial coverage, show the link once and guide only the
remaining document conditions. Label totals as document-only.

## Walk the document

1. Start with pending document conditions, how many fit in this batch and how many are outside
   it. Use explicit judgments already available for the same version and conditions in the
   current conversation or the owning acceptance record. Start each batch at the first
   pending condition in source order, including prior skips. If none remain, say so and stop.
2. Show **one** condition with position in batch, a source link, what to open or do, and what
   the user should observe. Ask for their verdict and wait. For example, 「你看到預期的結果嗎？
   可以回覆通過、不通過、跳過或暫停。」 Answer questions on this condition without advancing.
3. A clear chat verdict is enough. A pass settles this condition. For a failure, capture the
   observed difference in the summary, asking for it if unclear. Count it as reviewed and list
   it for correction. Never mark it passed or retry it automatically. A skip uses a slot and
   stays pending. A pause ends the batch. Silence, uncertainty and blocked checks remain
   unjudged. Do not repeat an entry within this batch or test work that depends on a failed step.
4. Stop at the batch limit. Give one line per presented condition and totals for reviewed
   (passed and failed), skipped, and **still awaiting a verdict** in the entire document range.
   Include unresolved, skipped and blocked conditions in the remainder once each. Separate
   failed work from unreviewed work. Never infer that zero unreviewed means all passed.

Keep the summary in this conversation by default. Resume from it for the next batch.
Only claim durable progress when a result actually exists in the owning record. In another
chat, use available evidence or a supplied summary. Revisit conditions whose requirement or
tested version changed. Never require a user to tick a Checklist for a document-only verdict.
