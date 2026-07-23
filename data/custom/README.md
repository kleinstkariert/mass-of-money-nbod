# Custom datasets

Place your own Schaufler CSV files here. Most of this folder is gitignored.

## Tracked demo datasets (in git)

| File | ~size | Used by |
|------|-------|---------|
| [`200kPosbasedOnForbesGeoSimulated_Velocities.csv`](200kPosbasedOnForbesGeoSimulated_Velocities.csv) | ~19 MB | **Primary** — [`gamma/tests/GPU_NBodyGridFiled_LoadCSV.vl`](../../gamma/tests/GPU_NBodyGridFiled_LoadCSV.vl) (`GeoHandFilled` / loader path) |
| [`200kPosbasedOnForbesGeoSimulated.csv`](200kPosbasedOnForbesGeoSimulated.csv) | ~11 MB | Same positions/masses/hue without velocity columns |

Patch-relative path from `gamma/tests/`:

```text
..\..\data\custom\200kPosbasedOnForbesGeoSimulated_Velocities.csv
```

Column rules: [`docs/dataset-schema.md`](../../docs/dataset-schema.md).

Suggested naming for private files: `mass-of-money-YYYYMMDD.csv`
