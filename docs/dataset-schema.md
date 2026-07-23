# Dataset schema (CSV)

Schaufler datasets load from CSV. Private files go in `data/custom/` (gitignored). The Forbes-style demo used by the LoadCSV patches is **committed**:

| File | Notes |
|------|--------|
| [`data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv`](../data/custom/200kPosbasedOnForbesGeoSimulated_Velocities.csv) | **Current demo** — positions + velocities (~200k rows); path wired in `GPU_NBodyGridFiled_LoadCSV.vl` |
| [`data/custom/200kPosbasedOnForbesGeoSimulated.csv`](../data/custom/200kPosbasedOnForbesGeoSimulated.csv) | Positions / mass / hue only (no velocity columns) |

## Minimum columns

| Column | Type | Description |
|--------|------|-------------|
| `x`, `y`, `z` | float | Initial position |
| `mass` or `Mass` | float | Body mass (must be > 0) |

## Optional columns

| Column | Type | Description |
|--------|------|-------------|
| `vx`, `vy`, `vz` or `xv`, `yv`, `zv` | float | Initial velocity (default 0) |
| `hue` | float | Color hue 0–1 → RGB in `NBodyCsvBufferLoader` colors buffer |
| `label` | string | Display name / category |
| `value` | float | Source metric (e.g. wealth) for visual mapping |

## Example (Forbes-style)

```csv
Mass,x,y,z,hue
0.11,-2.15,2.18,-1.26,0.67
```

With velocities:

```csv
Mass,x,y,z,hue,xv,yv,zv,VelStrength
0.11,-2.15,2.18,-1.26,0.67,-0.29,0.98,-1.0,0.15
```

## Notes

- Coordinate units and mass scale are project-defined; keep consistent within a dataset.
- Extra private CSVs stay in `data/custom/` (gitignored) or external Nextcloud paths — document the path in your Gamma patch.
- Use **`NBodyCsvBufferLoader`** for GPU buffer outputs; wire **`Load Body Count`** into simulation nodes when using buffer load.
