namespace VL.NBody.CUDA;

/// <summary>
/// GPU N-body simulation for Mass of Money.
/// Physics runs on CUDA; use Fuse/Stride downstream for look and lighting.
/// </summary>
[ProcessNode]
public sealed class NBodySimulation : IDisposable
{
    readonly CudaNBodySolver solver = new();

    /// <summary>True when CUDA + embedded PTX initialized successfully.</summary>
    public bool IsGpuReady => solver.IsReady;

    public int BodyCount => solver.BodyCount;

    /// <summary>Upload initial state from spreads (e.g. parsed CSV in your patch).</summary>
    public void SetBodies(Spread<Vector3> positions, Spread<Vector3> velocities, Spread<float> masses)
        => solver.SetBodies(positions, velocities, masses);

    /// <summary>Create a ring of N bodies for GPU sanity tests (default N=512).</summary>
    public void SetRingTest(int bodyCount = 512, float radius = 10f)
    {
        if (bodyCount < 2)
            bodyCount = 2;

        var positions = new SpreadBuilder<Vector3>(bodyCount);
        var velocities = new SpreadBuilder<Vector3>(bodyCount);
        var masses = new SpreadBuilder<float>(bodyCount);

        for (var i = 0; i < bodyCount; i++)
        {
            var angle = (float)(2.0 * Math.PI * i / bodyCount);
            var x = radius * MathF.Cos(angle);
            var y = radius * MathF.Sin(angle);
            var tangent = new Vector3(-MathF.Sin(angle), MathF.Cos(angle), 0f);
            positions.Add(new Vector3(x, y, 0f));
            velocities.Add(tangent * 0.05f);
            masses.Add(1f);
        }

        SetBodies(positions.ToSpread(), velocities.ToSpread(), masses.ToSpread());
    }

    /// <summary>Advance simulation. Wire gravity, timeScale, and base deltaTime from your patch.</summary>
    public void Step(float deltaTime, float gravity, float timeScale)
        => solver.Step(deltaTime, gravity, timeScale);

    /// <summary>Add velocity kicks (e.g. when dataset changes). impulseStrength scales the input vectors.</summary>
    public void ApplyImpulses(Spread<Vector3> impulses, float impulseStrength)
        => solver.ApplyImpulses(impulses, impulseStrength);

    /// <summary>Positions after last step (GPU readback). Prefer Stride/Fuse buffer path later.</summary>
    public Spread<Vector3> GetPositions()
        => solver.DownloadPositions();

    public void Dispose() => solver.Dispose();
}
