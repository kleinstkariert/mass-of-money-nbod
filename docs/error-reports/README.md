# Error reports

Chronological log of integration failures, root causes, and fixes attempted.

Use this when rolling back to a known-good commit — each report records what broke, why, and what to try next.

| Date | Report | Notes |
|------|--------|-------|
| 2026-06-24 | [cuda-d3d11-interop-invalid-context.md](cuda-d3d11-interop-invalid-context.md) | Interop map/register; CommandList upload fallback |
| 2026-06-26 | [barnes-hut-corner-collapse.md](barnes-hut-corner-collapse.md) | Karras / Morton issues; `validate_physics.ps1` gate |

Current working state (Jul 2026): see [`../agent-handoff.md`](../agent-handoff.md). BH is validated headless; GridField is the recommended large-N path in Gamma.
