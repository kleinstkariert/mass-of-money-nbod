# Dataset schema (CSV)

Custom Schaufler datasets are loaded from CSV files in `data/custom/` (not committed to git).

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
- Large CSVs stay in `data/custom/` or external Nextcloud paths — document the path in your Gamma patch.
- Use **`NBodyCsvBufferLoader`** for GPU buffer outputs; wire **`Load Body Count`** into simulation nodes when using buffer load.
