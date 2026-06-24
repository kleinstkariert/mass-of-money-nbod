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
    string runtimeError = "";

    /// <summary>
    /// Main simulation node. Wire <paramref name="graphicsDevice"/> from Stride and connect
    /// <see cref="positionsBuffer"/> to Fuse <c>BufferIn</c> for zero-copy rendering.
    /// Check <see cref="initError"/> via an IOBox on that output pin.
    /// </summary>
    public void Update(
        out bool isGpuReady,
        out int bodyCount,
        out Spread<Vector3> positions,
        out Stride.Graphics.Buffer? positionsBuffer,
        out string initError,
        out string deviceInfo,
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
        positions = Spread.Create<Vector3>();
        positionsBuffer = null;
        bodyCount = solver.BodyCount;
        deviceInfo = "";
        runtimeError = "";

        if (graphicsDevice == null)
        {
            isGpuReady = false;
            initError = "Graphics Device not connected — wire Stride GraphicsDevice node first.";
            return;
        }

        solver.BindRenderDevice(graphicsDevice);
        solver.EnsureInitialized();

        isGpuReady = solver.IsReady;
        deviceInfo = solver.DeviceName;
        initError = solver.LastError;

        if (!isGpuReady)
            return;

        try
        {
            var ringCount = ringBodyCount < 2 ? 512 : ringBodyCount;

            if (loadBodies && bodyPositions.Count > 0)
                solver.SetBodies(bodyPositions, bodyVelocities, bodyMasses);
            else if (forceRingSetup || bodyCount == 0)
                solver.SetRing(ringCount, ringRadius, gravity);

            bodyCount = solver.BodyCount;
            if (bodyCount == 0)
                return;

            if (impulseStrength != 0f && impulses.Count > 0)
                solver.ApplyImpulses(impulses, impulseStrength);

            solver.Step(deltaTime, gravity, timeScale, softening);
            solver.SyncRenderBuffer();
            positionsBuffer = solver.PositionsBuffer;
            if (debugReadback)
                positions = solver.DownloadPositions();
            bodyCount = solver.BodyCount;
            initError = solver.LastError;
        }
        catch (Exception ex)
        {
            runtimeError = ex.Message;
            initError = CombineErrors(solver.LastError, runtimeError);
            positionsBuffer ??= solver.PositionsBuffer;
            if (debugReadback && positions.Count == 0)
                positions = solver.DownloadPositionsFromHost();
        }
    }

    static string CombineErrors(string init, string runtime)
    {
        if (string.IsNullOrEmpty(init))
            return runtime;
        if (string.IsNullOrEmpty(runtime))
            return init;
        return $"{init} | {runtime}";
    }

    public void Dispose() => solver.Dispose();
}
