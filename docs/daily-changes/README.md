---
title: Daily Changes Convention
type: changelog-guide
updated: 2026-12-23
tags:
  - daily-changes
  - workflow
---

# Daily Changes Convention (`daily-changes/`)

Back to [[INDEX|Project Memory Index]].

## Rules
- Create one file per working day: `daily-changes/YYYY-MM-DD.md` (strictly in **English**).
- After completing any task in a chat, append a short entry under that date containing:
  1. **Task Summary** (1–2 sentences)
  2. **Files Changed** (grouped by Client / Server / UI / Config / Docs)
  3. **Build & Audit Verification** (Client errors, Server errors, `.cll` audit / Workshop Delta # if published)
  4. **Follow-ups / Pitfalls Noted** (links to `plans/` or `context/` if updated)
- Add new daily log links to [[INDEX|INDEX]] when creating a new day's file.

## Log Archive
- [[daily-changes/2026-12-23|2026-12-23 — Vault Bootstrap & Delta #27 Audit]]
