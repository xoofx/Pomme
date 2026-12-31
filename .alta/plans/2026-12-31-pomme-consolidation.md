---
title: Consolidate Pomme for application use
status: in-progress
created: 2026-12-31
summary: Harden the public surface and validate real native consumers before release.
---

## Goal
Make the macOS arm64 bindings predictable to use, safe to own and verifiable.
Do not tag or publish until the user's separate application has exercised Pomme.

## Approach
Keep raw calls allocation-free, test native behavior on both runtimes and
verify the exposed surface independently. Push reviewed increments to main.

## Phases
- [x] 1. Package XML, version coupling, README and badge (`7db9`)
- [ ] 2. SDK and live export checks; repair unresolved bindings (`j3t5`)
- [ ] 3. Typed construction, handles, geometry, strings and reproducible generation
- [ ] 4. Metal ownership, protocol views and typed callbacks
- [ ] 5. Continuous Metal presentation, delegates, accessibility and windows
- [ ] 6. User guide, reviews, CI, consumer checks and reconciliation
