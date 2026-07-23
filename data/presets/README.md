# Stabilization presets (pin value sets)

CSV tables of **recommended Gamma pin values** from student research (Group #1 Forbes seminar + Group #2 FMM playground). These are **not** particle datasets.

| File | Contents |
|------|----------|
| [`stabilization_presets.csv`](stabilization_presets.csv) | Multiple named sets (identity, Forbes stable, collapse metaphor, Group2 damping, …) |
| [`mini_ring_identity.csv`](mini_ring_identity.csv) | Tiny 8-body ring for smoke-testing identity defaults |
| [`mini_cluster_forbes_style.csv`](mini_cluster_forbes_style.csv) | Tiny 12-body unequal-mass cloud for smoke-testing Forbes-like pins |

## Pin mapping (VL.NBody.*Simulation)

| CSV column | Gamma pin | Identity (current behavior) |
|------------|-----------|-----------------------------|
| `expansion_model_int` | Expansion Model | **0** = None |
| `H0` | Expansion H0 | **0** |
| `softening` | Softening | **2** (library default) |
| `velocity_damping` | Velocity Damping | **0** (= off; values in (0,1) damp) |
| `center_pull` | Center Pull | **0** |
| `max_speed` | Max Speed | **0** (= unlimited) |
| `virial_scale_on_load` | Virial Scale On Load | **false** |

Outputs to watch: **Scale Factor**, **Mean Radius Ratio** (`Rg(t)/Rg(0)`), **Simulation Time**.

IC columns (`position_scale_ic`, `mass_model_ic`, `angular_scale_ic`) are applied when preparing CSV / loader data, not as live force pins.

See `docs/research-student-collapse-avoidance.md`.
