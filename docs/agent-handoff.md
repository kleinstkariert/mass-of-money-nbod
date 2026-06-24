# Agent handoff — GPU N-body / Gamma integration

**Last updated:** 2026-06-24  
**Branch:** `master`  
**Test patch:** `gamma/tests/GPU_StrideFuseTest.vl`  
**User GPU:** RTX 4080 Laptop, CUDA 13.3, driver 610.62

This document records errors seen in Gamma, root causes, fixes applied, and what to verify next.

---

## Session summary

Goal: zero-copy GPU position buffer (`Positions Buffer` → Fuse `BufferIn`) for Mass of Money N-body in vvvv Gamma 7.2 via `lib\VL.NBody.CUDA.dll` (file reference — **not** VL NuGet).

Build:

```powershell
scripts\build_nbody_ptx.ps1
dotnet build src\VL.NBody.CUDA\VL.NBody.CUDA.csproj -c Release
```

Gamma must be **quit** before build or DLL copy fails (file lock).

---

## Error messages encountered (chronological)

| Error | When | Status |
|-------|------|--------|
| `EntryPointNotFoundException` — `cuD3D11SetDirect3DDevice` | CUDA 13 init | **Fixed** — call removed (deprecated in CUDA 13) |
| `CUDA graphics resource is not registered` | D3D11 interop | **Fixed** — lazy CUDA init + `CudaInteropBuffer` + `StrideNativeInterop` |
| `invalid device ordinal` | Init in constructor before GPU ready | **Fixed** — lazy init via `EnsureInitialized()` after `Graphics Device` wired |
| Wrong / empty device name | `cuDeviceGetName` P/Invoke | **Fixed** — `byte[]` buffer signature |
| `PTX JIT compilation failed` | Kernel load at startup | **Fixed** — embed `nbody_kernels.cubin` (sm_89) + PTX fallback; `EnsureKernelsLoaded()` deferred |
| `Attempted to divide by zero` | Ring setup / position buffer create | **Fixed** — see root cause below |
| No positions (Fuse + `Debug Readback`) | After above error | **Should be fixed** with StructuredBuffer flag — **needs user retest** |
| No device name in UI | No output pin | **Fixed** — new `Device Info` output on `NBodySimulation` |

---

## Root cause: `Attempted to divide by zero`

**Symptom (user report):**

- `Is Gpu Ready`: true  
- `Body Count`: correct (e.g. 1024)  
- `Init Error`: `Attempted to divide by zero`  
- `Positions Buffer` / `Positions` empty (Fuse + `Debug Readback` true)  
- No GPU name shown  

**Cause:** `CudaInteropBuffer.Ensure()` created the Stride D3D11 buffer with:

```csharp
BufferFlags.ShaderResource | BufferFlags.UnorderedAccess
```

Without `BufferFlags.StructuredBuffer`, Stride sets `StructureByteStride = 0`. Internal view / element-count setup then divides by stride → `DivideByZeroException` in managed code during ring setup (`SetRing` → `Allocate` → `EnsurePositionStorage`).

**Fix (in `CudaInteropBuffer.cs`):**

```csharp
Buffer.New<Vector4>(graphicsDevice, count,
    BufferFlags.StructuredBuffer | BufferFlags.ShaderResource | BufferFlags.UnorderedAccess,
    GraphicsResourceUsage.Default);
```

CUDA upload still goes through mapped interop pointer (`UploadAll` / kernels).

---

## Other fixes in this commit

### `CudaNBodySolver.cs`

- Lazy CUDA context init (primary context retain from Stride GPU)
- `cuDeviceGetName` via `TryGetDeviceName(byte[])`
- Cubin-first kernel load (`nbody_kernels.cubin`, fallback `.ptx`)
- `DeviceName` property exposed
- `DownloadPositionsFromHost()` fallback for debug readback if GPU readback fails

### `NBodySimulation.cs`

- Requires `Graphics Device` input before sim runs
- `Init Error` string output (wire to IOBox)
- **`Device Info`** output — CUDA GPU name when init succeeds
- `ringBodyCount < 2` → use 512 default
- try/catch around setup/step with clearer `Init Error` text

### `StrideNativeInterop.cs` (new)

- Reflection-based `GraphicsMarshal.GetNativeResource` / D3D11 pointer for `cuGraphicsD3D11RegisterResource`

### `gamma/tests/GPU_StrideFuseTest.vl`

- `Time Scale` default **1** (was 0 → physics skipped)
- `Ring Body Count` wired to ElementCount **1024**
- Cleared stale `Init Error` IOBox saved value

### `scripts/build_nbody_ptx.ps1`

- Builds both `.cubin` (sm_89) and `.ptx` (compute_89) for embedded kernels

---

## Patch wiring checklist

```
[GraphicsDevice] ──► [NBodySimulation / Graphics Device]
[NBodySimulation / Positions Buffer] ──► [Fuse BufferIn]
```

| Pin | Expected |
|-----|----------|
| `Init Error` | empty string |
| `Is Gpu Ready` | true |
| `Device Info` | e.g. `NVIDIA GeForce RTX 4080 Laptop GPU` |
| `Body Count` | matches `Ring Body Count` / Fuse element count |
| `Time Scale` | > 0 for animation |
| `Debug Readback` | true only for CPU spread debug |

Fuse: `DispatchThreadId` + `Mod` + `GetItem` on `BufferIn`; element type **Vector4** (mass in `.W`).

Dependencies: `VL.Stride`, `VL.Fuse`, `VL.NBody.CUDA.dll` — **not** `VL.Fuse_HDE_Plugin`.

---

## Known pitfalls for next agent

1. **Fuse `Mod` divisor = 0** — if `Element Count` IOBox is 0, Fuse throws divide-by-zero in the **patch** (not `Init Error` from NBody). Wire element count to `Body Count` or fixed 1024, never 0.

2. **`Time Scale` = 0** — `Step()` returns early (`dt <= 0`); ring still exists after setup but nothing moves.

3. **Unwired `Ring Body Count`** — VL may pass 0; code clamps to 512 in `NBodySimulation`, or 2 in `SetRing`. Wire explicitly to desired count.

4. **DLL lock** — rebuild only with Gamma closed.

5. **CUDA 13** — do not re-add `cuD3D11SetDirect3DDevice`.

6. **`lib/*.dll` is gitignored** — user must build locally; commit is source only.

---

## What to verify next (user retest)

1. Quit Gamma → build DLL → open `GPU_StrideFuseTest.vl`
2. Confirm `Init Error` empty, `Device Info` shows GPU name
3. `Debug Readback` true → `Positions` spread shows ring (~radius 10)
4. Fuse 3D view shows particles
5. Set `Time Scale` = 1 → ring animates

If still broken, capture: `Init Error`, `Device Info`, `Body Count`, and whether `Positions Buffer` is null in inspector.

---

## Update 2026-06-24 — `invalid resource handle` + zero positions

**Symptom:** `Is Gpu Ready` true, spread visible but all positions `(0,0,0)`, `Init Error`: `invalid resource handle`.

**Cause (likely):**
1. Physics upload/readback went through mapped D3D11 interop buffer — fragile; map/unmap can fail with wrong native pointer.
2. `StrideNativeInterop.ExtractNativePointer` did not walk base types — missed SharpDX `CppObject.NativePointer` (Stride 4.2 uses `SharpDXInterop`, not `GraphicsMarshal`).
3. `SetBodies` allocated GPU buffers before filling `hostPos` — on interop failure, debug fallback readback returned zeros.

**Fix:**
- Physics positions live in dedicated `cudaMalloc` buffer (`posDevice`).
- Kernels + `DownloadPositions` use `posDevice` only.
- After upload/step, `SyncRenderBuffer()` copies `posDevice` → mapped D3D11 Stride buffer for Fuse.
- `SharpDXInterop.GetNativeResource` preferred for native D3D11 pointer.
- Host arrays filled before `Allocate()`.

---

## File map

| File | Role |
|------|------|
| `src/VL.NBody.CUDA/NBodySimulation.cs` | Gamma process node |
| `src/VL.NBody.CUDA/CudaNBodySolver.cs` | CUDA driver API, stepping |
| `src/VL.NBody.CUDA/CudaInteropBuffer.cs` | D3D11 ↔ CUDA position buffer |
| `src/VL.NBody.CUDA/StrideNativeInterop.cs` | Native D3D11 pointers |
| `src/VL.NBody.CUDA/kernels/nbody_kernels.cu` | Force / update / impulse kernels |
| `docs/gamma-integration.md` | User-facing integration guide |
| `gamma/tests/GPU_StrideFuseTest.vl` | Fuse + Stride test patch |
