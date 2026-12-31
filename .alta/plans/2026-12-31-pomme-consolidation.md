---
title: Consolidate Pomme for application use
status: done
created: 2026-12-31
summary: Harden the public surface and validate real native consumers before release.
---

## Goal
Make the macOS arm64 bindings predictable to use, safe to own and verifiable.
Prove the published dependency chain before Pomme 0.1.0. Validate 1.0 separately in the user's application.

## Approach
Keep raw calls allocation-free, test native behavior on both runtimes and
verify the exposed surface independently. Push reviewed increments to main.

## Phases
- [x] 1. Package XML, version coupling, README and badge (`7db9`)
- [x] 2. SDK and live export checks; repair unresolved bindings (`j3t5`)
- [x] 3. Typed construction, handles, geometry, strings and reproducible generation
- [x] 4. Metal ownership, protocol views and typed callbacks
- [x] 5. Continuous Metal presentation, delegates, accessibility and windows
- [x] 6. Publish dependencies; switch Pomme and XenoAtom.Interop to NuGet
- [x] Custom source output paths and NuGet conflict checks
- [x] Typed opaque C references and Core Foundation spans
- [x] Foundation callback checks
- [x] Inherited factories and hosted export verification
- [x] Metal lifetime and release review findings
- [x] 7. User guide, reviews, CI, consumer checks and reconciliation
- [x] 8. Release Pomme 0.1.0 and verify the tag workflow and NuGet downloads
