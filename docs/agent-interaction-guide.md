# Agent interaction guide — Mass of Money N-body

Rules and conventions for Cursor agents working on this repo with the project owner.

---

## Project goals (non-negotiable)

- **GPU CUDA N-body** in **vvvv Gamma 7.2** for Schaufler *Mass of Money*.
- Large datasets (10k–500k+ bodies), real-time pins: gravity, time scale, impulses, softening.
- Fuse renders from `Positions Buffer` (Stride `Buffer<Vector3>`).
- **No CPU-only simulation paths** unless user explicitly requests.

---

## Environment

| Item | Value |
|------|-------|
| GPU | RTX 4080 Laptop, CUDA 13.3, sm_89 |
| Gamma | 7.2 — quit before DLL rebuild |
| DLL | `lib\VL.NBody.CUDA.dll` (file reference in patch) |
| Build | `scripts\build_nbody_ptx.ps1` then `dotnet build src\VL.NBody.CUDA\VL.NBody.CUDA.csproj -c Release` |
| CUDA 13 | Do **not** use removed `cuD3D11SetDirect3DDevice` |

---

## Git & commits

- **Only commit when user asks** (or session explicitly says "commit and push").
- **On commit:** update `docs/agent-handoff.md` + append phase to `docs/session-review-2026-06.md` (or current month file).
- Never force-push `master`.
- Commit message: why, not just what.
- `lib/*.dll` is gitignored — user rebuilds locally.

---

## Gamma patch rules

- **Do not edit** `gamma/tests/*.vl` without permission.
- **One link** from `Positions Buffer` → Fuse `BufferIn` (no fan-out to ReadBack).
- **Do not** wire `Body Count` → `ReadBackVec3` count (startup crash).
- Document wiring in `docs/gamma-integration.md` when changed.

---

## Physics development gates

| Change | Required before "done" |
|--------|------------------------|
| New kernel / solver path | PTX + DLL build succeeds |
| Barnes–Hut | Run `scripts\validate_physics.ps1` (grid N≥4096); then Gamma visual |
| Render path | Fuse shows non-zero positions; `Init Error` empty |
| Performance claim | User fps or documented benchmark |

**Automated physics test (no Gamma):**

```powershell
scripts\validate_physics.ps1 4096 8192 16384
```

Exit 0 = BH trajectory matches all-pairs on grid datasets (120 steps). Per-body accel error is high (θ approximation) — compare **centroid delta**, not maxRelErr.

**Gamma patch:** `gamma/tests/GPU_StrideFuseTest.vl` has `Average` on readback positions — if centroid drifts toward a corner under `barnes-hut`, physics is still wrong. Agents **must not edit the patch** unless asked; cannot read IOBox values without running Gamma.

---

## Documentation expectations

When fixing non-trivial bugs:

1. Add `docs/error-reports/<short-name>.md` (symptom, cause, fix, validation).
2. Update `docs/agent-handoff.md` or topic doc (`barnes-hut.md`, `gamma-integration.md`).
3. Note rollback commit if applicable.

---

## Communication style (user preferences)

- Short answers when user asks "very short".
- Teach git/commands when user wants to learn — don't auto-run destructive git.
- Proportional detail; no engagement baiting.
- Use code citations for existing code; markdown links for paths.

---

## Suggested Cursor skills (general — any project call)

| Skill | Trigger | Behavior |
|-------|---------|----------|
| **commit-handoff** | User asks to commit | `git status`/`diff`/`log` → commit → update `agent-handoff.md` + session review |
| **gamma-patch-readonly** | Any Gamma work | Never edit `*.vl` unless user explicitly asks |
| **cuda-rebuild** | After `.cu` / solver change | Run `build_nbody_ptx.ps1` + `dotnet build -c Release`; remind quit Gamma |
| **physics-validate** | Barnes–Hut or solver changes | Run `scripts\validate_physics.ps1` before declaring done |

## Suggested Cursor skills (this project)

### 1. `mass-of-money-nbod` (project skill)

- Read first: `docs/PROJECT-BRIEF.md`, `docs/agent-handoff.md`
- Architecture: `CudaNBodySolver`, `NBodySimulation`, embedded cubin
- Benchmarks: 50k ~60 fps, 100k ~30 fps (O(N²) baseline)

### 2. `vvvv-gamma-stride-fuse`

- Fuse `BufferIn` wiring, Stride `GraphicsDevice` pin
- File reference vs NuGet for local DLL
- Common errors: `Init Error`, purple nodes, handle not found

### 3. `cuda-nbody-build`

- `scripts/build_nbody_ptx.ps1`, vcvars + nvcc 13.3
- Embedded `nbody_kernels.cubin` in assembly
- sm_89 for RTX 4080

### 4. `barnes-hut-validate`

- Karras LBVH reference checks (`determine_range`, `find_split`)
- θ = 0.75, switch threshold 4096
- Mandatory BH vs all-pairs diff before enabling by default

### 5. `gamma-session-handoff`

- Template for end-of-session: state, commits, open bugs, test steps
- Points to error-reports and transcript id

---

## Session start checklist (agent)

1. Read `docs/agent-handoff.md` + relevant error report.
2. `git log -5` + `git status`.
3. Confirm user's immediate goal (fix / feature / docs / commit).
4. Rebuild only if `.cu` or `.cs` changed since last build.

## Session end checklist (agent)

1. Build if code changed.
2. Update handoff/error docs if behavior changed.
3. Commit/push **only if asked**.
4. Give user concrete Gamma test steps (quit → build → reopen → what to observe).
