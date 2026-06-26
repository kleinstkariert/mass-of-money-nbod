namespace VL.NBody.CUDA;

/// <summary>Headless BH vs all-pairs validation (no Gamma required).</summary>
public sealed class NBodyPhysicsValidation
{
  public sealed record Result(
      int BodyCount,
      string Profile,
      float MaxAccelRelError,
      float MeanAccelRelError,
      Vector3 InitialCentroid,
      Vector3 AfterBhCentroid,
      Vector3 AfterPairsCentroid,
      float BhCentroidDrift,
      float PairsCentroidDrift,
      float CentroidDelta,
      float BhCornerBias,
      float PairsCornerBias,
      bool Passed);

  public static Result Run(int bodyCount, string profile = "grid", int steps = 120)
  {
    var p = SimulationProfile.For(profile);
    return RunWithProfile(bodyCount, p, steps);
  }

  public static Result RunWithProfile(int bodyCount, SimulationProfile profile, int steps = 120)
  {
    using var solver = new CudaNBodySolver();
    solver.EnsureInitialized();
    if (!solver.IsReady)
      throw new InvalidOperationException(solver.LastError);

    var (positions, velocities, masses) = CreateDataset(bodyCount, profile);
    solver.SetBodies(positions, velocities, masses);

    var compare = solver.CompareForceKernels(profile.Gravity, profile.Softening);
    var initialCentroid = MassCentroid(positions, masses);
    var cornerDir = CornerDirection(positions, initialCentroid);

    for (var s = 0; s < steps; s++)
      solver.Step(profile.DeltaTime, profile.Gravity, profile.TimeScale, profile.Softening);
    var bhCentroid = Centroid(solver.DownloadPositions());

    solver.ResetToInitialState();
    solver.ForceAllPairsOnly(true);
    for (var s = 0; s < steps; s++)
      solver.Step(profile.DeltaTime, profile.Gravity, profile.TimeScale, profile.Softening);
    var pairsCentroid = Centroid(solver.DownloadPositions());
    solver.ForceAllPairsOnly(false);

    var bhDrift = (bhCentroid - initialCentroid).Length();
    var bhCornerBias = Vector3.Dot(bhCentroid - initialCentroid, cornerDir);
    var pairsDrift = (pairsCentroid - initialCentroid).Length();
    var pairsCornerBias = Vector3.Dot(pairsCentroid - initialCentroid, cornerDir);
    var centroidDelta = (bhCentroid - pairsCentroid).Length();
    var cornerBiasDelta = MathF.Abs(bhCornerBias - pairsCornerBias);

    // Normal drift toward collective center is OK; corner collapse = BH corner bias >> pairs.
    var passed = centroidDelta < 1f + pairsDrift * 0.35f
                 && cornerBiasDelta < 0.5f + pairsDrift * 0.35f
                 && MathF.Abs(bhCornerBias) < MathF.Abs(pairsCornerBias) * 2f + 0.5f;

    return new Result(
        bodyCount,
        profile.Name,
        compare.MaxRelativeError,
        compare.MeanRelativeError,
        initialCentroid,
        bhCentroid,
        pairsCentroid,
        bhDrift,
        pairsDrift,
        centroidDelta,
        bhCornerBias,
        pairsCornerBias,
        passed);
  }

  public static string RunAndFormat(int bodyCount, string profile = "grid", int steps = 120)
  {
    var r = Run(bodyCount, profile, steps);
    return Format(r);
  }

  public static string Format(Result r) =>
      $"""
       profile={r.Profile} bodies={r.BodyCount} passed={r.Passed}
       accel maxRelErr={r.MaxAccelRelError:F4} meanRelErr={r.MeanAccelRelError:F4}
       centroid initial=({r.InitialCentroid.X:F3},{r.InitialCentroid.Y:F3},{r.InitialCentroid.Z:F3})
       centroid bh=({r.AfterBhCentroid.X:F3},{r.AfterBhCentroid.Y:F3},{r.AfterBhCentroid.Z:F3}) drift={r.BhCentroidDrift:F4} cornerBias={r.BhCornerBias:F4}
       centroid pairs=({r.AfterPairsCentroid.X:F3},{r.AfterPairsCentroid.Y:F3},{r.AfterPairsCentroid.Z:F3}) drift={r.PairsCentroidDrift:F4} cornerBias={r.PairsCornerBias:F4}
       delta centroid={r.CentroidDelta:F4} delta cornerBias={MathF.Abs(r.BhCornerBias - r.PairsCornerBias):F4}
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

  static Vector3 CornerDirection(Spread<Vector3> positions, Vector3 centroid)
  {
    if (positions.Count == 0)
      return Vector3.Zero;
    var min = positions[0];
    var max = positions[0];
    foreach (var p in positions)
    {
      min = Vector3.Min(min, p);
      max = Vector3.Max(max, p);
    }
    var toMin = min - centroid;
    var toMax = max - centroid;
    var useMin = toMin.LengthSquared() >= toMax.LengthSquared();
    var dir = useMin ? toMin : toMax;
    return dir.LengthSquared() > 1e-12f ? Vector3.Normalize(dir) : Vector3.Zero;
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
