# Session review — Mass of Money N-body (Jun 2026)

Review of agent–user interaction across the project arc. For improving future sessions.

**Transcript:** [90ba2f18](agent-transcripts/90ba2f18-db7e-4463-8288-d7c902de0c8c)

---

## Timeline (phases)

| Phase | Approx. period | Focus | Outcome |
|-------|----------------|-------|---------|
| 1. Repo bootstrap | Early Jun 2026 | Plan, folder structure, gh auth, CUDA 13.3 | ✅ Repo created, reference cloned |
| 2. CUDA sanity | Mid Jun | 2-body / tiled kernel, PTX build | ✅ GPU math works |
| 3. Gamma integration | Mid Jun | VL.NBody.CUDA.dll, NuGet vs file ref, SetRing | ⚠️ Many dependency/wiring iterations |
| 4. Fuse render path | Mid–late Jun | Positions buffer, D3D11 interop, SetData fallback | ✅ Render works via CommandList upload |
| 5. Performance baseline | Late Jun | 50k ~60 fps, 100k ~30 fps (O(N²)) | ✅ Documented |
| 6. Barnes–Hut | Late Jun | Karras scaffold + auto-switch | ❌ Shipped without validation → corner collapse |
| 7. BH fix | 2026-06-26 | Karras `determine_range` fix | ⚠️ Partial — corner collapse remained |
| 8. BH fix #2 | 2026-06-26 | Morton tie-break + `validate_physics.ps1` | ✅ Automated grid test passes N=4096–16384 |

*Exact timestamps per message are in the JSONL transcript; user_info dates span Jun 2026.*

---

## Outcome quality by area

| Area | Quality | Notes |
|------|---------|-------|
| CUDA kernels (all-pairs) | **Good** | Stable, matches reference physics |
| Gamma node API | **Good** | Load bodies, pins, softening, impulses |
| Build pipeline | **Good** | `build_nbody_ptx.ps1` + dotnet Release |
| D3D11 interop | **Partial** | Registers; map fails → silent fallback OK |
| Fuse wiring | **Good** (after docs) | Single link to BufferIn; no ReadBack fan-out |
| Barnes–Hut | **Fixed (automated)** | Grid datasets: duplicate Morton codes broke Karras; CPU sort tie-break |
| Documentation | **Improving** | gamma-integration, error-reports, agent-handoff |
| Git hygiene | **Good** | User-driven commits; agent asked before push early on |

---

## What worked well

1. **Iterative Gamma debugging** with concrete pins (`Init Error`, `Device Info`, `Debug Readback`).
2. **Error reports** (`cuda-d3d11-interop-invalid-context.md`) preserved rollback commits and patch pitfalls.
3. **User domain knowledge** — long-time Gamma user; rejected CPU-only detours correctly.
4. **Explicit build instructions** — scripts path, quit Gamma before DLL rebuild.
5. **Performance benchmarks** from user (50k/100k fps) grounded priorities.

---

## Friction / failures

| Issue | Cause | Mitigation |
|-------|-------|------------|
| NuGet vs file reference confusion | Agent explored packaging before simplest path | Default: `lib\VL.NBody.CUDA.dll` file ref |
| CPU N-body suggestion | Agent caution on integration order | Rule: GPU-only unless user asks |
| Barnes–Hut corner collapse | Karras bug + no validation gate | BH vs all-pairs test before merge |
| Context window pressure | Long integration thread | `docs/agent-handoff.md` + new session |
| Patch edits without permission | Agent modified `.vl` early | Ask before patch changes |
| Interop `Init Error` stale | State not cleared on fallback success | Fixed; document pattern |

---

## Recommendations for next session

1. **Start from:** `docs/agent-handoff.md`, `docs/gamma-integration.md`, latest error report.
2. **After BH retest:** if OK, benchmark 50k/100k fps vs O(N²); if not, compare Debug Readback BH vs all-pairs at N=4096.
3. **Defer:** NuGet packaging, zero-copy interop (working fallback exists).
4. **User check list:** quit Gamma → build → reopen → `Device Info` + visual + optional readback.

---

## Suggested skills (see also `agent-interaction-guide.md`)

| Skill name | Purpose |
|------------|---------|
| `mass-of-money-nbod` | Project context, build, Gamma wiring, file layout |
| `vvvv-gamma-stride-fuse` | Fuse BufferIn, patch pitfalls, GraphicsDevice |
| `cuda-nbody-build` | nvcc 13.3, sm_89, embedded cubin, DLL deploy |
| `barnes-hut-validate` | Karras reference, BH vs all-pairs gate before ship |

---

## Interaction rule guide (summary)

Full version: [`agent-interaction-guide.md`](agent-interaction-guide.md)

- User is experienced Gamma user — skip CPU prototypes.
- Ask before git commit/push unless explicitly requested.
- Ask before editing `gamma/tests/*.vl`.
- Always rebuild PTX + DLL after `.cu` changes; remind to quit Gamma.
- Ship physics changes only after user-visible validation or documented test plan.
- Prefer error reports + handoff docs over long chat memory.
