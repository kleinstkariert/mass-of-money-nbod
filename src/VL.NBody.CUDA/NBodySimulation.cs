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
        out float scaleFactor,
        out float meanRadiusRatio,
        out float simulationTime,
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
        int gridResolution,
        Stride.Graphics.Buffer? bodyPositionsBuffer = null,
        Stride.Graphics.Buffer? bodyVelocitiesBuffer = null,
        Stride.Graphics.Buffer? bodyMassesBuffer = null,
        int loadBodyCount = 0,
        int expansionModel = 0,
        float expansionH0 = 0f,
        float velocityDamping = 0f,
        float centerPull = 0f,
        float maxSpeed = 0f,
        bool virialScaleOnLoad = false,
        Spread<Vector3>? addPositions = null,
        Spread<float>? addMasses = null,
        bool addObjects = false)
    {
        UpdateCore(
            solver, physicsMode,
            out isGpuReady, out bodyCount, out positions, out positionsBuffer,
            out initError, out deviceInfo, out positionAverage, out cornerBias,
            out scaleFactor, out meanRadiusRatio, out simulationTime,
            graphicsDevice, deltaTime, gravity, timeScale,
            bodyPositions, bodyVelocities, bodyMasses, loadBodies, debugReadback,
            softening, barnesHutTheta, barnesHutRebuildInterval, gridResolution,
            stepSimulation: true,
            bodyPositionsBuffer, bodyVelocitiesBuffer, bodyMassesBuffer, loadBodyCount,
            expansionModel, expansionH0, velocityDamping, centerPull, maxSpeed, virialScaleOnLoad,
            addPositions, addMasses, addObjects);
    }

    public static void UpdateGridField(
        CudaNBodySolver solver,
        out bool isGpuReady,
        out int bodyCount,
        out Spread<Vector3> positions,
        out Stride.Graphics.Buffer? positionsBuffer,
        out Stride.Graphics.Buffer? clusterCentersBuffer,
        out Stride.Graphics.Buffer? clusterDensitiesBuffer,
        out int clusterCount,
        out int readbackElementCount,
        out int occupiedGridCells,
        out int maxCellParticleCount,
        out int effectiveClusterGridResolution,
        out Spread<Vector3> clusterCenters,
        out Spread<float> clusterDensities,
        out string initError,
        out string deviceInfo,
        out Vector3 positionAverage,
        out float cornerBias,
        out float scaleFactor,
        out float meanRadiusRatio,
        out float simulationTime,
        GraphicsDevice graphicsDevice,
        float deltaTime,
        float gravity,
        float timeScale,
        Spread<Vector3> bodyPositions,
        Spread<Vector3> bodyVelocities,
        Spread<float> bodyMasses,
        bool loadBodies,
        bool enabled,
        bool debugReadback,
        float softening,
        int gridResolution,
        int clusterDensityThreshold,
        int clusterGridResolution,
        Stride.Graphics.Buffer? bodyPositionsBuffer = null,
        Stride.Graphics.Buffer? bodyVelocitiesBuffer = null,
        Stride.Graphics.Buffer? bodyMassesBuffer = null,
        int loadBodyCount = 0,
        int expansionModel = 0,
        float expansionH0 = 0f,
        float velocityDamping = 0f,
        float centerPull = 0f,
        float maxSpeed = 0f,
        bool virialScaleOnLoad = false,
        Spread<Vector3>? addPositions = null,
        Spread<float>? addMasses = null,
        bool addObjects = false)
    {
        clusterCenters = Spread.Create<Vector3>();
        clusterDensities = Spread.Create<float>();
        var effectiveClusterGrid = ResolveClusterGridResolution(
            gridResolution, clusterGridResolution, clusterDensityThreshold);
        solver.GridClusterDensityThreshold = clusterDensityThreshold;
        solver.GridClusterGridResolution = effectiveClusterGrid;

        UpdateCore(
            solver, NBodyPhysicsMode.GridMonopole,
            out isGpuReady, out bodyCount, out positions, out positionsBuffer,
            out initError, out deviceInfo, out positionAverage, out cornerBias,
            out scaleFactor, out meanRadiusRatio, out simulationTime,
            graphicsDevice, deltaTime, gravity, timeScale,
            bodyPositions, bodyVelocities, bodyMasses, loadBodies, debugReadback,
            softening, barnesHutTheta: 1f, barnesHutRebuildInterval: 4, gridResolution,
            stepSimulation: enabled,
            bodyPositionsBuffer, bodyVelocitiesBuffer, bodyMassesBuffer, loadBodyCount,
            expansionModel, expansionH0, velocityDamping, centerPull, maxSpeed, virialScaleOnLoad,
            addPositions, addMasses, addObjects);

        initError = CudaNBodySolver.SanitizeInitError(initError);

        clusterCentersBuffer = null;
        clusterDensitiesBuffer = null;
        clusterCount = 0;
        readbackElementCount = 0;
        occupiedGridCells = 0;
        maxCellParticleCount = 0;
        effectiveClusterGridResolution = effectiveClusterGrid;

        if (!isGpuReady)
            return;

        if (clusterDensityThreshold > 0)
        {
            if (bodyCount == 0)
            {
                if (solver.ClusterCentersBuffer == null || solver.ClusterDensitiesBuffer == null)
                {
                    solver.EnsureClusterBuffers(effectiveClusterGrid, stubOnly: true);
                    solver.UploadClusterBufferPlaceholder();
                }
                readbackElementCount = 1;
            }
            else
            {
                solver.EnsureClusterBuffers(effectiveClusterGrid);
                clusterCount = solver.ClusterCount;
                occupiedGridCells = solver.OccupiedGridCells;
                maxCellParticleCount = solver.MaxCellParticleCount;

                if (enabled)
                    solver.SyncClusterBuffers(effectiveClusterGrid);

                clusterCount = solver.ClusterCount;
                occupiedGridCells = solver.OccupiedGridCells;
                maxCellParticleCount = solver.MaxCellParticleCount;
                readbackElementCount = Math.Max(clusterCount, 1);

                if (debugReadback && clusterCount > 0)
                {
                    clusterCenters = solver.DownloadClusterCenters();
                    clusterDensities = solver.DownloadClusterDensities();
                }
            }

            clusterCentersBuffer = solver.ClusterCentersBuffer;
            clusterDensitiesBuffer = solver.ClusterDensitiesBuffer;
            deviceInfo = $"{deviceInfo} | clusterG={effectiveClusterGridResolution} cells={occupiedGridCells} maxN={maxCellParticleCount} clusters={clusterCount}";
            return;
        }

        // Threshold 0: cluster detection off, but wired ReadBack still needs count >= 1 and valid buffers.
        // Only allocate/upload stubs once — re-uploading every idle frame wastes GPU/CPU.
        if (solver.ClusterCentersBuffer == null || solver.ClusterDensitiesBuffer == null)
        {
            solver.EnsureClusterReadbackStubs();
            solver.UploadClusterBufferPlaceholder();
        }
        clusterCentersBuffer = solver.ClusterCentersBuffer;
        clusterDensitiesBuffer = solver.ClusterDensitiesBuffer;
        readbackElementCount = 1;
    }

    /// <summary>
    /// VL passes 0 for unconnected int pins (ignores C# defaults). When cluster detection is on,
    /// 0 means auto: use at least 24, or physics grid if higher.
    /// </summary>
    internal static int ResolveClusterGridResolution(
        int gridResolution, int clusterGridResolution, int clusterDensityThreshold)
    {
        if (clusterDensityThreshold <= 0)
            return 0;
        if (clusterGridResolution > 0)
            return Math.Clamp(clusterGridResolution, 4, 32);
        return Math.Clamp(Math.Max(gridResolution, 24), 4, 32);
    }

    static void UpdateCore(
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
        out float scaleFactor,
        out float meanRadiusRatio,
        out float simulationTime,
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
        int gridResolution,
        bool stepSimulation,
        Stride.Graphics.Buffer? bodyPositionsBuffer = null,
        Stride.Graphics.Buffer? bodyVelocitiesBuffer = null,
        Stride.Graphics.Buffer? bodyMassesBuffer = null,
        int loadBodyCount = 0,
        int expansionModel = 0,
        float expansionH0 = 0f,
        float velocityDamping = 0f,
        float centerPull = 0f,
        float maxSpeed = 0f,
        bool virialScaleOnLoad = false,
        Spread<Vector3>? addPositions = null,
        Spread<float>? addMasses = null,
        bool addObjects = false)
    {
        positions = Spread.Create<Vector3>();
        positionsBuffer = null;
        bodyCount = solver.BodyCount;
        deviceInfo = "";
        positionAverage = Vector3.Zero;
        cornerBias = 0f;
        scaleFactor = 1f;
        meanRadiusRatio = 1f;
        simulationTime = 0f;
        var runtimeError = "";

        solver.PhysicsMode = physicsMode;
        solver.BarnesHutTheta = barnesHutTheta;
        solver.BarnesHutRebuildInterval = barnesHutRebuildInterval;
        solver.GridFieldResolution = gridResolution;
        ApplyStabilizationSettings(solver, expansionModel, expansionH0, velocityDamping, centerPull, maxSpeed, virialScaleOnLoad);

        if (graphicsDevice == null)
        {
            isGpuReady = false;
            initError = "Graphics Device not connected — wire Stride GraphicsDevice node first.";
            return;
        }

        solver.BindRenderDevice(graphicsDevice);
        solver.EnsureInitialized();

        isGpuReady = solver.IsReady;
        initError = CudaNBodySolver.SanitizeInitError(solver.LastError);

        if (!isGpuReady)
        {
            deviceInfo = FormatDeviceInfo(solver);
            return;
        }

        try
        {
            if (loadBodies)
                TryLoadBodies(
                    solver, graphicsDevice,
                    bodyPositions, bodyVelocities, bodyMasses,
                    bodyPositionsBuffer, bodyVelocitiesBuffer, bodyMassesBuffer, loadBodyCount);

            if (addObjects)
                TryAddBodies(solver, addPositions, addMasses);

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
            else if (physicsMode == NBodyPhysicsMode.GridMonopole && (stepSimulation || loadBodies || addObjects))
            {
                try { solver.EnsureGridFieldCapacity(); }
                catch (Exception ex) { initError = CombineErrors(initError, $"Grid alloc failed: {ex.Message}"); }
            }

            if (stepSimulation)
                solver.Step(deltaTime, gravity, timeScale, softening);

            // Idle (Enabled=false): skip pack/DtoH/upload — keep last Positions Buffer for Fuse.
            // Still sync once after Load Bodies / Add Objects so the frozen cloud shows new ICs.
            var needRenderSync = stepSimulation || loadBodies || addObjects || !solver.RenderOutputsFresh;
            if (needRenderSync)
            {
                solver.SyncRenderBuffer();
                positionsBuffer = solver.PositionsBuffer;
                positionAverage = solver.TryComputeMassCentroidFromRenderHost(out var avg)
                    ? avg
                    : solver.ComputeMassCentroid();
                cornerBias = Vector3.Dot(positionAverage - solver.InitialCentroid, solver.CornerDirection);
                solver.CacheDiagnostics(positionAverage, cornerBias);
            }
            else
            {
                positionsBuffer = solver.PositionsBuffer;
                positionAverage = solver.CachedPositionAverage;
                cornerBias = solver.CachedCornerBias;
            }

            scaleFactor = solver.ScaleFactor;
            meanRadiusRatio = solver.MeanRadiusRatio;
            simulationTime = solver.SimulationTime;
            deviceInfo = FormatDeviceInfo(solver);
            if (needRenderSync)
                MaybeAppendPhysicsTrace(bodyCount, positionAverage, cornerBias, deviceInfo);
            if (debugReadback)
                positions = solver.DownloadPositions();
            bodyCount = solver.BodyCount;
            initError = CudaNBodySolver.SanitizeInitError(CombineErrors(initError, solver.LastError));
        }
        catch (Exception ex)
        {
            runtimeError = ex.Message;
            initError = CudaNBodySolver.SanitizeInitError(
                CombineErrors(CombineErrors(initError, solver.LastError), runtimeError));
            deviceInfo = FormatDeviceInfo(solver);
            positionsBuffer ??= solver.PositionsBuffer;
            scaleFactor = solver.ScaleFactor;
            meanRadiusRatio = solver.MeanRadiusRatio;
            simulationTime = solver.SimulationTime;
            if (debugReadback && positions.Count == 0)
                positions = solver.DownloadPositionsFromHost();
        }
    }

    static void ApplyStabilizationSettings(
        CudaNBodySolver solver,
        int expansionModel,
        float expansionH0,
        float velocityDamping,
        float centerPull,
        float maxSpeed,
        bool virialScaleOnLoad)
    {
        solver.ExpansionModel = expansionModel switch
        {
            1 => ExpansionModel.Linear,
            2 => ExpansionModel.Exponential,
            _ => ExpansionModel.None
        };
        solver.ExpansionH0 = Math.Max(0f, expansionH0);
        // VL unconnected float often arrives as 0 — treat as identity (no damping).
        solver.VelocityDamping = velocityDamping;
        solver.CenterPull = centerPull;
        solver.MaxSpeed = Math.Max(0f, maxSpeed);
        solver.VirialScaleOnLoad = virialScaleOnLoad;
    }

    static void TryLoadBodies(
        CudaNBodySolver solver,
        GraphicsDevice graphicsDevice,
        Spread<Vector3> bodyPositions,
        Spread<Vector3> bodyVelocities,
        Spread<float> bodyMasses,
        Stride.Graphics.Buffer? bodyPositionsBuffer,
        Stride.Graphics.Buffer? bodyVelocitiesBuffer,
        Stride.Graphics.Buffer? bodyMassesBuffer,
        int loadBodyCount)
    {
        if (loadBodyCount > 0 && (bodyPositionsBuffer != null || bodyVelocitiesBuffer != null || bodyMassesBuffer != null))
        {
            if (bodyPositionsBuffer == null || bodyVelocitiesBuffer == null || bodyMassesBuffer == null)
                throw new ArgumentException("Connect Body Positions Buffer, Body Velocities Buffer, and Body Masses Buffer (Load Body Count > 0).");

            solver.SetBodiesFromStrideBuffers(
                graphicsDevice, bodyPositionsBuffer, bodyVelocitiesBuffer, bodyMassesBuffer, loadBodyCount);
            return;
        }

        if (bodyPositions.Count > 0)
            solver.SetBodies(bodyPositions, bodyVelocities, bodyMasses);
    }

    static void TryAddBodies(
        CudaNBodySolver solver,
        Spread<Vector3>? addPositions,
        Spread<float>? addMasses)
    {
        var positions = addPositions ?? Spread.Create<Vector3>();
        var masses = addMasses ?? Spread.Create<float>();
        solver.AddBodies(positions, masses);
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
        out float scaleFactor,
        out float meanRadiusRatio,
        out float simulationTime,
        GraphicsDevice graphicsDevice,
        float deltaTime,
        float gravity,
        float timeScale,
        Spread<Vector3> bodyPositions,
        Spread<Vector3> bodyVelocities,
        Spread<float> bodyMasses,
        bool debugReadback = false,
        float softening = 2f,
        Stride.Graphics.Buffer? bodyPositionsBuffer = null,
        Stride.Graphics.Buffer? bodyVelocitiesBuffer = null,
        Stride.Graphics.Buffer? bodyMassesBuffer = null,
        int loadBodyCount = 0,
        int expansionModel = 0,
        float expansionH0 = 0f,
        float velocityDamping = 0f,
        float centerPull = 0f,
        float maxSpeed = 0f,
        bool virialScaleOnLoad = false,
        Spread<Vector3> addPositions = default!,
        Spread<float> addMasses = default!,
        bool addObjects = false,
        bool loadBodies = false)
    {
        NBodySimulationDriver.Update(
            solver, NBodyPhysicsMode.AllPairs,
            out isGpuReady, out bodyCount, out positions, out positionsBuffer,
            out initError, out deviceInfo, out positionAverage, out cornerBias,
            out scaleFactor, out meanRadiusRatio, out simulationTime,
            graphicsDevice, deltaTime, gravity, timeScale,
            bodyPositions, bodyVelocities, bodyMasses,
            loadBodies: loadBodies, debugReadback: debugReadback,
            softening, barnesHutTheta: 1f, barnesHutRebuildInterval: 4, gridResolution: 12,
            bodyPositionsBuffer, bodyVelocitiesBuffer, bodyMassesBuffer, loadBodyCount,
            expansionModel, expansionH0, velocityDamping, centerPull, maxSpeed, virialScaleOnLoad,
            addPositions, addMasses, addObjects);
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
        out float scaleFactor,
        out float meanRadiusRatio,
        out float simulationTime,
        GraphicsDevice graphicsDevice,
        float deltaTime,
        float gravity,
        float timeScale,
        Spread<Vector3> bodyPositions,
        Spread<Vector3> bodyVelocities,
        Spread<float> bodyMasses,
        bool debugReadback = false,
        float softening = 2f,
        float barnesHutTheta = 1.0f,
        int barnesHutRebuildInterval = 4,
        Stride.Graphics.Buffer? bodyPositionsBuffer = null,
        Stride.Graphics.Buffer? bodyVelocitiesBuffer = null,
        Stride.Graphics.Buffer? bodyMassesBuffer = null,
        int loadBodyCount = 0,
        int expansionModel = 0,
        float expansionH0 = 0f,
        float velocityDamping = 0f,
        float centerPull = 0f,
        float maxSpeed = 0f,
        bool virialScaleOnLoad = false,
        Spread<Vector3> addPositions = default!,
        Spread<float> addMasses = default!,
        bool addObjects = false,
        bool loadBodies = false)
    {
        NBodySimulationDriver.Update(
            solver, NBodyPhysicsMode.BarnesHut,
            out isGpuReady, out bodyCount, out positions, out positionsBuffer,
            out initError, out deviceInfo, out positionAverage, out cornerBias,
            out scaleFactor, out meanRadiusRatio, out simulationTime,
            graphicsDevice, deltaTime, gravity, timeScale,
            bodyPositions, bodyVelocities, bodyMasses,
            loadBodies: loadBodies, debugReadback: debugReadback,
            softening, barnesHutTheta, barnesHutRebuildInterval, gridResolution: 12,
            bodyPositionsBuffer, bodyVelocitiesBuffer, bodyMassesBuffer, loadBodyCount,
            expansionModel, expansionH0, velocityDamping, centerPull, maxSpeed, virialScaleOnLoad,
            addPositions, addMasses, addObjects);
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
        out Stride.Graphics.Buffer? clusterCentersBuffer,
        out Stride.Graphics.Buffer? clusterDensitiesBuffer,
        out int clusterCount,
        out int readbackElementCount,
        out int occupiedGridCells,
        out int maxCellParticleCount,
        out int effectiveClusterGridResolution,
        out Spread<Vector3> clusterCenters,
        out Spread<float> clusterDensities,
        out string initError,
        out string deviceInfo,
        out Vector3 positionAverage,
        out float cornerBias,
        out float scaleFactor,
        out float meanRadiusRatio,
        out float simulationTime,
        GraphicsDevice graphicsDevice,
        float deltaTime,
        float gravity,
        float timeScale,
        Spread<Vector3> bodyPositions,
        Spread<Vector3> bodyVelocities,
        Spread<float> bodyMasses,
        bool debugReadback = false,
        float softening = 2f,
        int gridResolution = 12,
        int clusterDensityThreshold = 0,
        int clusterGridResolution = 24,
        Stride.Graphics.Buffer? bodyPositionsBuffer = null,
        Stride.Graphics.Buffer? bodyVelocitiesBuffer = null,
        Stride.Graphics.Buffer? bodyMassesBuffer = null,
        int loadBodyCount = 0,
        int expansionModel = 0,
        float expansionH0 = 0f,
        float velocityDamping = 0f,
        float centerPull = 0f,
        float maxSpeed = 0f,
        bool virialScaleOnLoad = false,
        Spread<Vector3> addPositions = default!,
        Spread<float> addMasses = default!,
        bool addObjects = false,
        bool loadBodies = false,
        bool enabled = true)
    {
        NBodySimulationDriver.UpdateGridField(
            solver,
            out isGpuReady, out bodyCount, out positions, out positionsBuffer,
            out clusterCentersBuffer, out clusterDensitiesBuffer, out clusterCount,
            out readbackElementCount, out occupiedGridCells, out maxCellParticleCount, out effectiveClusterGridResolution,
            out clusterCenters, out clusterDensities,
            out initError, out deviceInfo, out positionAverage, out cornerBias,
            out scaleFactor, out meanRadiusRatio, out simulationTime,
            graphicsDevice, deltaTime, gravity, timeScale,
            bodyPositions, bodyVelocities, bodyMasses, loadBodies, enabled, debugReadback,
            softening, gridResolution, clusterDensityThreshold, clusterGridResolution,
            bodyPositionsBuffer, bodyVelocitiesBuffer, bodyMassesBuffer, loadBodyCount,
            expansionModel, expansionH0, velocityDamping, centerPull, maxSpeed, virialScaleOnLoad,
            addPositions, addMasses, addObjects);
    }

    public void Dispose() => solver.Dispose();
}

/// <summary>Grid-field N-body — all ICs from GPU buffers (Mass of Money primary node). No CPU position/cluster spreads.</summary>
[ProcessNode]
public sealed class NBodyGridFieldBufferSimulation : IDisposable
{
    readonly CudaNBodySolver solver = new();
    static readonly Spread<Vector3> EmptyVec3 = Spread.Create<Vector3>();
    static readonly Spread<float> EmptyFloat = Spread.Create<float>();

    public void Update(
        out bool isGpuReady,
        out int bodyCount,
        out Stride.Graphics.Buffer? positionsBuffer,
        out Stride.Graphics.Buffer? clusterCentersBuffer,
        out Stride.Graphics.Buffer? clusterDensitiesBuffer,
        out int clusterCount,
        out int readbackElementCount,
        out int occupiedGridCells,
        out int maxCellParticleCount,
        out int effectiveClusterGridResolution,
        out string initError,
        out string deviceInfo,
        out Vector3 positionAverage,
        out float cornerBias,
        out float scaleFactor,
        out float meanRadiusRatio,
        out float simulationTime,
        GraphicsDevice graphicsDevice,
        Stride.Graphics.Buffer? bodyPositionsBuffer,
        Stride.Graphics.Buffer? bodyMassesBuffer,
        Stride.Graphics.Buffer? bodyVelocitiesBuffer,
        float deltaTime,
        float gravity,
        float timeScale,
        int loadBodyCount,
        float softening = 2f,
        int gridResolution = 12,
        int clusterDensityThreshold = 0,
        int clusterGridResolution = 24,
        int expansionModel = 0,
        float expansionH0 = 0f,
        float velocityDamping = 0f,
        float centerPull = 0f,
        float maxSpeed = 0f,
        bool virialScaleOnLoad = false,
        Spread<Vector3> addPositions = default!,
        Spread<float> addMasses = default!,
        bool addObjects = false,
        bool loadBodies = false,
        bool enabled = true)
    {
        NBodySimulationDriver.UpdateGridField(
            solver,
            out isGpuReady, out bodyCount, out _, out positionsBuffer,
            out clusterCentersBuffer, out clusterDensitiesBuffer, out clusterCount,
            out readbackElementCount, out occupiedGridCells, out maxCellParticleCount, out effectiveClusterGridResolution,
            out _, out _,
            out initError, out deviceInfo, out positionAverage, out cornerBias,
            out scaleFactor, out meanRadiusRatio, out simulationTime,
            graphicsDevice, deltaTime, gravity, timeScale,
            EmptyVec3, EmptyVec3, EmptyFloat,
            loadBodies: loadBodies, enabled: enabled, debugReadback: false,
            softening, gridResolution, clusterDensityThreshold, clusterGridResolution,
            bodyPositionsBuffer, bodyVelocitiesBuffer, bodyMassesBuffer, loadBodyCount,
            expansionModel, expansionH0, velocityDamping, centerPull, maxSpeed, virialScaleOnLoad,
            addPositions, addMasses, addObjects);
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
        out float scaleFactor,
        out float meanRadiusRatio,
        out float simulationTime,
        GraphicsDevice graphicsDevice,
        float deltaTime,
        float gravity,
        float timeScale,
        Spread<Vector3> bodyPositions,
        Spread<Vector3> bodyVelocities,
        Spread<float> bodyMasses,
        bool debugReadback = false,
        float softening = 2f,
        Stride.Graphics.Buffer? bodyPositionsBuffer = null,
        Stride.Graphics.Buffer? bodyVelocitiesBuffer = null,
        Stride.Graphics.Buffer? bodyMassesBuffer = null,
        int loadBodyCount = 0,
        int expansionModel = 0,
        float expansionH0 = 0f,
        float velocityDamping = 0f,
        float centerPull = 0f,
        float maxSpeed = 0f,
        bool virialScaleOnLoad = false,
        Spread<Vector3> addPositions = default!,
        Spread<float> addMasses = default!,
        bool addObjects = false,
        bool loadBodies = false)
    {
        inner.Update(
            out isGpuReady, out bodyCount, out positions, out positionsBuffer,
            out initError, out deviceInfo, out positionAverage, out cornerBias,
            out scaleFactor, out meanRadiusRatio, out simulationTime,
            graphicsDevice, deltaTime, gravity, timeScale,
            bodyPositions, bodyVelocities, bodyMasses, debugReadback, softening,
            bodyPositionsBuffer, bodyVelocitiesBuffer, bodyMassesBuffer, loadBodyCount,
            expansionModel, expansionH0, velocityDamping, centerPull, maxSpeed, virialScaleOnLoad,
            addPositions, addMasses, addObjects, loadBodies);
    }

    public void Dispose() => inner.Dispose();
}
