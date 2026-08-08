# Agent interaction guide — Mass of Money N-body

Rules and conventions for Cursor agents working on this repo with the project owner.

Also follow Schaufler communication rules: label **requirement** | **verified fact** | **technical suggestion**; do not normatively downgrade owner requirements.

---

## Project goals (non-negotiable)

- **GPU CUDA N-body** in **vvvv Gamma 7.3** (also 7.2) for Schaufler *Mass of Money*.
- Large datasets (10k–500k+ bodies), real-time pins: gravity, time scale, softening (+ optional stabilization).
- Fuse renders from `Positions Buffer` (Stride `Buffer<Vector3>`).
- **No CPU-only simulation paths** unless user explicitly requests.
- **File reference** to `lib\VL.NBody.CUDA.dll` until public NuGet is acceptance-tested — do **not** tell students to install NuGet yet.

---

## Environment

| Item | Value |
|------|-------|
| GPU | RTX 4080 Laptop (dev) / RTX 2080 Ti (show); CUDA 13.3; fatbin sm_75+86+89 |
| Gamma | **7.3** validated / **7.2** OK — quit before DLL rebuild |
| DLL | `lib\VL.NBody.CUDA.dll` + `lib\bh_cub_sort.dll` (file reference) |
| Build | `scripts\build_deploy.ps1` (preferred) |
| CUDA 13 | Do **not** use removed `cuD3D11SetDirect3DDevice` |
| Demo CSV | `data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv` |
| Credits | [`CREDITS.md`](../CREDITS.md) — do not overwrite parallel credit work |

---

## Git & commits

- **Only commit when user asks** (this docs-audit task explicitly asks to commit and push).
- Never force-push `master` / `main`.
- Commit message: why, not just what.
- `lib/*.dll` is gitignored — user rebuilds locally.
- Prefer not fighting sibling agents on `CREDITS.md` / tracked Forbes CSV — align references only.

---

## Gamma patch rules

- **Do not edit** `gamma/tests/*.vl` / `gamma/design/*.vl` without permission.
- **One link** from `Positions Buffer` → Fuse `BufferIn` (no fan-out to ReadBack).
- **Do not** wire `Body Count` → `ReadBackVec3` count (startup crash).
- Prefer documenting paths over changing patches.
- Prefer demo patches: `GPU_NBodyGridFiled_StrideFuseTest.vl` / `GPU_NBodyGridFiled_LoadCSV.vl`.
- Document wiring in `docs/gamma-integration.md` when changed.

---

## Physics development gates

| Change | Required before "done" |
|--------|------------------------|
| New kernel / solver path | `build_deploy.ps1` succeeds |
| Barnes–Hut | Run `scripts\validate_physics.ps1`; then Gamma visual |
| Render path | Fuse shows non-zero positions; `Init Error` empty |
| Performance claim | User fps or documented benchmark |
| Stabilization pins | Identity defaults must keep classic Newtonian when unset |

**Automated physics test (no Gamma):**

```powershell
.\scripts\validate_physics.ps1 4096 8192 16384
```

Exit 0 = BH trajectory matches all-pairs on grid datasets. Per-body accel error is high (θ approximation) — compare **centroid / COM**, not maxRelErr.

---

## Documentation expectations

When fixing non-trivial bugs:

1. Add `docs/error-reports/<short-name>.md` (symptom, cause, fix, validation).
2. Update `docs/agent-handoff.md` or topic doc.
3. Note rollback commit if applicable.
4. Keep student-facing [`setup.md`](setup.md) and root [`README.md`](../README.md) aligned on Gamma version, file-ref vs NuGet, and demo CSV path.

---

## Communication style (user preferences)

- Short answers when user asks "very short".
- Teach git/commands when user wants to learn — don't auto-run destructive git.
- Proportional detail; no engagement baiting.
- Use code citations for existing code; markdown links for paths.

---

## Suggested Cursor skills

| Skill | Trigger | Behavior |
|-------|---------|----------|
| **commit-handoff** | User asks to commit | `git status`/`diff`/`log` → commit → update `agent-handoff.md` if state changed |
| **gamma-patch-readonly** | Any Gamma work | Never edit `*.vl` unless user explicitly asks |
| **cuda-rebuild** | After `.cu` / solver change | `build_deploy.ps1`; remind quit Gamma |
| **physics-validate** | Barnes–Hut or solver changes | `scripts\validate_physics.ps1` before declaring done |

Project skills (if installed): `schaufler-gamma-vl`, `schaufler-gamma-cuda-stride`, `schaufler-csv-features`, `schaufler-agent-communication-rules`.

---

## Session start checklist (agent)

1. Read `docs/agent-handoff.md` + relevant error report / research doc.
2. `git log -5` + `git status` (expect `feature/nuget-package` while NuGet is open).
3. Confirm user's immediate goal (fix / feature / docs / commit).
4. Rebuild only if `.cu` or `.cs` changed since last build.

## Session end checklist (agent)

1. Build if code changed.
2. Update handoff/error docs if behavior changed.
3. Commit/push **only if asked**.
4. Give user concrete Gamma test steps (quit → build → reopen → what to observe).
