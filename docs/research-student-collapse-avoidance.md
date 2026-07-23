# Research: student findings → anti-collapse controls for VL.NBody.CUDA

**Date:** 2026-07-23  
**Status:** **implemented** in VL.NBody.CUDA (same physics nodes, new identity-default pins). Preset tables: [`data/presets/`](../data/presets/). Adaptive softening still deferred (FPS).  
**Question:** How can we implement student research and add variables so the N-body simulation does not (unwantedly) collapse?

---

## Sources reviewed

| Group | Source | Access |
|-------|--------|--------|
| **Seminar** | [Axel Voigt](https://www.digs-ils.phd/research/research-groups/axel-voigt) math seminar (DIGS-ILS); owner lectured / co-ran with Voigt | Context |
| **#1** | [SinanCavusoglu/nBodyModelingSeminar](https://github.com/SinanCavusoglu/nBodyModelingSeminar) — **Mehmet Emir Karasar**, **Burak Kaan Ozalp**, **Sinan Cavusoglu** ([@SinanCavusoglu](https://github.com/SinanCavusoglu)) | Read |
| **#1 Drive** | `Downloads\nbody_forbes_onepage_poster.pdf` — Karasar · Ozalp · Cavusoglu one-pager | Read (2026-07-23) |
| **#1 Drive** | `Downloads\slides-...\slides\modeling_seminar_final.pdf` — final Modeling Seminar slides (20) | Read (2026-07-23); supersedes “Drive unread” note |
| **#2** | `2026_Schaufler/money_fmm_presentation_en.pdf` (**Alexander Benedix Robles** — “Bitcoin as a dynamic particle system”) | Read; **collapse / regime testing ≈ file pages 17–21**. **Page 19 of 22** = “Result 2/3: which regimes emerge?” |
| **Credits** | Full attribution in [`CREDITS.md`](../CREDITS.md) | — |
| **#2 playground** | `Lehre_ArbeitMitStudierenden/.../money_fmm_playground/money_fmm_playground` (`config.py`, `kernels.py`, `simulation.py`, README) | Read |
| **This repo** | Current Gamma pins: `Gravity`, `Time Scale`, `Softening` (+ BH θ / grid resolution) | Compared |

Related internal note (different bug class — BH tree defects, not artistic anti-collapse): [`docs/error-reports/barnes-hut-corner-collapse.md`](error-reports/barnes-hut-corner-collapse.md).

---

## Executive takeaway

Students used **two different anti-collapse toolkits**:

1. **Group #1 (Forbes / cosmology-style — Karasar, Ozalp, Cavusoglu):** treat positions as **comoving**, add **softening + expansion/damping** as the first stabilization layer (`H0` fixed **0.027** in final tests), then **position scale**, **log mass**, **angular IC**, **Barnes–Hut θ=0.5**, and finally **virial + adaptive softening**. Collapse is **delayed and regularized — not fully removed** (final slides Folie 19). Best cross-check: **no collapse observed** with `position_scale=20`, `softening=30`, `angular_scale=0.03`, `virial+adaptive`.
2. **Group #2 (FMM playground / Bitcoin metaphor):** keep Newtonian attraction but add **velocity damping**, **center pull**, **acceleration/speed caps**, **world-box reflection**, and **transaction impulses/shocks**. Collapse vs expansion measured with **Qg = Rg(T)/Rg(0)**.

**For Mass of Money in Gamma, the most direct “expansion value” to add is Group #1’s `H0` (+ scale-factor model), paired with much larger Softening and optional Virial/Adaptive on Load Bodies.** Group #2’s `Damping` / `Center Pull` remain complementary (center pull can *worsen* collapse). Softening alone is necessary but not sufficient.

---

## Group #1 — expansion as collapse countermeasure

### Model (from `physics.apply_expansion_terms`)

Sebastian’s proposed comoving form (documented in code):

\[
\mathbf{x}'' + 2 H(t)\,\mathbf{x}' = \frac{\mathbf{a}_{\mathrm{gravity}}}{a(t)^3}
\quad\Rightarrow\quad
\mathbf{x}'' = \frac{\mathbf{a}_{\mathrm{gravity}}}{a(t)^3} - 2 H(t)\,\mathbf{x}'
\]

Scale factor `a(t)` (`cosmology.scale_factor`):

| Model | `a(t)` | Notes |
|-------|--------|--------|
| `none` | `1` | Pure Newtonian (current VL.NBody.CUDA behavior) |
| `linear` | `1 + H0·t` | **Default in their runner** |
| `exponential` | `exp(H0·t)` | Stronger late expansion |

`H(t) = ȧ/a`: linear → `H0/a(t)`; exponential → constant `H0`.

**Verified fact (Drive slides + GitHub):** final factorial kept **`H₀ = 0.027`**, **`dt = 0.02`**, angular velocity only. Best setting: `position_scale=20`, `mass_model=log`, `softening=30`, `angular_scale=0.03`, `stabilization=virial+adaptive` → **`collapse_time = no collapse observed`**, `stability_score = 0.1087` (earlier candidate with `softening=20` / `position_scale=10` still collapsed late).

### Drive PDFs — deltas vs GitHub-only reading

| Finding from poster / final slides | Implication for our notes |
|------------------------------------|----------------------------|
| Core question: Forbes as gravity **without unreadable collapse** | Same product question for MoM |
| **First** stabilization layer = **softening + expansion** together; expansion/`a⁻³` weakens gravity; **`-2Hẋ` described as damping** | Do not ship `H0` without documenting it as gravity weaken + drag; optional separate Group #2 `Damping` is extra |
| Connections = **initial angular velocity only**, not springs; **no t-SNE/UMAP** in current dataset | Matches GitHub; layout is geo + industry + altitude spread |
| Barnes–Hut θ sweep: **θ = 0.5** chosen (lowest error; runtime flat) | Align BH default θ with student choice when exposing presets |
| Metrics: `collapse_time`, `mean_radius`, energies, **virial_ratio**, **stability_score** (lower better) | Prefer exposing `mean_radius` / collapse_time / Q≈virial for live tuning |
| Sweep families explicitly include **`expansion H₀`** | Confirms H0 as a first-class experiment factor |
| Folie 19: collapse is **technical + metaphor**; **“delayed and regularized — not fully removed”** | Product stance: give artists control to delay collapse, not promise eternal dispersion |
| Pipeline: Direct → Softened → Expansion+damping → Angular IC → BH → Metrics → Cross-check | Implementation order for VL.NBody.CUDA |

### Other Group #1 anti-collapse / stability levers

| Lever | Role |
|-------|------|
| **Softening** (scalar) | Caps near-field `1/r²`; final best **ε = 30** (vs our default `2`) |
| **Position scale** | Expand IC around centroid; final best **20** — largest global effect with softening |
| **Adaptive softening** | Increases ε in crowded regions; best when combined with virial |
| **Virial velocity scaling** | Rescale \|v\| toward `Q ≈ 1` (cold Q → collapse risk; hot Q → expansion/oscillation) |
| **Mass model** | `log` won; limits whale dominance (`current` / `sqrt` / `log`) |
| **Angular scale** | Tangential IC strength; final **0.03** (connections define direction only at t=0) |

### Collapse test variable (Group #1)

In `metrics.compute_metrics` / slides:

- Track mass-weighted **mean radius** about barycenter.
- Flag `collapsed` when  
  `mean_radius < COLLAPSE_RADIUS_FRACTION × initial_mean_radius`  
  (default fraction **0.3**).
- Report **`collapse_time`** (first time too concentrated) and **`stability_score`**.
- Virial diagnostic: **Q too low → collapse risk**; **Q ≈ 1** balanced; **Q too high → expansion/oscillation**.

**Technical suggestion:** expose read-only **`Mean Radius Ratio`** (`Rg(t)/Rg(0)`, same spirit as Group #2 `Qg`) and optional **`Virial Ratio`** / **`Collapsed`** pins for live tuning.

---

## Group #2 — parameter study & playground (collapse testing)

### PDF (ignore bottom-right page numbers)

Relevant stretch (file pages **17–21 of 22**):

| File page | Slide content | Relevance |
|-----------|---------------|-----------|
| 17 | Extended parameter study: **13 model parameters**, 522 sims, metric **Qg = Rg(T)/Rg(0)** | Defines expansion vs contraction score |
| 18 | Phase diagrams (stability landscapes) | Gravity × center pull × damping interact |
| **19** | **“Result 2/3: which regimes emerge?”** — sampled space contains **strongly collapsing and strongly expanding** extremes | Confirms collapse is a **regime**, not a single bug |
| 20 | Stability: smaller γ → stronger damping; **center pull is nonlinear**; contraction: **+center pull + gravity** strongest inward; **shocks / higher transaction rate** more outward | Direct pin-priority guidance |
| 21 | Takeaway: visualization can show concentration; motion remains a thought experiment | Scope boundary |

**Three visual regimes** (earlier slides): **Stable**, **Collapse** (hub concentration / winner-takes-most metaphor), **Outward** (boundary pile-up partly numerical from reflection).

### Playground variables (`SimulationConfig` / CUDA `integrate_cell_force`)

Present in code today:

| Parameter | Default (playground) | Effect on collapse |
|-----------|----------------------|--------------------|
| `gravity` | `0.0022` | Higher → more contraction |
| `softening` | `0.022` | Near-field cap |
| `damping` | `0.982` (multiply vel each frame) | Lower → **stronger** damping → often more stable / less runaway |
| `center_pull` | `0.0035` | `a -= center_pull * x` — **pulls toward origin**; PDF: can **destabilize** either sign; positive → contraction |
| `max_acceleration` / `max_speed` | caps | Prevent force blow-ups that look like collapse explosions |
| `world_radius` + bounce | reflection | Creates **Outward/boundary** artefact noted in PDF |
| Transaction `impulse_scale`, shocks | outward kicks | Counter-concentration metaphorically |

**Verified fact:** playground has **no Hubble/expansion term**. Anti-collapse there is **damping + caps + soft gravity + transaction noise**, not cosmology.

**Technical suggestion:** do **not** blindly copy `center_pull > 0` as “anti-collapse” — PDF Result 3/3 says positive center pull is among the **strongest contraction** drivers. For anti-collapse, prefer **damping**, **softening**, **expansion (Group #1)**, and/or **outward impulses**; treat center pull as a separate “keep cloud framed” control with careful sign/magnitude.

---

## What VL.NBody.CUDA has today vs gaps

| Control | Today | Group #1 | Group #2 |
|---------|-------|----------|----------|
| Gravity | yes | yes (`G`) | yes |
| Time scale / dt | yes | `DT` | `dt` |
| Softening | yes (default ~2) | yes (often large) | yes |
| Expansion `H0` + model | **no** | **yes** | no |
| Velocity damping | **no** | via Hubble drag only | **yes** (`damping`) |
| Center pull | **no** | no | **yes** |
| Accel / speed caps | **no** | no | **yes** |
| Adaptive softening | **no** | **yes** | no |
| Virial IC scale | **no** | **yes** | no |
| Mass remapping (log) | CSV / patch side | **yes** | balance CSV |
| Collapse / expansion metric out | centroid / corner bias only | mean radius + `collapsed` | **Qg** study |
| Transactions / impulses | kernel kept, API removed | connections as IC only | full transaction model |

---

## Recommended pin set for Gamma (implemented — identity defaults)

Priority order for **avoiding unwanted collapse** while keeping artistic control:

### Tier A — highest leverage (match Group #1 “expansion value”)

| Proposed pin | Type | Physics / notes |
|--------------|------|-----------------|
| **Expansion Model** | enum: `None` / `Linear` / `Exponential` | **Default `None`** = current behavior |
| **H0** (Expansion Rate) | float ≥ 0 | **Default `0`**; Forbes preset uses **~0.027** |
| **Softening** | already exists | Unchanged default; Forbes preset documents ε=30 |

Kernel change sketch (all-pairs / BH / grid after gravity `a_g`):

```text
a = a_g / (a_scale^3) - 2 * H_t * v
```

Requires a **simulation time** (accumulate `deltaTime * timeScale`) or a user **Sim Time** pin.

### Tier B — Group #2 artistic stability

| Proposed pin | Type | Notes |
|--------------|------|-------|
| **Damping** | float in (0,1] or decay rate | Playground multiplies `v *= damping` each step; or continuous `dv = -γ v dt` |
| **Center Pull** | float (signed) | `a -= k * x`; warn in help: **positive k tends to collapse** |
| **Max Speed** / **Max Acceleration** | float | Optional safety |

### Tier C — polish / diagnostics

| Proposed pin / output | Notes |
|----------------------|--------|
| **Adaptive Softening** (bool + k, min, max) | Density-boost ε; expensive if naïvely O(N²) — grid/BH approx needed on GPU |
| **Virial Scale On Load** | Bang with Load Bodies |
| **Mean Radius** / **Qg** (output) | `Rg(t)/Rg(0)` live; matches PDF primary metric |
| **Collapsed** (bool out) | Threshold fraction pin (default 0.3) |

### Explicitly out of scope unless requested

- Full transaction / shockwave system (playground) — separate feature; impulses kernel already archived in this repo.
- Box reflection — creates PDF “Outward” boundary artefact; prefer expansion/damping for MoM cloud.

---

## Preserving current behavior + FPS impact (requirement)

**Requirement:** After adding student controls, there must be a way to run **exactly today’s physics**, and **FPS of that path must stay the same** as now (~30 on GridField + large CSV in current patches).

### Can current behavior be kept? — Yes

Today’s dynamics are: softened gravity → integrate velocity/position with `Gravity`, `Time Scale`, `Softening` — **no** expansion, damping, center pull, caps, adaptive ε, or virial rescale.

| Approach | How “current” is selected | Exact same motion? | Maintenance |
|----------|---------------------------|--------------------|-------------|
| **A. Default-off pins (recommended)** | `Expansion Model = None`, `H0 = 0`, `Damping = 1` (or off), `Center Pull = 0`, `Max Speed/Acc = 0` (unlimited), `Adaptive Softening = false`, `Virial On Load = false` | **Yes**, if kernel skips disabled branches | One node; existing patches keep working if new pins default to off |
| **B. Mode enum** | `Stabilization = Off \| Group1 \| Group2 \| Custom` — `Off` forces all extras to identity | **Yes** | Clear UX; still one node |
| **C. Extra “legacy” node** | e.g. keep `NBodyGridFieldSimulation` frozen; add `NBodyGridFieldSimulationStabilized` | **Yes** for legacy node | Duplicated pins/kernels risk drift; **do not** run both nodes in one patch (2× GPU work) |

**Recommended:** **A + optional B** on the **same** GridField / AllPairs / BH nodes. Defaults = current behavior. Student “Forbes stable” is a **preset** (documented pin values or a helper bang), not a forced new default.

**Identity values (must produce bitwise-equivalent accelerations when off):**

| Feature | Identity / off | Active example |
|---------|----------------|----------------|
| Expansion | model `None` **or** `H0 = 0` → `a = a_g` unchanged | Linear + `H0 = 0.027` |
| Hubble drag | skipped when `H0 = 0` | `-2 H(t) v` |
| Group #2 damping | multiply `v` by `1`, or skip | `0.982` per frame (playground) |
| Center pull | `k = 0` | `0.0035` |
| Speed/acc caps | disabled (`≤ 0` means unlimited) | finite caps |
| Adaptive softening | false → scalar Softening only | density_boost |
| Virial | false on Load Bodies | rescale once at load |
| Metrics outs | compute only if requested / every N frames | live `Qg` |

Softening / Gravity / Time Scale stay user-owned; “current patch” also means **keeping the user’s current Softening (e.g. 2)**, not silently switching to student ε=30.

### FPS: what costs what (GridField / large N)

Force evaluation (grid monopole + near field, or BH, or all-pairs) and **per-frame position buffer upload** dominate FPS today. Extra terms must be judged against that.

| Change | When | Cost class | Effect on FPS if **off** (identity) | Effect on FPS if **on** |
|--------|------|------------|--------------------------------------|-------------------------|
| Expansion `a_g/a³ − 2Hv` | every step | **O(N)** after forces | **None** if early-out `H0==0` / model None (no extra kernel args work) | Negligible vs force + DtoH upload at ~200k–287k |
| Accumulate sim time `t` | every step | O(1) | None | None |
| Group #2 damping | every step | **O(N)** | None if skipped | Negligible |
| Center pull | every step | **O(N)** | None if `k==0` | Negligible |
| Max speed / acc | every step | **O(N)** | None if disabled | Negligible |
| Virial on load | Load Bodies only | O(N²) or sampled once | **None** after load | One-time hitch on bang, not sustained FPS |
| Adaptive softening (naive NN) | every K steps | **O(N²)** or heavy | None if off | **Can destroy FPS** at 200k if naive — **must not** ship without grid/BH approx |
| Adaptive softening (via existing grid density) | every K steps | ~O(N) + reuse grid | None if off | Small if K large (e.g. 10–30); measure |
| Mean radius / `Qg` / collapsed | every frame CPU | O(N) DtoH or GPU reduce | None if not wired / throttled | Avoid full position readback every frame; use GPU reduction or update 1–5 Hz |
| Extra legacy **node** + stabilized **node** both Update | every frame | **2× physics** | N/A | **Halves effective FPS** — avoid |

**Verified fact (architecture):** current GridField already pays for CUDA step + pack + DtoH + CommandList upload each frame. An O(N) fuse into the existing integrate/update kernel is in the noise if force cost stays dominant.

**Technical suggestion — FPS-safe design rules:**

1. **Defaults = all extras off** → same kernels path as today (branch or compile-time-equivalent early-out).
2. Implement expansion/damping/center-pull **inside the existing step**, not a second full force pass.
3. **Never** enable adaptive softening by default; if added, reuse GridField cell counts / density, update every K frames.
4. Diagnostics (`Qg`) optional and cheap (GPU reduce or infrequent); do not force Debug Readback.
5. Prefer **one node + mode/presets** over a second always-live node.
6. Acceptance test: same patch, new DLL, all new pins at identity → **FPS and trajectories match** pre-change baseline (within float noise).

### Extra node vs switch — FPS verdict

| Choice | FPS when using “current” look | FPS when using student stack | Risk |
|--------|-------------------------------|------------------------------|------|
| Same node, defaults off | **Same as now** | Same force cost + tiny O(N) | Low |
| Mode enum Off/Group1 | **Same as now** | Same + O(N) | Low |
| Separate legacy node only | **Same as now** | N/A on legacy | Duplicate code |
| Separate stabilized node **in addition** in patch | If both run: **much worse** | OK if only stabilized runs | Easy to mis-wire |

**Conclusion:** Keeping current behavior **and** FPS is compatible with adding Group #1/Group #2 controls **if** identity defaults + early-outs are mandatory, and expensive features stay opt-in. An extra node is optional for clarity but **not** required for FPS; two active sim nodes would hurt FPS.

---

## How to implement the student research in practice

### Workflow suggestion

1. **Port Group #1 expansion** into CUDA kernels used by GridField (primary MoM path) and optionally AllPairs/BH — **gated by `H0==0` / model None**.
2. Add Gamma pins with **identity defaults** (current behavior); document “Forbes stable” preset values separately.
3. Optional **`Damping` / `Center Pull`** from Group #2 — same early-out rule.
4. Expose **`Qg` / mean-radius ratio** (throttled) for tuning.
5. Optional virial on load + adaptive softening (grid-based only) — **off by default**.
6. Acceptance: identity-default FPS/trajectory regression on `GPU_NBodyGridFiled_LoadCSV` class patches.

### Unit / scaling warning

Student `H0 = 0.027` is tied to their `DT`, position scale, and softening. Blind copy into our Forbes geo CSV (~radius O(1)–O(10)) may over- or under-expand. Treat published student defaults as **starting presets**, then retune with `Qg`.

### Collapsing as metaphor vs bug

- **Requirement (artistic):** collapse can be a desired “winner-takes-most” reading (PDF).
- **Requirement (technical):** BH corner collapse from bad trees is a **bug** (already documented separately).
- Nodes should let the user **choose** regime via pins, and **measure** regime via `Qg`, instead of only fighting all contraction.

---

## Mapping: student defaults → first Gamma preset (proposal)

**Current / legacy preset (must match today’s node):**

| Pin | Value |
|-----|-------|
| Expansion Model | **None** |
| H0 | **0** |
| Damping | **off / 1** |
| Center Pull | **0** |
| Adaptive Softening | **false** |
| Virial On Load | **false** |
| Softening / Gravity / Time Scale | **unchanged from user patch** |

**Group #1 final cross-check (“Forbes stable” preset once pins exist):**

| Pin / IC | Student value |
|----------|---------------|
| Softening | **30** |
| H0 | **0.027** (linear expansion) |
| dt | **0.02** (map via Time Scale) |
| Position scale (IC) | **20** (CSV / loader side, not necessarily sim pin) |
| Mass model (IC) | **log** |
| Angular velocity scale (IC) | **0.03** |
| Stabilization on load | **virial + adaptive softening** |
| Barnes–Hut θ | **0.5** |

| Intent | Gravity | Softening | Expansion | H0 | Damping (G2) | Center Pull |
|--------|---------|-----------|-----------|-----|--------------|-------------|
| **Current (FPS-safe identity)** | user | user | **None** | **0** | **off** | **0** |
| Forbes stable (G1 best) | mid | **30** | Linear | **0.027** | off / mild | **0** |
| Slow collapse metaphor | mid | mid | None | 0 | low damp | small + |
| Extra anti-collapse | mid | ≥30 | Linear/Exp | ≥0.027 | mid | 0 |

Calibrate Forbes preset on our `200k` geo CSV with mean-radius ratio after Tier A lands — student N was **3426**, units differ.

---

## Open questions

1. Should expansion act in **comoving** coordinates (Group #1 formula, confirmed in Folie 7) or as a simple **radial kick** `v += H0 * x` (cheaper, less faithful)? *(Both stay FPS-cheap if O(N); comoving is the student-faithful choice.)*
2. Is collapse-as-metaphor a first-class show mode (Folie 19: delay, don’t erase) or only something to avoid?
3. Adaptive softening on GPU: nearest-neighbor every N frames via the GridField occupancy we already have? *(Required for FPS if adaptive ships.)*
4. Port **position_scale / log mass / angular IC** in `NBodyCsvBufferLoader` vs leave to patch-side preprocessing?
5. UX: pin defaults only vs also a **`Stabilization Mode`** enum (`Off` / `ForbesG1` / `Custom`)?

---

## References (paths)

- Group #1 repo: https://github.com/SinanCavusoglu/nBodyModelingSeminar  
- Group #1 Drive folder: https://drive.google.com/drive/folders/1h41BNOMNMRYGCAygHaX5Z_ZYbSk37w1z  
- Group #1 local: `C:\Users\sebas\Downloads\nbody_forbes_onepage_poster.pdf`  
- Group #1 local: `C:\Users\sebas\Downloads\slides-20260723T073252Z-1-001\slides\modeling_seminar_final.pdf`  
- Group #2 PDF: `C:\Users\sebas\Nextcloud\_QUADRATURE\01_PROJECTS\01_Current\2026_Schaufler\money_fmm_presentation_en.pdf`  
- Group #2 playground: `...\N-Body-Bitcoin\money_fmm_playground\money_fmm_playground\`  
- This library: `src/VL.NBody.CUDA/`

---

*Document only. Implementation waits on explicit owner request.*
