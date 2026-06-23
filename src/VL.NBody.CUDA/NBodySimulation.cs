namespace VL.NBody.CUDA;

/// <summary>
/// GPU N-body simulation for Mass of Money.
/// Use one node instance per simulation — do not chain separate fragment nodes.
/// </summary>
[ProcessNode]
public sealed class NBodySimulation : IDisposable
{
    readonly CudaNBodySolver solver = new();

    /// <summary>
    /// Main simulation node. Bang <paramref name="loadBodies"/> after CSV parse to upload a dataset.
    /// Auto-creates the ring test when GPU is ready, body count is zero, and no CSV load is requested.
    /// </summary>
    public void Update(
        out bool isGpuReady,
        out int bodyCount,
        out Spread<Vector3> positions,
        out string initError,
        float deltaTime,
        float gravity,
        float timeScale,
        Spread<Vector3> bodyPositions,
        Spread<Vector3> bodyVelocities,
        Spread<float> bodyMasses,
        bool loadBodies,
        Spread<Vector3> impulses,
        float impulseStrength,
        float softening = 2f,
        int ringBodyCount = 512,
        float ringRadius = 10f,
        bool forceRingSetup = false)
    {
        isGpuReady = solver.IsReady;
        initError = solver.LastError;
        bodyCount = solver.BodyCount;
        positions = Spread.Create<Vector3>();

        if (!isGpuReady)
            return;

        if (loadBodies && bodyPositions.Count > 0)
            solver.SetBodies(bodyPositions, bodyVelocities, bodyMasses);
        else if (forceRingSetup || bodyCount == 0)
            solver.SetRing(ringBodyCount, ringRadius, gravity);

        bodyCount = solver.BodyCount;
        if (bodyCount == 0)
            return;

        if (impulseStrength != 0f && impulses.Count > 0)
            solver.ApplyImpulses(impulses, impulseStrength);

        solver.Step(deltaTime, gravity, timeScale, softening);
        positions = solver.DownloadPositions();
        bodyCount = solver.BodyCount;
    }

    public void Dispose() => solver.Dispose();
}
