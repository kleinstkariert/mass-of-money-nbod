using Stride.Graphics;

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
    /// Main simulation node. Wire <paramref name="graphicsDevice"/> from Stride and connect
    /// <see cref="positionsBuffer"/> to Fuse <c>BufferToRenderEntity</c> for zero-copy rendering.
    /// </summary>
    public void Update(
        out bool isGpuReady,
        out int bodyCount,
        out Spread<Vector3> positions,
        out Stride.Graphics.Buffer? positionsBuffer,
        out string initError,
        GraphicsDevice graphicsDevice,
        float deltaTime,
        float gravity,
        float timeScale,
        Spread<Vector3> bodyPositions,
        Spread<Vector3> bodyVelocities,
        Spread<float> bodyMasses,
        bool loadBodies,
        Spread<Vector3> impulses,
        float impulseStrength,
        bool debugReadback = false,
        float softening = 2f,
        int ringBodyCount = 512,
        float ringRadius = 10f,
        bool forceRingSetup = false)
    {
        isGpuReady = solver.IsReady;
        initError = solver.LastError;
        bodyCount = solver.BodyCount;
        positions = Spread.Create<Vector3>();
        positionsBuffer = null;

        if (!isGpuReady)
            return;

        if (graphicsDevice != null)
            solver.BindRenderDevice(graphicsDevice);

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
        positionsBuffer = solver.PositionsBuffer;
        if (debugReadback)
            positions = solver.DownloadPositions();
        bodyCount = solver.BodyCount;
    }

    public void Dispose() => solver.Dispose();
}
