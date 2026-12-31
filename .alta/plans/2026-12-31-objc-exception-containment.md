---
title: Contain Objective-C exceptions in Pomme
status: in-progress
created: 2026-12-31
summary: Protect generated macOS calls on arm64 without steady-state managed allocations.
---

## Problem
An Objective-C throw can unwind through .NET frames. A managed catch is too late.
Keep NSError, managed callback failures and fatal native faults distinct.

## Solution
Catch in typed Objective-C trampolines, copy diagnostics and throw ObjCException only
after returning to .NET. Ship a CoreCLR dylib and a dead-strippable NativeAOT archive.
Missing protection must fail closed. No process-wide hooks or per-call runtime switch.

## Phases
- [x] 1. Implement and test native exception snapshots and managed translation.
- [ ] 2. Generate protected arm64 message and C calls, guard runtime helpers and build native assets.
- [ ] 3. Package and test CoreCLR and static NativeAOT consumption and trimming.
- [ ] 4. Exercise isolated failures, ABI shapes, nested callbacks, concurrency and ownership.
- [ ] 5. Measure allocations, latency and size; verify regeneration, CI, docs and full suite.
