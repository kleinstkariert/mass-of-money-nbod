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

        var bhCentroid = RunSimulation(positions, velocities, masses, profile, steps, NBodyPhysicsMode.BarnesHut,
            out var bhAverage);
        var pairsCentroid = RunSimulation(positions, velocities, masses, profile, steps, NBodyPhysicsMode.AllPairs,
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

    static Spread<Vector3> RunSimulationPositions(
        Spread<Vector3> positions,
        Spread<Vector3> velocities,
        Spread<float> masses,
        SimulationProfile profile,
        int steps,
        NBodyPhysicsMode mode)
    {
        using var solver = new CudaNBodySolver();
        solver.EnsureInitialized();
        if (!solver.IsReady)
            throw new InvalidOperationException(solver.LastError);
        solver.SetBodies(positions, velocities, masses);
        solver.PhysicsMode = mode;
        if (mode == NBodyPhysicsMode.BarnesHut)
            solver.EnsureBarnesHutCapacity();
        else if (mode == NBodyPhysicsMode.GridMonopole)
            solver.EnsureGridFieldCapacity();

        for (var s = 0; s < steps; s++)
            solver.Step(profile.DeltaTime, profile.Gravity, profile.TimeScale, profile.Softening);

        return solver.DownloadPositions();
    }

    static Vector3 RunSimulation(
        Spread<Vector3> positions,
        Spread<Vector3> velocities,
        Spread<float> masses,
        SimulationProfile profile,
        int steps,
        NBodyPhysicsMode mode,
        out Vector3 arithmeticAverage)
    {
        using var solver = new CudaNBodySolver();
        solver.EnsureInitialized();
        if (!solver.IsReady)
            throw new InvalidOperationException(solver.LastError);
        solver.SetBodies(positions, velocities, masses);
        solver.PhysicsMode = mode;
        if (mode == NBodyPhysicsMode.BarnesHut)
            solver.EnsureBarnesHutCapacity();
        else if (mode == NBodyPhysicsMode.GridMonopole)
            solver.EnsureGridFieldCapacity();

        for (var s = 0; s < steps; s++)
            solver.Step(profile.DeltaTime, profile.Gravity, profile.TimeScale, profile.Softening);

        arithmeticAverage = Centroid(solver.DownloadPositions());
        return solver.ComputeMassCentroid();
    }

    public sealed record BenchmarkResult(
        int BodyCount,
        int Steps,
        int WarmupSteps,
        double BarnesHutMsPerStep,
        double GridMsPerStep,
        double AllPairsMsPerStep,
        string BarnesHutPath,
        string GridPath,
        string DeviceName);

    public static BenchmarkResult RunBenchmark(int bodyCount, int steps = 120, int warmupSteps = 20)
    {
        var profile = SimulationProfile.For("gamma");
        var (positions, velocities, masses) = CreateDataset(bodyCount, profile);

        double TimeMode(NBodyPhysicsMode mode, out string physicsPath)
        {
            using var solver = new CudaNBodySolver();
            solver.EnsureInitialized();
            if (!solver.IsReady)
                throw new InvalidOperationException(solver.LastError);
            solver.SetBodies(positions, velocities, masses);
            solver.PhysicsMode = mode;
            if (mode == NBodyPhysicsMode.BarnesHut)
                solver.EnsureBarnesHutCapacity();
            else if (mode == NBodyPhysicsMode.GridMonopole)
                solver.EnsureGridFieldCapacity();

            for (var w = 0; w < warmupSteps; w++)
                solver.Step(profile.DeltaTime, profile.Gravity, profile.TimeScale, profile.Softening);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (var s = 0; s < steps; s++)
                solver.Step(profile.DeltaTime, profile.Gravity, profile.TimeScale, profile.Softening);
            solver.FlushGpu();
            sw.Stop();
            physicsPath = solver.PhysicsPath;
            return sw.Elapsed.TotalMilliseconds / steps;
        }

        var bhMs = TimeMode(NBodyPhysicsMode.BarnesHut, out var bhPath);
        var gridMs = TimeMode(NBodyPhysicsMode.GridMonopole, out var gridPath);
        var pairsMs = TimeMode(NBodyPhysicsMode.AllPairs, out _);
        using var probe = new CudaNBodySolver();
        probe.EnsureInitialized();

        return new BenchmarkResult(
            bodyCount,
            steps,
            warmupSteps,
            bhMs,
            gridMs,
            pairsMs,
            bhPath,
            gridPath,
            probe.DeviceName);
    }

    public static string FormatBenchmark(BenchmarkResult r) =>
        $"""
         N={r.BodyCount} steps={r.Steps} warmup={r.WarmupSteps}
         barnes-hut ({r.BarnesHutPath}): {r.BarnesHutMsPerStep:F2} ms/step ({1000.0 / r.BarnesHutMsPerStep:F1} steps/s)
         grid ({r.GridPath}):         {r.GridMsPerStep:F2} ms/step ({1000.0 / r.GridMsPerStep:F1} steps/s)
         all-pairs:                   {r.AllPairsMsPerStep:F2} ms/step ({1000.0 / r.AllPairsMsPerStep:F1} steps/s)
         device: {r.DeviceName}
         """;

    public sealed record MotionResult(
        int BodyCount,
        int Steps,
        float MaxBhDisplacement,
        float MaxPairsDisplacement,
        float MeanBhDisplacement,
        float MeanPairsDisplacement,
        float MaxAccelRelError,
        bool BhMoves,
        bool Passed);

    /// <summary>Quick headless motion check (no Gamma / Stride required).</summary>
    public static MotionResult RunMotionCheck(int bodyCount, int steps = 200, string profileName = "gamma")
    {
        var profile = SimulationProfile.For(profileName);
        var (positions, velocities, masses) = CreateDataset(bodyCount, profile);

        float maxRel = 0f;
        using (var compare = new CudaNBodySolver())
        {
            compare.EnsureInitialized();
            if (!compare.IsReady)
                throw new InvalidOperationException(compare.LastError);
            compare.SetBodies(positions, velocities, masses);
            maxRel = compare.CompareForceKernels(profile.Gravity, profile.Softening).MaxRelativeError;
        }

        var bhPos = RunSimulationPositions(positions, velocities, masses, profile, steps, NBodyPhysicsMode.BarnesHut);
        var pairsPos = RunSimulationPositions(positions, velocities, masses, profile, steps, NBodyPhysicsMode.AllPairs);

        var maxBh = 0f;
        var maxPairs = 0f;
        var sumBh = 0f;
        var sumPairs = 0f;
        var n = Math.Min(bhPos.Count, pairsPos.Count);
        for (var i = 0; i < n; i++)
        {
            var dbh = (bhPos[i] - positions[i]).Length();
            var dp = (pairsPos[i] - positions[i]).Length();
            maxBh = MathF.Max(maxBh, dbh);
            maxPairs = MathF.Max(maxPairs, dp);
            sumBh += dbh;
            sumPairs += dp;
        }

        var meanBh = n > 0 ? sumBh / n : 0f;
        var bhMoves = maxBh > 1e-4f;
        var passed = bhMoves && maxBh > maxPairs * 0.05f;

        return new MotionResult(bodyCount, steps, maxBh, maxPairs, meanBh, sumPairs / Math.Max(n, 1),
            maxRel, bhMoves, passed);
    }

    public sealed record GridStabilityResult(
        int BodyCount,
        int Steps,
        float InitialCloudRadius,
        float GridMaxRadius,
        float GridFinalRadius,
        float GridComDrift,
        float AllPairsMaxRadius,
        float AllPairsFinalRadius,
        bool ParticlesMove,
        bool Passed);

    /// <summary>Grid monopole should not eject worse than all-pairs on the same dataset.</summary>
    public static GridStabilityResult RunGridStabilityCheck(int bodyCount, int steps = 400, string profileName = "gamma")
    {
        var profile = SimulationProfile.For(profileName);
        var (positions, velocities, masses) = CreateDataset(bodyCount, profile);
        var initialCom = MassCentroid(positions, masses);
        var initialRadius = MaxRadius(positions, initialCom);

        float RunMode(NBodyPhysicsMode mode, out float finalRadius, out float comDrift)
        {
            using var solver = new CudaNBodySolver();
            solver.EnsureInitialized();
            if (!solver.IsReady)
                throw new InvalidOperationException(solver.LastError);
            solver.SetBodies(positions, velocities, masses);
            solver.PhysicsMode = mode;
            if (mode == NBodyPhysicsMode.GridMonopole)
                solver.EnsureGridFieldCapacity();
            else if (mode == NBodyPhysicsMode.BarnesHut)
                solver.EnsureBarnesHutCapacity();

            var maxRadius = initialRadius;
            for (var s = 0; s < steps; s++)
            {
                solver.Step(profile.DeltaTime, profile.Gravity, profile.TimeScale, profile.Softening);
                if (s % 20 == 19 || s == steps - 1)
                {
                    var pos = solver.DownloadPositions();
                    var com = MassCentroid(pos, masses);
                    maxRadius = MathF.Max(maxRadius, MaxRadius(pos, com));
                }
            }

            var finalPos = solver.DownloadPositions();
            var finalCom = MassCentroid(finalPos, masses);
            finalRadius = MaxRadius(finalPos, finalCom);
            comDrift = (finalCom - initialCom).Length();
            return maxRadius;
        }

        var gridMax = RunMode(NBodyPhysicsMode.GridMonopole, out var gridFinal, out var gridDrift);
        var pairsMax = RunMode(NBodyPhysicsMode.AllPairs, out var pairsFinal, out _);
        var finalPos = RunSimulationPositions(positions, velocities, masses, profile, steps, NBodyPhysicsMode.GridMonopole);
        var particlesMove = MaxDisplacement(positions, finalPos) > 1e-3f;
        var passed = particlesMove && gridMax <= pairsMax * 1.35f && gridFinal <= pairsFinal * 1.35f;

        return new GridStabilityResult(
            bodyCount, steps, initialRadius, gridMax, gridFinal, gridDrift,
            pairsMax, pairsFinal, particlesMove, passed);
    }

    static float MaxRadius(Spread<Vector3> positions, Vector3 center)
    {
        var max = 0f;
        foreach (var p in positions)
            max = MathF.Max(max, (p - center).Length());
        return max;
    }

    static float MaxDisplacement(Spread<Vector3> initial, Spread<Vector3> final)
    {
        var n = Math.Min(initial.Count, final.Count);
        var max = 0f;
        for (var i = 0; i < n; i++)
            max = MathF.Max(max, (final[i] - initial[i]).Length());
        return max;
    }

    public static string FormatGridStability(GridStabilityResult r) =>
        $"""
         N={r.BodyCount} steps={r.Steps} profile=gamma
         initialRadius={r.InitialCloudRadius:F4}
         grid:     max={r.GridMaxRadius:F4} final={r.GridFinalRadius:F4} comDrift={r.GridComDrift:F4}
         all-pairs max={r.AllPairsMaxRadius:F4} final={r.AllPairsFinalRadius:F4}
         particlesMove={r.ParticlesMove} passed={r.Passed} (grid within 1.35x all-pairs)
         """;

    public static string FormatMotion(MotionResult r) =>
        $"""
         N={r.BodyCount} steps={r.Steps} profile=gamma
         force maxRelErr={r.MaxAccelRelError:F4}
         max displacement  bh={r.MaxBhDisplacement:F6}  pairs={r.MaxPairsDisplacement:F6}
         mean displacement bh={r.MeanBhDisplacement:F6}  pairs={r.MeanPairsDisplacement:F6}
         bhMoves={r.BhMoves} passed={r.Passed}
         """;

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
