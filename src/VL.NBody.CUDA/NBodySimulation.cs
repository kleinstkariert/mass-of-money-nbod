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
    /// <see cref="positionsBuffer"/> to Fuse <c>BufferIn</c> for rendering.
    /// Check <see cref="initError"/> via an IOBox on that output pin.
    /// </summary>
    public void Update(
        out bool isGpuReady,
        out int bodyCount,
        out Spread<Vector3> positions,
        out Stride.Graphics.Buffer? positionsBuffer,
        out string initError,
        out string deviceInfo,
        out Vector3 positionAverage,
        out float cornerBias,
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
        bool useBarnesHut = false,
        float softening = 2f)
    {
        positions = Spread.Create<Vector3>();
        positionsBuffer = null;
        bodyCount = solver.BodyCount;
        deviceInfo = "";
        runtimeError = "";
        positionAverage = Vector3.Zero;
        cornerBias = 0f;

        solver.UseBarnesHut = useBarnesHut;
        solver.ForceAllPairsOnly(false);

        if (graphicsDevice == null)
        {
            isGpuReady = false;
            initError = "Graphics Device not connected — wire Stride GraphicsDevice node first.";
            return;
        }

        solver.BindRenderDevice(graphicsDevice);
        solver.EnsureInitialized();

        isGpuReady = solver.IsReady;
        deviceInfo = string.IsNullOrEmpty(solver.DeviceName)
            ? solver.PhysicsPath
            : $"{solver.DeviceName} | {solver.PhysicsPath}";
        initError = solver.LastError;

        if (!isGpuReady)
            return;

        try
        {
            if (loadBodies && bodyPositions.Count > 0)
                solver.SetBodies(bodyPositions, bodyVelocities, bodyMasses);

            bodyCount = solver.BodyCount;
            if (bodyCount == 0)
                return;

            if (impulseStrength != 0f && impulses.Count > 0)
                solver.ApplyImpulses(impulses, impulseStrength);

            if (useBarnesHut)
                solver.EnsureBarnesHutCapacity();

            solver.Step(deltaTime, gravity, timeScale, softening);
            solver.SyncRenderBuffer();
            positionsBuffer = solver.PositionsBuffer;
            positionAverage = solver.ComputeMassCentroid();
            cornerBias = Vector3.Dot(positionAverage - solver.InitialCentroid, solver.CornerDirection);
            MaybeAppendPhysicsTrace(bodyCount, positionAverage, cornerBias, deviceInfo);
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

    static void MaybeAppendPhysicsTrace(int bodyCount, Vector3 average, float bias, string deviceInfo)
    {
        var path = Environment.GetEnvironmentVariable("NBODY_TRACE_PATH");
        if (string.IsNullOrWhiteSpace(path))
            return;
        var line = $"{DateTime.Now:O}\t{bodyCount}\t{average.X:F4}\t{average.Y:F4}\t{average.Z:F4}\t{bias:F4}\t{deviceInfo}{Environment.NewLine}";
        File.AppendAllText(path, line);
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
