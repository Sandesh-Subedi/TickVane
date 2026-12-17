# ADR-0001: Target .NET 10 (LTS) instead of .NET 9

**Status:** Accepted · 2026-12-16

## Context
The original plan was to use .NET 9. .NET 9 is a Standard Term Support release, and its support ended on **November 10, 2026**, so it no longer gets security patches. A commercial product can't run on an unpatched runtime.

## Decision
Target `net10.0`, the Long Term Support release (supported through November 2028). Pin the SDK in `global.json` with `rollForward: latestFeature`.

## Consequences
Every API we use is available. Plan the next upgrade (.NET 12 LTS) before November 2028; .NET 11 (STS) is optional.
