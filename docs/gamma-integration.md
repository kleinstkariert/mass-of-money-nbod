# Gamma integration (GPU)

## Build

```powershell
scripts\build_nbody_ptx.ps1
cd src\VL.NBody.CUDA
dotnet build -c Release
```

## Register library

Dependencies → Files → `lib\VL.NBody.CUDA.dll` (do **not** use the VL NuGet package).

## Dependencies

Add to your document:

| Package | Notes |
|---------|-------|
| `VL.Stride` | GraphicsDevice + scene |
| `VL.Stride.HDE` | Stride editor nodes (if needed) |
| `VL.Fuse` | GPU particle rendering |
| `VL.NBody.CUDA.dll` | file reference |

There is no separate `VL.Fuse_HDE_Plugin` dependency entry in Gamma 7.2 — Fuse ships as `VL.Fuse`.

## Nodes (`NBody`)

| Pin | Type | Notes |
|-----|------|-------|
| `Graphics Device` | Stride GraphicsDevice | **required** — wire `GraphicsDevice` node → this pin before sim runs |
| `Positions Buffer` | Stride Buffer | float4 `(x,y,z,mass)` — wire to Fuse `BufferIn` |
| `Debug Readback` | bool | optional CPU spread for debugging (default off) |
| `Positions` | Spread Vector3 | only filled when `Debug Readback` is true |
| `Is Gpu Ready` | bool | needs PTX + CUDA driver |
| `Device Info` | string | CUDA GPU name when init succeeded |
| `Load Bodies` | bang + pos/vel/mass spreads | from patch |
| `Force Ring Setup` | bang | ring test layout |

## Retest after rebuild

Only do this when `lib\VL.NBody.CUDA.dll` was rebuilt:

1. **Quit Gamma** before building (so the DLL is not locked).
2. Build the DLL (`dotnet build -c Release` in `src\VL.NBody.CUDA`).
3. **Start Gamma** and open your patch.

You do **not** need to remove/re-add the file reference if Gamma was closed during the build — Gamma loads the DLL from disk when the patch opens.

### Wiring check

On the **`NBodySimulation`** node there is an **input pin** named **`Graphics Device`**.

Wire it **from** a Stride **`GraphicsDevice`** node (node browser → `GraphicsDevice`, category Stride / Utils).  
That is separate from your Fuse logic — it tells the sim which GPU Stride is using.

```
[GraphicsDevice] ──wire──► [NBodySimulation / Graphics Device input pin]
```

### What to watch

| Pin | OK |
|-----|-----|
| `Init Error` | empty |
| `Is Gpu Ready` | true |
| `Body Count` | > 0 |
| `Device Info` | GPU name (e.g. RTX 4080) when CUDA init succeeded |

1. Wire **`GraphicsDevice` → `NBodySimulation` → `Graphics Device`** (data flows into the sim node).
2. Wire **`NBodySimulation` → `Positions Buffer` → Fuse `BufferIn`** (in a compute stage, like the Fuse help patch *HowTo Use Static Buffer Inputs*).
3. In the compute stage, read positions with `DispatchThreadId` + `GetItem` / `Mod` and `Set` the `Position` attribute.
4. Add `Color` / `Size` attributes (constants or separate buffers).
5. Render with `Sprite` → `BufferToRenderEntity` → `RootScene` / `SceneWindow`.
6. Element type for the simulation buffer: **Vector4** (mass in `.W`). Set Fuse `BufferIn` type to **Vector4**, not Vector3 — stride must be 16 bytes.
7. Keep **`Debug Readback` false** for production — do not render from the `Positions` spread.

### GPU path (no CPU roundtrip)

Physics runs on a dedicated CUDA buffer. After each step, positions are copied **GPU→GPU** into the registered D3D11 `Positions Buffer` via `cuMemcpyDtoD` (map → copy → sync → unmap). Fuse reads that same Stride buffer.

If Fuse `ReadBackBuffer` shows zeros but `Debug Readback` spread is correct, check `Init Error` for interop failures (`invalid resource handle`) and confirm Fuse `BufferIn` type is **Vector4**.

Help: F1 → search `BufferIn`, `BufferToRenderEntity`, or *HowTo Use Static Buffer Inputs*.

## Checking `Init Error`

Wire the **`Init Error`** output pin to a **string IOBox** (right-click canvas → IOBox, set type to String) to see errors in the patch. An empty string means no error.

Runtime failures (CUDA interop, missing PTX, etc.) are also written here instead of only showing as a red exception tooltip.

## Troubleshooting

| Error | Fix |
|-------|-----|
| `invalid device ordinal` | CUDA init ran before GPU was ready — rebuild DLL, ensure `Graphics Device` is wired, restart Gamma |
| `Graphics Device not connected` | Wire Stride `GraphicsDevice` → `NBodySimulation` |
| Error on patch open (toggles off) | Normal — ring auto-setup runs frame 1 when `Body Count` is 0. Not a wiring-order issue. |
| `Positions Buffer` is null | `Graphics Device` not connected or sim not stepped yet |
| `Attempted to divide by zero` | Rebuild DLL — position buffer must use `StructuredBuffer` flag (fixed in current build) |
| Fuse shows nothing | Check `ElementCount` on Fuse `StructuredBufferResource` matches `Body Count` |
| Fuse `Mod` divide by zero | Wire Fuse `Element Count` / `Mod` divisor to `Body Count` (must be > 0), not 0 |
| Simulation frozen | Set `Time Scale` > 0 (0 skips physics stepping) |
