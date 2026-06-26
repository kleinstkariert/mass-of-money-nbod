namespace VL.NBody.CUDA;

/// <summary>Headless BH vs all-pairs validation (no Gamma required).</summary>
public sealed class NBodyPhysicsValidation
{
    public const float MaxComDrift = 0.1f;
    public const float DefaultDurationSeconds = 10f;

    public sealed record Result(
        int BodyCount,
        string Profile,
        float DurationSeconds,
        int Steps,
        float MaxAccelRelError,
        float MeanAccelRelError,
        Vector3 InitialCom,
        Vector3 InitialAverage,
        Vector3 AfterBhCom,
        Vector3 AfterBhAverage,
        Vector3 AfterPairsCom,
        Vector3 AfterPairsAverage,
        float BhComDrift,
        float PairsComDrift,
        float CentroidDelta,
        bool Passed);

    public static Result Run(int bodyCount, string profile = "gamma", float durationSeconds = DefaultDurationSeconds)
    {
        var p = SimulationProfile.For(profile);
        return RunWithProfile(bodyCount, p, durationSeconds);
    }

    public static Result RunWithProfile(int bodyCount, SimulationProfile profile, float durationSeconds = DefaultDurationSeconds)
    {
        var steps = profile.StepsForDuration(durationSeconds);
        var (positions, velocities, masses) = CreateDataset(bodyCount, profile);
        var initialCom = MassCentroid(positions, masses);
        var initialAverage = Centroid(positions);

        BarnesHutSolver.ForceCpuMortonSort = profile.Name.Equals("grid", StringComparison.OrdinalIgnoreCase);
        try
        {
        float maxRel = 0f, meanRel = 0f;
        using (var compareSolver = new CudaNBodySolver())
        {
            compareSolver.EnsureInitialized();
            if (!compareSolver.IsReady)
                throw new InvalidOperationException(compareSolver.LastError);
            compareSolver.SetBodies(positions, velocities, masses);
            var compare = compareSolver.CompareForceKernels(profile.Gravity, profile.Softening);
            maxRel = compare.MaxRelativeError;
            meanRel = compare.MeanRelativeError;
        }

        var bhCentroid = RunSimulation(positions, velocities, masses, profile, steps, barnesHut: true,
            out var bhAverage);
        var pairsCentroid = RunSimulation(positions, velocities, masses, profile, steps, barnesHut: false,
            out var pairsAverage);

        var bhDrift = (bhCentroid - initialCom).Length();
        var pairsDrift = (pairsCentroid - initialCom).Length();
        var centroidDelta = (bhCentroid - pairsCentroid).Length();

        // COM must stay near initial (momentum conservation). BH must match all-pairs.
        var passed = bhDrift < MaxComDrift
                     && pairsDrift < MaxComDrift
                     && centroidDelta < 0.05f
                     && AllComponentsReasonable(bhCentroid, initialCom)
                     && AllComponentsReasonable(pairsCentroid, initialCom);

        return new Result(
            bodyCount,
            profile.Name,
            durationSeconds,
            steps,
            maxRel,
            meanRel,
            initialCom,
            initialAverage,
            bhCentroid,
            bhAverage,
            pairsCentroid,
            pairsAverage,
            bhDrift,
            pairsDrift,
            centroidDelta,
            passed);
        }
        finally
        {
            BarnesHutSolver.ForceCpuMortonSort = false;
        }
    }

    static bool AllComponentsReasonable(Vector3 current, Vector3 initial)
    {
        // User heuristic: all dims same sign far from start hints corner collapse.
        var d = current - initial;
        if (MathF.Abs(d.X) < MaxComDrift && MathF.Abs(d.Y) < MaxComDrift && MathF.Abs(d.Z) < MaxComDrift)
            return true;
        var allNegative = d.X < -MaxComDrift && d.Y < -MaxComDrift && d.Z < -MaxComDrift;
        var allPositive = d.X > MaxComDrift && d.Y > MaxComDrift && d.Z > MaxComDrift;
        return !(allNegative || allPositive);
    }

    static Vector3 RunSimulation(
        Spread<Vector3> positions,
        Spread<Vector3> velocities,
        Spread<float> masses,
        SimulationProfile profile,
        int steps,
        bool barnesHut,
        out Vector3 arithmeticAverage)
    {
        using var solver = new CudaNBodySolver();
        solver.EnsureInitialized();
        if (!solver.IsReady)
            throw new InvalidOperationException(solver.LastError);
        solver.SetBodies(positions, velocities, masses);
        solver.UseBarnesHut = barnesHut;
        solver.ForceAllPairsOnly(false);

        for (var s = 0; s < steps; s++)
            solver.Step(profile.DeltaTime, profile.Gravity, profile.TimeScale, profile.Softening);

        arithmeticAverage = Centroid(solver.DownloadPositions());
        return solver.ComputeMassCentroid();
    }

    public static string Format(Result r) =>
        $"""
         profile={r.Profile} bodies={r.BodyCount} duration={r.DurationSeconds:F1}s steps={r.Steps} passed={r.Passed}
         accel maxRelErr={r.MaxAccelRelError:F4} meanRelErr={r.MeanAccelRelError:F4}
         COM initial=({r.InitialCom.X:F4},{r.InitialCom.Y:F4},{r.InitialCom.Z:F4})
         COM bh=({r.AfterBhCom.X:F4},{r.AfterBhCom.Y:F4},{r.AfterBhCom.Z:F4}) drift={r.BhComDrift:F4}
         COM pairs=({r.AfterPairsCom.X:F4},{r.AfterPairsCom.Y:F4},{r.AfterPairsCom.Z:F4}) drift={r.PairsComDrift:F4}
         avg bh=({r.AfterBhAverage.X:F4},{r.AfterBhAverage.Y:F4},{r.AfterBhAverage.Z:F4})
         avg pairs=({r.AfterPairsAverage.X:F4},{r.AfterPairsAverage.Y:F4},{r.AfterPairsAverage.Z:F4})
         delta COM={r.CentroidDelta:F4} (limit drift<{MaxComDrift}, delta<0.05)
         """;

    static Vector3 Centroid(Spread<Vector3> positions)
    {
        if (positions.Count == 0)
            return Vector3.Zero;
        var sum = Vector3.Zero;
        foreach (var p in positions)
            sum += p;
        return sum / positions.Count;
    }

    static Vector3 MassCentroid(Spread<Vector3> positions, Spread<float> masses)
    {
        var totalMass = 0f;
        var sum = Vector3.Zero;
        var n = Math.Min(positions.Count, masses.Count);
        for (var i = 0; i < n; i++)
        {
            var m = masses[i];
            totalMass += m;
            sum += positions[i] * m;
        }
        return totalMass > 0f ? sum / totalMass : Vector3.Zero;
    }

    static (Spread<Vector3> pos, Spread<Vector3> vel, Spread<float> mass) CreateDataset(int n, SimulationProfile profile)
    {
        var pos = new SpreadBuilder<Vector3>(n);
        var vel = new SpreadBuilder<Vector3>(n);
        var mass = new SpreadBuilder<float>(n);
        var rng = new Random(profile.Seed);

        if (profile.Name.Equals("gamma", StringComparison.OrdinalIgnoreCase))
        {
            var half = profile.BoxSize * 0.5f;
            for (var i = 0; i < n; i++)
            {
                pos.Add(new Vector3(
                    profile.Center.X + (float)(rng.NextDouble() * 2 - 1) * half.X,
                    profile.Center.Y + (float)(rng.NextDouble() * 2 - 1) * half.Y,
                    profile.Center.Z + (float)(rng.NextDouble() * 2 - 1) * half.Z));
                vel.Add(Vector3.Zero);
                mass.Add(profile.MassCenter + (float)(rng.NextDouble() - 0.5) * profile.MassWidth);
            }
        }
        else if (profile.Name.Equals("grid", StringComparison.OrdinalIgnoreCase))
        {
            var side = (int)Math.Ceiling(Math.Pow(n, 1.0 / 3.0));
            var spacing = 1f;
            var origin = -0.5f * side * spacing;
            var count = 0;
            for (var z = 0; z < side && count < n; z++)
            for (var y = 0; y < side && count < n; y++)
            for (var x = 0; x < side && count < n; x++)
            {
                pos.Add(new Vector3(origin + x * spacing, origin + y * spacing, origin + z * spacing));
                vel.Add(Vector3.Zero);
                mass.Add(1f);
                count++;
            }
        }
        else
        {
            for (var i = 0; i < n; i++)
            {
                pos.Add(new Vector3(
                    (float)(rng.NextDouble() * 20 - 10),
                    (float)(rng.NextDouble() * 20 - 10),
                    (float)(rng.NextDouble() * 20 - 10)));
                vel.Add(Vector3.Zero);
                mass.Add(1f);
            }
        }

        return (pos.ToSpread(), vel.ToSpread(), mass.ToSpread());
    }

    public sealed class SimulationProfile
    {
        public string Name { get; init; } = "grid";
        public float DeltaTime { get; init; } = 0.016f;
        public float Gravity { get; init; } = 1f;
        public float TimeScale { get; init; } = 1f;
        public float Softening { get; init; } = 2f;
        public int Seed { get; init; } = 42;
        public Vector3 Center { get; init; } = Vector3.Zero;
        public Vector3 BoxSize { get; init; } = new(10, 10, 10);
        public float MassCenter { get; init; } = 0.95f;
        public float MassWidth { get; init; } = 0.11f;

        public float StepDt => DeltaTime * TimeScale;

        public int StepsForDuration(float seconds)
            => Math.Max(1, (int)Math.Ceiling(seconds / Math.Max(StepDt, 1e-6f)));

        public static SimulationProfile For(string name) => name.ToLowerInvariant() switch
        {
            "gamma" => new SimulationProfile
            {
                Name = "gamma",
                DeltaTime = 0.0016f,
                Gravity = 3f,
                TimeScale = 3f,
                Softening = 1f,
                Seed = 5,
                Center = Vector3.Zero,
                BoxSize = new Vector3(10, 10, 10),
                MassCenter = 0.95f,
                MassWidth = 0.11f
            },
            "random" => new SimulationProfile { Name = "random", Seed = 42 },
            _ => new SimulationProfile { Name = "grid" }
        };
    }
}
