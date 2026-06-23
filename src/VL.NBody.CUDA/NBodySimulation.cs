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
    /// Main simulation node. Auto-creates the ring test when GPU is ready and body count is zero.
    /// </summary>
    public void Update(
        out bool isGpuReady,
        out int bodyCount,
        out Spread<Vector3> positions,
        out string initError,
        float deltaTime,
        float gravity,
        float timeScale,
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

        if (forceRingSetup || bodyCount == 0)
            solver.SetRing(ringBodyCount, ringRadius);

        bodyCount = solver.BodyCount;
        if (bodyCount == 0)
            return;

        solver.Step(deltaTime, gravity, timeScale);
        positions = solver.DownloadPositions();
    }

    public void Dispose() => solver.Dispose();
}
