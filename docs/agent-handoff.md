# Agent handoff — GPU N-body / Gamma integration

**Last updated:** 2026-06-26  
**Branch:** `master`  
**Test patch:** `gamma/tests/GPU_StrideFuseTest.vl`  
**User GPU:** RTX 4080 Laptop, CUDA 13.3, driver 610.62

---

## Current state (working)

Gamma integration is **functional** at ~1k bodies:

- `NBodySimulation` process node (`lib/VL.NBody.CUDA.dll`, file reference — not NuGet)
- Bodies loaded via **`Load Bodies`** + position / velocity / mass spreads (ring setup removed)
- Physics on dedicated CUDA buffers (`posDevice`, `velDevice`, `accDevice`)
- Fuse renders from **`Positions Buffer`** (Vector3 structured buffer)
- Optional **`Debug Readback`** for CPU spread inspection

Build:

```powershell
scripts\build_nbody_ptx.ps1
dotnet build src\VL.NBody.CUDA\VL.NBody.CUDA.csproj -c Release
```

Quit Gamma before rebuild.

## Barnes–Hut (≥4096 bodies)

- Auto-switch at N≥4096; `Device Info` shows `barnes-hut`
- Fixes: Karras range, Morton tie-break (CPU sort), MAC node sizing (see error report)
- **Regression:** `scripts\validate_physics.ps1` (grid + gamma profiles)
- New pins: `Position Average`, `Corner Bias` (optional; no patch edit required)
- Trace file: env `NBODY_TRACE_PATH=...\trace.tsv`

---

## Architecture

```
Load Bodies (HtoD) ──► posDevice / velDevice (float4, CUDA)
                              │
                         calculate_forces  (O(N²) tiled)
                              │
                            update
                              │
                    pack_positions kernel
                              │
                    renderPackDevice (float xyz)
                              │
                    cuMemcpyDtoH ──► hostRender[]     ◄── bottleneck
                              │
              StrideRenderBuffer.SetData / UpdateSubresource
                              │
                    Positions Buffer ──► Fuse BufferIn
```

| Component | File | Role |
|-----------|------|------|
| Gamma node | `NBodySimulation.cs` | Pins, orchestration |
| CUDA solver | `CudaNBodySolver.cs` | Context, stepping, `SyncRenderBuffer()` |
| Render buffer | `StrideRenderBuffer.cs` | Stride Vector3 buffer + upload |
| Upload fallback | `StrideBufferUpload.cs` | SharpDX `UpdateSubresource` if `SetData` fails |
| Native interop | `StrideNativeInterop.cs` | D3D11 device/resource pointers |
| Kernels | `kernels/nbody_kernels.cu` | `calculate_forces`, `update`, `apply_impulses`, `pack_positions` |

**Not in use:** `CudaInteropBuffer.cs` (deleted) — CUDA–D3D11 zero-copy was abandoned after map/register errors on CUDA 13.

---

## Physics

- **Algorithm:** brute-force tiled all-pairs, **not Barnes–Hut**
- **Block size:** 256
- **Softening:** configurable pin (default 2)
- **Scale:** ~10¹⁰ pair interactions per step at N=100k — expect poor performance until Barnes–Hut lands

Reference Barnes–Hut: `cuda/reference/DynamicPar_NlogN/`

---

## Render upload (current fix)

Primary: `GraphicsDevice.InternalMainCommandList` → `Buffer.SetData(commandList, span, 0)` with `Begin()`/`End()`.

Fallback: `SharpDXInterop.GetNativeDeviceContext` + `GetNativeResource` → `UpdateSubresource`.

Do **not** use `ReadBackVec4` on `Positions Buffer` — buffer is Vector3 (stride 12). Use **`ReadBackVec3`**.

---

## Patch wiring

```
[GraphicsDevice] ──► [NBodySimulation / Graphics Device]
[NBodySimulation / Positions Buffer] ──► [Fuse BufferIn (Vector3)]
```

| Pin | Expected |
|-----|----------|
| `Init Error` | empty |
| `Is Gpu Ready` | true |
| `Device Info` | GPU name |
| `Body Count` | > 0 after `Load Bodies` |
| `Time Scale` | > 0 for animation |
| `Debug Readback` | false in production |

Fuse: `DispatchThreadId` + `Mod` + `GetItem` → `Set Position` → `Sprite` → `BufferToRenderEntity`.

Dependencies: `VL.Stride`, `VL.Fuse`, `VL.NBody.CUDA.dll`.

---

## Known pitfalls

1. **Fuse `Mod` divisor = 0** — wire element count to `Body Count`, never 0
2. **`Time Scale` = 0** — physics skipped (`dt <= 0`)
3. **DLL lock** — quit Gamma before rebuild
4. **CUDA 13** — do not re-add `cuD3D11SetDirect3DDevice` (removed in CUDA 13)
5. **`lib/*.dll` gitignored** — build locally after pull

---

## Error history (resolved)

| Error | Fix |
|-------|-----|
| `cuD3D11SetDirect3DDevice` not found | Removed (CUDA 13) |
| `Attempted to divide by zero` | `BufferFlags.StructuredBuffer` on position buffer |
| `invalid resource handle` | Separate physics CUDA buffer from D3D11 render buffer |
| CUDA interop map/register failures | Dropped interop; GPU pack + CPU upload path |
| `UpdateSubresource overload not found` | `InternalMainCommandList` + `SetData`; fixed SharpDX fallback |
| Buffer all zeros | Above upload fix (confirmed working) |

---

## Verified performance (2026-06-24)

RTX 4080 Laptop, O(N²) tiled kernel, CommandList render path:

| Bodies | FPS |
|--------|-----|
| 50k | ~60 |
| 100k | ~30 |

`Init Error` empty. CUDA–D3D11 interop falls back to `SetData` (non-blocking).

## Patch rules (`GPU_StrideFuseTest.vl`)

- **One link** from `Positions Buffer` → Fuse `BufferIn` only
- Do **not** wire `Body Count` → `ReadBackVec3` element count (startup `IndexOutOfRangeException`)
- Use `Debug Readback` on the node for CPU inspection instead

---

## Next work

### 1. Barnes–Hut (priority)

See `docs/barnes-hut.md`. Port without dynamic parallelism; auto-select when `N > threshold`.

### 2. CUDA–D3D11 zero-copy (low)

Interop map still fails; CommandList upload is sufficient for now.

### 3. CSV

Skipped — manual spreads in patch.

---

## Docs map

| File | Audience |
|------|----------|
| `docs/PROJECT-BRIEF.md` | Roadmap and milestones |
| `docs/gamma-integration.md` | Gamma wiring guide |
| `docs/dataset-schema.md` | CSV column spec |
| `docs/setup.md` | Toolchain install |
| `docs/agent-handoff.md` | This file — agent context |
| `docs/error-reports/` | Failure log for rollbacks and retries |
| `docs/barnes-hut.md` | Barnes–Hut implementation plan |
