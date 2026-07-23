# Credits & acknowledgements

This repository (`mass-of-money-nbod` / **VL.NBody.CUDA**) builds on student research from **Axel Voigt’s math seminar** (DIGS-ILS), which the project owner ([kleinstkariert](https://github.com/kleinstkariert) / Sebastian) joined as lecturer and ran together with Axel Voigt.

**Seminar lead:** [Axel Voigt](https://www.digs-ils.phd/research/research-groups/axel-voigt) (DIGS-ILS research group)

Stabilization controls in VL.NBody.CUDA (expansion / `H0`, virial on load, velocity damping, center pull, max speed, mean-radius diagnostics, and the preset tables under `data/presets/`) were informed by the two student projects below. Full technical mapping: [`docs/research-student-collapse-avoidance.md`](docs/research-student-collapse-avoidance.md).

---

## Group #1 — Forbes N-body / cosmology-style stabilization

**Modeling Seminar** — regularizing collapse tendencies with Forbes billionaire data.

| Person | Role |
|--------|------|
| **Mehmet Emir Karasar** | Student author |
| **Burak Kaan Ozalp** | Student author |
| **Sinan Cavusoglu** | Student author; public code host |

**Primary public repository used for this work:**

- [SinanCavusoglu/nBodyModelingSeminar](https://github.com/SinanCavusoglu/nBodyModelingSeminar)  
- Author GitHub: [github.com/SinanCavusoglu](https://github.com/SinanCavusoglu)

**Contribution to this repo (high level):** comoving expansion model (`a_g / a(t)³ − 2 H(t) v`), linear/exponential scale factor, `H0 ≈ 0.027`, large softening, virial scaling, mass/position/angular IC levers, Barnes–Hut θ ≈ 0.5, collapse / mean-radius metrics.

---

## Group #2 — FMM / Bitcoin as a dynamic particle system

**Presentation:** *Bitcoin as a dynamic particle system* (data, gravity, and transactions as a visual model).

| Person | Role |
|--------|------|
| **Alexander Benedix Robles** | Student author (sole name on the English presentation PDF); GitHub [@alexanderbenedix](https://github.com/alexanderbenedix) |

**Materials used for this work:**

- Presentation PDF: *Bitcoin as a dynamic particle system* (`money_fmm_presentation_en.pdf`)
- Local playground: `money_fmm_playground` (damping, center pull, speed caps, `Qg = Rg(T)/Rg(0)`)
- Author GitHub: [github.com/alexanderbenedix](https://github.com/alexanderbenedix) — *verified fact:* no public `money_fmm` / Bitcoin-particle repo was found on that account at credit time; FMM sources used here were local Schaufler seminar materials.

**Public GitHub invite target for this repo:** [@alexanderbenedix](https://github.com/alexanderbenedix) (same account linked from the PyLIT team page).

**Contribution to this repo (high level):** velocity damping, center pull, max-speed caps, and mean-radius ratio (`Qg`-style) as artistic / regime controls complementary to Group #1 expansion.

---

## How to cite in patches / papers

Please credit **both student teams**, **Axel Voigt’s math seminar**, and this library when using the stabilization pins or student presets.

Suggested short line:

> Stabilization inspired by Modeling Seminar student work (Karasar, Ozalp, Cavusoglu — [nBodyModelingSeminar](https://github.com/SinanCavusoglu/nBodyModelingSeminar); Benedix Robles — FMM/Bitcoin particle study) under Axel Voigt (DIGS-ILS), integrated in VL.NBody.CUDA / Mass of Money.
