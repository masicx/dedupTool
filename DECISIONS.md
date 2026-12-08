# Decisions

Keep this short and honest. Bullet points are fine. We read this before we read your code.

## Where the spec was unclear, contradictory, or silent

For each: what the question was, what you decided, what else you considered, and why you chose as you did. If you asked us instead of deciding, say so.
1. Attachment dedup vs. family integrity (Section 3.2 vs Section 3.5)
Deduplicating attachments by sha256 across the whole batch means that if two different emails carry the same PDF (or the same signature logo), one email loses its attachment. This looks like the likely cause of INGEST-4471.
Assumption: attachments are never suppressed on their own; they are suppressed only together with their parent email when that email is suppressed as a duplicate.

1. Global dedup vs. custodian completeness (Section 3.4 vs Section 4)
If dedup is global, suppressing custodian B's copy because custodian A holds the same email leaves B's set incomplete, and the fixed CSV columns give no way to record that B also held it. Which requirement takes precedence?
Assumption: Section 3.3/Section 3.4 (global dedup) win, and I'll flag in DECISIONS.md that Section 4 cannot be fully met with the current load-file format.

1. Definition of "the same email" (Section 3.3)
The spec doesn't say which fields to compare or how to normalize them.
Assumption: match on the UTC instant of sentDate (to the second), normalized from (trimmed, case-insensitive), the set of to recipients (sorted, case-insensitive), subject, and body (line endings and trailing whitespace normalized), plus the set of attachment hashes in the family. Emails with the same fields but different attachments are treated as different emails. Is that acceptable, or should attachments be ignored for matching?

1. Which copy survives
The spec doesn't say which copy to keep (Sent Items vs. Inbox, which custodian, etc.), and this affects DocID and Custodian in the output.
Assumption: keep the copy with the lowest docId (ordinal sort), so the result is independent of input order (Section 6.1).

1. Emails attached to emails (Section 2)
Is an email nested inside another email typed as `email` or `attachment`? If `email`, does Section 3.3 dedup apply to it, and does it carry its own sentDate or the top-level email's date in the load file?
Assumption: nested emails are handled as part of their family (not deduplicated independently) and carry the top-level email's date, per Section 5.

1. Cross-type hash matches (Section 3.1/Section 3.2)
If a file with the same sha256 appears as both `loose` and `attachment`, are they duplicates?
Assumption: no. Dedup applies only within the same document type.

1. Summary line and invalid input (Section 6.3)
Could you confirm the exact format of the one-line summary, and whether "suppressed" should include attachments suppressed along with their parent? For malformed input (duplicate docId, missing parent, unknown docType), should the tool fail with a clear error or skip the bad records?
Assumption: count cascaded attachments as suppressed (so in = out + suppressed), and fail with a clear error on malformed input.

## What I changed and why

- Implemented cross-mailbox email deduplication with a normalized email key.
- Fixed family resolution and attachment SentDate handling.
- Added deterministic sorting and UTC SentDate formatting.
- Added standard CSV escaping for fields containing commas, quotes, or line breaks.
- Added tests for email duplicates, family attachments, deterministic output, UTC dates, and CSV escaping.

## What I didn't get to

Known gaps, things you'd flag in a PR description, tests you know are missing.

- A formal policy for mail subject/body normalization and attachment merging across unrelated families may need business approval.
- Custodian self-contained productions still need a stakeholder decision.
- Malformed and duplicate `docId` handling was added, but the spec does not define whether batches should reject those cases.
- The CLI summary format is implementation text rather than an exact spec-defined template.

## What I'd do next

- Ask the ingest and legal review teams to confirm the email canonicalization fields and custodian behavior.
- Add property-style tests for shuffled document order.
- Add an integration test that runs the sample batch and verifies the exact load file.
- Add explicit handling and tests for nested attachments.

## If you reimplemented in another language

Why, and what you did to make sure the output contract is preserved.

-

## Working with the AI

What it got right, what you had to correct or reject, and anything you'd warn a teammate about.

-
