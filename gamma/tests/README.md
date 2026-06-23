# Gamma test patches

See **`docs/gamma-integration.md`** for wiring `NBodySimulation` in Gamma 7.2.

Planned patches:

| Patch | Purpose |
|-------|---------|
| `00_radix_smoke.vl` | Confirm VL.Nvidia.CUDA help-patch baseline still works |
| `01_nbody_two_body.vl` | 2-body sanity check from `data/samples/two-body.csv` |
| `02_nbody_random.vl` | Random N particles, visual output |
| `03_custom_dataset.vl` | Load Schaufler CSV from `data/custom/` |
