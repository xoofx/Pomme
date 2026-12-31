---
title: Exercise Pomme with real macOS applications
status: in-progress
created: 2026-12-31
summary: Run native app samples and assess API usability, performance and the iOS port.
---

## Problem
Unit tests alone do not prove that the bindings compose into a macOS application.

## Solution
Use normal public APIs in standalone .NET 11 samples with deterministic native checks.
Separate interactive requirements from automated checks, and iOS feasibility from verified support.

## Phases
- [x] 1. Exercise Foundation, blocks, JavaScriptCore and Metal with real data.
- [ ] 2. Build an interactive AppKit application with Metal rendering and native controls.
- [ ] 3. Verify both runtimes, document results, readiness and iOS requirements.
