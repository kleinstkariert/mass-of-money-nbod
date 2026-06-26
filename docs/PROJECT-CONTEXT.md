# Project context — forward to new agents

Single entry point for **Mass of Money N-body**. Read this + linked docs before coding.

---

## What this is

GPU CUDA N-body simulation as `lib/VL.NBody.CUDA.dll` for **vvvv Gamma 7.2** + **Fuse** rendering. Schaufler artwork — large CSV/spread datasets (10k–500k bodies).

---

## Read next

| Doc | When |
|-----|------|
| [`agent-handoff.md`](agent-handoff.md) | Architecture, build, current state |
| [`gamma-integration.md`](gamma-integration.md) | Patch wiring, pitfalls |
| [`agent-interaction-guide.md`](agent-interaction-guide.md) | User rules, skills, commit policy |
| [`session-review-2026-06.md`](session-review-2026-06.md) | Project arc, what worked/failed |
| [`barnes-hut.md`](barnes-hut.md) | BH implementation status |
| [`error-reports/`](error-reports/) | Known bugs and fixes |

**Test patch (read-only unless user asks):** `gamma/tests/GPU_StrideFuseTest.vl`

---

## Build

```powershell
scripts\build_nbody_ptx.ps1
dotnet build src\VL.NBody.CUDA\VL.NBody.CUDA.csproj -c Release
```

Quit Gamma before DLL rebuild.

---

## Physics modes

| Bodies | `Device Info` suffix | Algorithm |
|--------|----------------------|-----------|
| &lt; 4096 | `all-pairs` | Tiled O(N²) |
| ≥ 4096 | `barnes-hut` | Karras LBVH + θ=0.75 |

**Regression test (no Gamma):**

```powershell
scripts\validate_physics.ps1 4096 8192
```

---

## Hard rules

1. **Do not edit** `gamma/**/*.vl` unless user asks.
2. **Do not commit** unless user asks (then update handoff + session review).
3. **No CPU-only** N-body unless user asks.
4. **CUDA 13:** no `cuD3D11SetDirect3DDevice`.
5. Barnes–Hut changes → run `validate_physics.ps1` before done.

---

## Hardware

RTX 4080 Laptop, CUDA 13.3, sm_89.

---

## Repo

`https://github.com/kleinstkariert/mass-of-money-nbod` — branch `master`.
