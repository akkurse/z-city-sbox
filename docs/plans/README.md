---
title: Plans Workflow
type: plan-guide
updated: 2026-12-23
tags:
  - plans
  - workflow
---

# Plans Workflow (`plans/`)

Back to [[INDEX|Project Memory Index]].

## Rules for Plans
1. **1 Chat = 1 Task:** Keep every implementation session focused on a single, verifiable task. Do not bundle unrelated features or large refactors into one chat.
2. **Write Before Executing Complex Changes:** Whenever a goal spans multiple files, risks Client/Server boundary leaks, or requires multiple chats, create a concise English plan note in `plans/<topic-slug>.md` and link it from [[INDEX|INDEX]].
3. **Required Plan Sections:**
   - **Goal & Acceptance Criteria**
   - **Affected Files** (explicitly marking Client vs `*.Host.cs`)
   - **Constraints & Risks** (security audit, GPU/Vulkan safety, backups)
   - **Step-by-Step Tasks** (sliced so each step fits comfortably in one chat)
   - **Verification Plan** (`verify_build.cs` Client + Dedicated Server, `.cll` leak check, live test)
4. **Close the Loop:** When a plan item finishes, update its status here and log the completed work in `daily-changes/YYYY-MM-DD.md`.

## Active Plans
- [[plans/backlog-and-open-issues|Backlog & Open Issues]]
