# CUDA–D3D11 interop: invalid device context

**Date:** 2026-06-24  
**Status:** fallback works; interop map still failing (non-blocking)  
**Last known-good commit:** `a5ba7ee` — Fuse via `CommandList.SetData` only  

---

## Update 2026-06-24 — user confirmed working

| Observation | Detail |
|-------------|--------|
| `Init Error` | empty |
| Fuse + physics | OK |
| Performance | ~60 fps @ 50k, ~30 fps @ 100k (O(N²), RTX 4080) |
| Render path | CommandList `SetData` fallback (interop disabled after first map failure) |
| Patch | User removed DoF; disconnected `ReadBackVec3`; single link to `Positions Buffer` |

### Patch wiring (do not repeat)

- **Do not** fan-out `Positions Buffer` to Fuse **and** `ReadBackVec3`
- **Do not** wire `Body Count` → `ReadBackVec3` element count (startup index error)

---

## Update 2026-06-24 (user retest)

| Observation | Detail |
|-------------|--------|
| Physics | OK (`Debug Readback` correct) |
| Fuse render | OK via **CommandList upload** fallback |
| Performance | ~60 fps @ 50k bodies on RTX 4080 |
| `Init Error` | Stale message `interop disabled after failure` every frame after first map failure |
| Interop | Registration likely succeeds; **map/copy** fails, then permanently disabled |

### Bug: misleading persistent `Init Error`

After frame 1 interop failure, `DisableInterop()` set generic `InteropError`. Frame 2+ set `lastError` from stale `InteropError` even though `UploadCpu` succeeded.

**Fix:** clear `lastError` when fallback upload succeeds; preserve real failure in `DisableInterop(reason)` with stage (`register` / `map/copy`).

---

## Symptoms (original)

| Pin / check | Value |
|-------------|-------|
| `Is Gpu Ready` | `true` |
| `Init Error` | `invalid device context` |
| `Debug Readback` | correct animated positions |
| `Positions Buffer` / `ReadBackVec3` | all zeros |
| Fuse render | no visible particles |

Physics (CUDA `posDevice`) works. Only the **render buffer sync** fails.

---

## Broken code path (interop attempt, post-`782cbf0`)

1. `CudaInteropRenderBuffer` registers Stride `Positions Buffer` with `cuGraphicsD3D11RegisterResource`
2. Each frame: `pack_positions` → `renderPackDevice` → map D3D11 resource → write / copy
3. `cuGraphicsMapResources` throws **`invalid device context`**
4. Exception aborts `SyncRenderBuffer` **before** CPU `SetData` fallback → buffer stays at initial zeros

### Why zeros despite “fallback” code

- Interop registration could succeed on a **wrong** CUDA context
- `TryPackOnGpu` / `WithMappedPointer` **threw** on map failure
- Outer `catch` set `Init Error` but **did not upload** positions to Stride

---

## Root cause (analysis)

### 1. CUDA context not tied to Stride’s D3D11 device

`TryInitialize()` called `cuDevicePrimaryCtxRetain` on the first NVIDIA GPU from `SelectCudaDevice()`, **before** the Stride `GraphicsDevice` was used.

D3D11 graphics interop requires the active `CUcontext` to belong to a CUDA device returned by **`cuD3D11GetDevices`** for that `ID3D11Device*`.

Mismatch → `CUDA_ERROR_INVALID_CONTEXT` on map/register.

### 2. Init order

| Step | Old behaviour |
|------|----------------|
| `EnsureInitialized()` | Creates CUDA context immediately (wrong GPU possible) |
| `BindRenderDevice()` | Only stores pointer, no context rebinding |
| `SyncRenderBuffer()` | Map on mismatched context → fail |

### 3. Silent interop registration failure

`TryRegister()` swallowed registration errors (`catch { interopRegistered = false; }`), hiding whether registration or map failed.

---

## Fix applied (this session, not yet committed)

### A. `CudaD3D11Binding.cs` (new)

- Resolve CUDA device via `cuD3D11GetDevices(d3d11Device, CU_D3D11_DEVICE_LIST_ALL)`
- `cuDevicePrimaryCtxRetain` on **that** device only
- Rebind when Stride `GraphicsDevice` native pointer changes

### B. Deferred context creation

- `TryInitialize()` → only `cuInit` + device count check
- `EnsureContext()` → bind context when `GraphicsDevice` is known
- `BindRenderDevice()` → calls `EnsureContext()` immediately

### C. Safer interop copy

- Always `pack_positions` → `renderPackDevice` (CUDA)
- Interop path: `cuMemcpyDtoD` → mapped D3D11 buffer (no kernel write to mapped memory)
- On interop failure: `DisableInterop()` + **still run** `SetData` upload so buffer is never left at zeros

### D. `StrideD3D11Flush` + map/register flags (this session)

- `Flush()` on D3D11 context before register/map
- `RegisterFlagsWriteDiscard` + `cuGraphicsResourceSetMapFlags(WRITE_DISCARD)`
- Do not `PrimaryCtxRelease` on every rebind — retain once, share with Stride
- Clear `Init Error` when CommandList fallback succeeds

### E. Patch fixes (`GPU_StrideFuseTest.vl`)

- Wire `Positions Buffer` → `ReadBackVec3`
- Wire `Body Count` → `ReadBackVec3` element count
- Clear stale `Init Error` IOBox value

---

## How to verify

1. Quit Gamma → rebuild DLL
2. Open `GPU_StrideFuseTest.vl`
3. **Success (interop):** `Init Error` empty, `ReadBackVec3` non-zero, Fuse animates
4. **Partial (interop failed, upload OK):** `Init Error` shows `CUDA–D3D11 interop: …` but `ReadBackVec3` still non-zero (CommandList path)
5. **Failure:** zeros + error → capture full `Init Error` string and GPU/driver versions

---

## Rollback

```powershell
git checkout a5ba7ee -- src/VL.NBody.CUDA/
dotnet build src\VL.NBody.CUDA\VL.NBody.CUDA.csproj -c Release
```

Removes `CudaInteropRenderBuffer` / `CudaD3D11Binding`; restores working DtoH + `SetData` path only.

---

## If interop still fails after fix

| Next check | Action |
|------------|--------|
| `cuD3D11GetDevices` returns 0 | DXGI device not CUDA-capable or wrong adapter (multi-GPU laptop) |
| Registration OK, map fails | D3D11 buffer in use by Stride during map — defer sync to render phase |
| CUDA 13 removed `cuD3D11GetDevices` | Use LUID match (`cudaDeviceGetLuid` vs DXGI adapter LUID) |
| Long-term | Barnes–Hut + render path are separate concerns; interop must work before claiming zero-copy |

---

## Related files

- `src/VL.NBody.CUDA/CudaD3D11Binding.cs`
- `src/VL.NBody.CUDA/CudaInteropRenderBuffer.cs`
- `src/VL.NBody.CUDA/CudaNBodySolver.cs` — `SyncRenderBuffer`, `EnsureContext`
- `docs/agent-handoff.md`
