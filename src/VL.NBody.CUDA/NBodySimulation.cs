using Stride.Graphics;

namespace VL.NBody.CUDA;

/// <summary>Shared GPU simulation driver for all physics nodes.</summary>
static class NBodySimulationDriver
{
    public static void Update(
        CudaNBodySolver solver,
        NBodyPhysicsMode physicsMode,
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
        bool debugReadback,
        float softening,
        float barnesHutTheta,
        int barnesHutRebuildInterval,
        int gridResolution)
    {
        positions = Spread.Create<Vector3>();
        positionsBuffer = null;
        bodyCount = solver.BodyCount;
        deviceInfo = "";
        positionAverage = Vector3.Zero;
        cornerBias = 0f;
        var runtimeError = "";

        solver.PhysicsMode = physicsMode;
        solver.BarnesHutTheta = barnesHutTheta;
        solver.BarnesHutRebuildInterval = barnesHutRebuildInterval;
        solver.GridFieldResolution = gridResolution;

        if (graphicsDevice == null)
        {
            isGpuReady = false;
            initError = "Graphics Device not connected — wire Stride GraphicsDevice node first.";
            return;
        }

        solver.BindRenderDevice(graphicsDevice);
        solver.EnsureInitialized();

        isGpuReady = solver.IsReady;
        initError = solver.LastError;

        if (!isGpuReady)
        {
            deviceInfo = FormatDeviceInfo(solver);
            return;
        }

        try
        {
            if (loadBodies && bodyPositions.Count > 0)
                solver.SetBodies(bodyPositions, bodyVelocities, bodyMasses);

            bodyCount = solver.BodyCount;
            if (bodyCount == 0)
            {
                deviceInfo = FormatDeviceInfo(solver);
                return;
            }

            if (physicsMode == NBodyPhysicsMode.BarnesHut)
            {
                try { solver.EnsureBarnesHutCapacity(); }
                catch (Exception ex) { initError = CombineErrors(initError, $"BH alloc failed: {ex.Message}"); }
            }
            else if (physicsMode == NBodyPhysicsMode.GridMonopole)
            {
                try { solver.EnsureGridFieldCapacity(); }
                catch (Exception ex) { initError = CombineErrors(initError, $"Grid alloc failed: {ex.Message}"); }
            }

            solver.Step(deltaTime, gravity, timeScale, softening);
            solver.SyncRenderBuffer();
            positionsBuffer = solver.PositionsBuffer;
            positionAverage = solver.ComputeMassCentroid();
            cornerBias = Vector3.Dot(positionAverage - solver.InitialCentroid, solver.CornerDirection);
            deviceInfo = FormatDeviceInfo(solver);
            MaybeAppendPhysicsTrace(bodyCount, positionAverage, cornerBias, deviceInfo);
            if (debugReadback)
                positions = solver.DownloadPositions();
            bodyCount = solver.BodyCount;
            initError = CombineErrors(initError, solver.LastError);
        }
        catch (Exception ex)
        {
            runtimeError = ex.Message;
            initError = CombineErrors(CombineErrors(initError, solver.LastError), runtimeError);
            deviceInfo = FormatDeviceInfo(solver);
            positionsBuffer ??= solver.PositionsBuffer;
            if (debugReadback && positions.Count == 0)
                positions = solver.DownloadPositionsFromHost();
        }
    }

    static string FormatDeviceInfo(CudaNBodySolver solver)
    {
        var info = string.IsNullOrEmpty(solver.DeviceName)
            ? solver.PhysicsPath
            : $"{solver.DeviceName} | {solver.PhysicsPath}";

        if (!string.IsNullOrEmpty(solver.LastError))
            info += $" | {solver.LastError}";

        return info;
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
}

/// <summary>GPU N-body — direct O(N²) all-pairs forces.</summary>
[ProcessNode]
public sealed class NBodyAllPairsSimulation : IDisposable
{
    readonly CudaNBodySolver solver = new();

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
        bool debugReadback = false,
        float softening = 2f)
    {
        NBodySimulationDriver.Update(
            solver, NBodyPhysicsMode.AllPairs,
            out isGpuReady, out bodyCount, out positions, out positionsBuffer,
            out initError, out deviceInfo, out positionAverage, out cornerBias,
            graphicsDevice, deltaTime, gravity, timeScale,
            bodyPositions, bodyVelocities, bodyMasses, loadBodies, debugReadback,
            softening, barnesHutTheta: 1f, barnesHutRebuildInterval: 4, gridResolution: 12);
    }

    public void Dispose() => solver.Dispose();
}

/// <summary>GPU N-body — Barnes–Hut LBVH tree forces.</summary>
[ProcessNode]
public sealed class NBodyBarnesHutSimulation : IDisposable
{
    readonly CudaNBodySolver solver = new();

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
        bool debugReadback = false,
        float softening = 2f,
        float barnesHutTheta = 1.0f,
        int barnesHutRebuildInterval = 4)
    {
        NBodySimulationDriver.Update(
            solver, NBodyPhysicsMode.BarnesHut,
            out isGpuReady, out bodyCount, out positions, out positionsBuffer,
            out initError, out deviceInfo, out positionAverage, out cornerBias,
            graphicsDevice, deltaTime, gravity, timeScale,
            bodyPositions, bodyVelocities, bodyMasses, loadBodies, debugReadback,
            softening, barnesHutTheta, barnesHutRebuildInterval, gridResolution: 12);
    }

    public void Dispose() => solver.Dispose();
}

/// <summary>GPU N-body — uniform grid monopole field (FMM-lite).</summary>
[ProcessNode]
public sealed class NBodyGridFieldSimulation : IDisposable
{
    readonly CudaNBodySolver solver = new();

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
        bool debugReadback = false,
        float softening = 2f,
        int gridResolution = 12)
    {
        NBodySimulationDriver.Update(
            solver, NBodyPhysicsMode.GridMonopole,
            out isGpuReady, out bodyCount, out positions, out positionsBuffer,
            out initError, out deviceInfo, out positionAverage, out cornerBias,
            graphicsDevice, deltaTime, gravity, timeScale,
            bodyPositions, bodyVelocities, bodyMasses, loadBodies, debugReadback,
            softening, barnesHutTheta: 1f, barnesHutRebuildInterval: 4, gridResolution);
    }

    public void Dispose() => solver.Dispose();
}

/// <summary>Legacy alias for <see cref="NBodyAllPairsSimulation"/> (existing patches).</summary>
[ProcessNode]
public sealed class NBodySimulation : IDisposable
{
    readonly NBodyAllPairsSimulation inner = new();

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
        bool debugReadback = false,
        float softening = 2f)
    {
        inner.Update(
            out isGpuReady, out bodyCount, out positions, out positionsBuffer,
            out initError, out deviceInfo, out positionAverage, out cornerBias,
            graphicsDevice, deltaTime, gravity, timeScale,
            bodyPositions, bodyVelocities, bodyMasses, loadBodies, debugReadback, softening);
    }

    public void Dispose() => inner.Dispose();
}
