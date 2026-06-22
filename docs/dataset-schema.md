# Dataset schema (CSV)

Custom Schaufler datasets are loaded from CSV files in `data/custom/` (not committed to git).

## Minimum columns

| Column | Type | Description |
|--------|------|-------------|
| `id` | int/string | Unique body identifier |
| `x`, `y`, `z` | float | Initial position |
| `mass` | float | Body mass (must be > 0) |

## Optional columns

| Column | Type | Description |
|--------|------|-------------|
| `vx`, `vy`, `vz` | float | Initial velocity (default 0) |
| `label` | string | Display name / category |
| `value` | float | Source metric (e.g. wealth) for visual mapping |

## Example

```csv
id,x,y,z,mass,vx,vy,vz,label,value
1,0.0,0.0,0.0,1.0e12,0,0,0,Bezos,200.0
2,1.0,0.0,0.0,8.0e11,0,0,0,Musk,180.0
```

## Notes

- Coordinate units and mass scale are project-defined; keep consistent within a dataset.
- Large CSVs stay in `data/custom/` or external Nextcloud paths — document the path in your Gamma patch.
