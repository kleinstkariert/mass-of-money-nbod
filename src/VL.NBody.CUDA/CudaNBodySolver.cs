using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Stride.Graphics;

namespace VL.NBody.CUDA;

/// <summary>CUDA Driver API wrapper for GPU N-body stepping.</summary>
sealed unsafe class CudaNBodySolver : IDisposable
{
    const int BlockSize = 256;
    const int Float4Bytes = 16;
    const int Float3Bytes = 12;

    nint context;
    nint module;
    nint forceKernel;
    nint updateKernel;
    nint packKernel;
    nint centroidKernel;
    BarnesHutSolver? barnesHut;
    GridFieldSolver? gridField;
    nint posDevice;
    nint velDevice;
    nint accDevice;
    nint renderPackDevice;
    nint centroidPartial;
    int centroidBlocks;
    StrideRenderBuffer? renderBuffer;
    StrideRenderBuffer? clusterCentersBuffer;
    StrideFloatBuffer? clusterDensitiesBuffer;
    GraphicsDevice? renderDevice;
    int bodyCount;
    int deviceIndex;
    float4[] hostPos = [];
    float4[] hostVel = [];
    Vector3[] hostRender = [];
    Vector3[] hostClusterCenters = [];
    float[] hostClusterDensities = [];
    bool ready;
    bool kernelsLoaded;
    bool ownsContext;
    nint boundD3d11Device;
    string lastError = "";
    string renderPath = "";
    string physicsPath = "all-pairs";
    string deviceName = "";
    NBodyPhysicsMode physicsMode = NBodyPhysicsMode.AllPairs;
    float barnesHutTheta = BarnesHutSolver.DefaultTheta;
    int barnesHutRebuildInterval = 4;
    int gridFieldResolution = GridFieldSolver.DefaultGridRes;
    int gridClusterDensityThreshold;
    int gridClusterGridResolution;
    Vector3 initialCentroid;
    Vector3 cornerDirection;
    float simulationTime;
    float initialMeanRadius;
    float lastMeanRadius;
    float meanRadiusRatio = 1f;
    Vector3 cachedPositionAverage;
    float cachedCornerBias;
    bool renderOutputsFresh;
    ExpansionModel expansionModel = ExpansionModel.None;
    float expansionH0;
    float velocityDamping = 1f;
    float centerPull;
    float maxSpeed;
    bool virialScaleOnLoad;
    bool pendingVirialScale;
    readonly GCHandle[] launchArgHandles = new GCHandle[16];
    readonly nint[] launchArgPtrs = new nint[16];
    readonly GCHandle[] launchIndHandles = new GCHandle[16];
    readonly nint[] launchParamArray = new nint[16];

    public bool IsReady => ready;
    public string LastError => IsBenignUploadError(lastError) ? "" : lastError;
    public string DeviceName => deviceName;
    public string RenderPath => renderPath;
    public string PhysicsPath => physicsPath;
    public int BodyCount => bodyCount;
    public Stride.Graphics.Buffer? PositionsBuffer => renderBuffer?.StrideBuffer;
    public Stride.Graphics.Buffer? ClusterCentersBuffer => clusterCentersBuffer?.StrideBuffer;
    public Stride.Graphics.Buffer? ClusterDensitiesBuffer => clusterDensitiesBuffer?.StrideBuffer;
    public int ClusterCount => gridField?.LastClusterCount ?? 0;
    public int OccupiedGridCells => gridField?.LastOccupiedCells ?? 0;
    public int MaxCellParticleCount => gridField?.LastMaxCellCount ?? 0;
    public float SimulationTime => simulationTime;
    public float ScaleFactor => Cosmology.ScaleFactor(simulationTime, expansionH0, expansionModel);
    public float HubbleRate => Cosmology.ExpansionRate(simulationTime, expansionH0, expansionModel);
    public float MeanRadiusRatio => meanRadiusRatio;
    public float LastMeanRadius => lastMeanRadius;
    public Vector3 CachedPositionAverage => cachedPositionAverage;
    public float CachedCornerBias => cachedCornerBias;
    /// <summary>True after a successful SyncRenderBuffer until bodies are reloaded.</summary>
    public bool RenderOutputsFresh => renderOutputsFresh;

    public ExpansionModel ExpansionModel
    {
        get => expansionModel;
        set => expansionModel = value;
    }

    /// <summary>Expansion rate H0. 0 = off (current Newtonian behavior).</summary>
    public float ExpansionH0
    {
        get => expansionH0;
        set => expansionH0 = Math.Max(0f, value);
    }

    /// <summary>Per-step velocity multiply in (0,1). &lt;=0 or &gt;=1 = off (identity).</summary>
    public float VelocityDamping
    {
        get => velocityDamping;
        set => velocityDamping = value;
    }

    /// <summary>a -= k * x. 0 = off. Positive k tends to contract toward origin.</summary>
    public float CenterPull
    {
        get => centerPull;
        set => centerPull = value;
    }

    /// <summary>Speed cap. &lt;=0 = unlimited.</summary>
    public float MaxSpeed
    {
        get => maxSpeed;
        set => maxSpeed = Math.Max(0f, value);
    }

    /// <summary>When true, rescale velocities toward virial Q≈1 on Load Bodies.</summary>
    public bool VirialScaleOnLoad
    {
        get => virialScaleOnLoad;
        set => virialScaleOnLoad = value;
    }

    public void ForceAllPairsOnly(bool enabled)
        => physicsMode = enabled ? NBodyPhysicsMode.AllPairs : physicsMode;

    /// <summary>Explicit physics backend (no automatic switching by body count).</summary>
    public NBodyPhysicsMode PhysicsMode
    {
        get => physicsMode;
        set => physicsMode = value;
    }

    /// <summary>Legacy alias — sets <see cref="PhysicsMode"/> to Barnes–Hut or all-pairs.</summary>
    public bool UseBarnesHut
    {
        get => physicsMode == NBodyPhysicsMode.BarnesHut;
        set => physicsMode = value ? NBodyPhysicsMode.BarnesHut : NBodyPhysicsMode.AllPairs;
    }

    /// <summary>Opening angle for BH tree (1.0 = fast/approximate, 0.5 = accurate).</summary>
    public float BarnesHutTheta
    {
        get => barnesHutTheta;
        set => barnesHutTheta = Math.Clamp(value, 0.1f, 2.0f);
    }

    /// <summary>Rebuild BH tree every N frames (1 = each frame). Higher = faster, less accurate.</summary>
    public int BarnesHutRebuildInterval
    {
        get => barnesHutRebuildInterval;
        set => barnesHutRebuildInterval = Math.Max(1, value);
    }

    /// <summary>Uniform grid resolution per axis (4–32). Total cells = res³.</summary>
    public int GridFieldResolution
    {
        get => gridFieldResolution;
        set
        {
            gridFieldResolution = Math.Clamp(value, 4, 32);
            gridField?.SetGridResolution(gridFieldResolution);
        }
    }

    /// <summary>Min particles per grid cell to emit a cluster center (0 = disabled).</summary>
    public int GridClusterDensityThreshold
    {
        get => gridClusterDensityThreshold;
        set => gridClusterDensityThreshold = Math.Max(0, value);
    }

    /// <summary>Finer grid for cluster detection only (0 = same as physics grid). Can exceed Grid Resolution.</summary>
    public int GridClusterGridResolution
    {
        get => gridClusterGridResolution;
        set => gridClusterGridResolution = Math.Max(0, value);
    }

    public void ResetToInitialState()
    {
        if (!ready || bodyCount == 0)
            return;
        EnsureContext();
        UploadAll();
    }

    public readonly struct ForceCompareResult
    {
        public float MaxRelativeError { get; init; }
        public float MeanRelativeError { get; init; }
    }

    public ForceCompareResult CompareForceKernels(float gravity, float softening)
    {
        if (!ready || bodyCount == 0)
            throw new InvalidOperationException("Solver not ready.");

        EnsureContext();
        EnsureKernelsLoaded();

        nint accPairs = 0;
        nint accBh = 0;
        try
        {
            CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out accPairs, (ulong)(bodyCount * Float4Bytes)));
            CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out accBh, (ulong)(bodyCount * Float4Bytes)));

            var blocks = (uint)((bodyCount + BlockSize - 1) / BlockSize);
            var threads = (uint)BlockSize;
            var shared = (uint)(BlockSize * Float4Bytes);

            int n = bodyCount;
            float grav = gravity;
            float soft = softening;

            CudaDriver.Check(CudaDriver.cuMemsetD8_v2(accPairs, 0, (ulong)(bodyCount * Float4Bytes)));
            Launch(forceKernel, blocks, threads, shared, posDevice, accPairs, n, grav, soft);
            FlushGpu();

            barnesHut!.CalculateForces(posDevice, accBh, bodyCount, gravity, softening, barnesHutTheta);
            FlushGpu();

            var pairs = new float4[bodyCount];
            var bh = new float4[bodyCount];
            fixed (float4* pPairs = pairs)
            fixed (float4* pBh = bh)
            {
                CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2((nint)pPairs, accPairs, (ulong)(bodyCount * Float4Bytes)));
                CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2((nint)pBh, accBh, (ulong)(bodyCount * Float4Bytes)));
            }

            var maxRel = 0f;
            var sumRel = 0f;
            for (var i = 0; i < bodyCount; i++)
            {
                var refLen = MathF.Sqrt(pairs[i].x * pairs[i].x + pairs[i].y * pairs[i].y + pairs[i].z * pairs[i].z);
                var dx = bh[i].x - pairs[i].x;
                var dy = bh[i].y - pairs[i].y;
                var dz = bh[i].z - pairs[i].z;
                var err = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                var rel = err / MathF.Max(refLen, 1e-6f);
                maxRel = MathF.Max(maxRel, rel);
                sumRel += rel;
            }

            return new ForceCompareResult
            {
                MaxRelativeError = maxRel,
                MeanRelativeError = sumRel / bodyCount
            };
        }
        finally
        {
            if (accPairs != 0) CudaDriver.cuMemFree_v2(accPairs);
            if (accBh != 0) CudaDriver.cuMemFree_v2(accBh);
        }
    }

    public void BindRenderDevice(GraphicsDevice device)
    {
        if (device == null)
            return;

        renderDevice = device;
        if (ready)
            EnsureContext();
    }

    /// <summary>Lazy init ? call once Stride GraphicsDevice is available.</summary>
    public void EnsureInitialized()
    {
        if (ready)
            return;

        ready = TryInitialize();
    }

    public CudaNBodySolver()
    {
    }

    bool TryInitialize()
    {
        try
        {
            CudaDriver.Check(CudaDriver.cuInit(0));
            CudaDriver.Check(CudaDriver.cuDeviceGetCount(out var count));
            if (count <= 0)
                throw new InvalidOperationException("No CUDA devices found.");

            deviceName = "";
            return true;
        }
        catch (Exception ex)
        {
            lastError = FormatCudaError(ex.Message);
            return false;
        }
    }

    static string DescribeDeviceCount()
    {
        var rc = CudaDriver.cuDeviceGetCount(out var count);
        return rc == CudaDriver.CUDA_SUCCESS ? $"CUDA device count: {count}" : $"cuDeviceGetCount failed: {rc}";
    }

    void EnsureKernelsLoaded()
    {
        if (kernelsLoaded)
            return;

        EnsureContext();

        var images = LoadEmbeddedKernelImages();
        if (images.Count == 0)
            throw new InvalidOperationException("Embedded kernel image not found. Run scripts\\build_nbody_ptx.ps1");

        Exception? lastLoadError = null;
        foreach (var (image, kind) in images)
        {
            try
            {
                fixed (byte* imagePtr = image)
                {
                    CudaDriver.Check(CudaDriver.cuModuleLoadData(out module, (nint)imagePtr));
                }

                CudaDriver.Check(CudaDriver.cuModuleGetFunction(out forceKernel, module, "calculate_forces"));
                CudaDriver.Check(CudaDriver.cuModuleGetFunction(out updateKernel, module, "update"));
                CudaDriver.Check(CudaDriver.cuModuleGetFunction(out packKernel, module, "pack_positions"));
                CudaDriver.Check(CudaDriver.cuModuleGetFunction(out centroidKernel, module, "reduce_centroid"));
                barnesHut = new BarnesHutSolver(module);
                gridField = new GridFieldSolver(module, gridFieldResolution);
                kernelsLoaded = true;
                lastError = "";
                return;
            }
            catch (Exception ex)
            {
                lastLoadError = ex;
                if (module != 0)
                {
                    CudaDriver.cuModuleUnload(module);
                    module = 0;
                }
                forceKernel = updateKernel = packKernel = centroidKernel = 0;
                barnesHut?.Dispose();
                barnesHut = null;
                gridField?.Dispose();
                gridField = null;
            }
        }

        var hint = "Kernel image incompatible with this GPU (need fatbin/PTX covering this SM). Rebuild with scripts\\build_nbody_ptx.ps1 (sm_75+).";
        throw new InvalidOperationException(
            FormatCudaError($"{hint} Last error: {lastLoadError?.Message ?? "unknown"}"));
    }

    static int SelectCudaDevice(out string name)
    {
        CudaDriver.Check(CudaDriver.cuDeviceGetCount(out var count));
        if (count <= 0)
            throw new InvalidOperationException("No CUDA devices found.");

        var bestDevice = -1;
        name = "";

        for (var i = 0; i < count; i++)
        {
            if (CudaDriver.cuDeviceGet(out _, i) != CudaDriver.CUDA_SUCCESS)
                continue;

            var devName = CudaDriver.TryGetDeviceName(i) ?? $"device {i}";
            if (bestDevice < 0)
            {
                bestDevice = i;
                name = devName;
            }

            if (devName.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)
                || devName.Contains("GeForce", StringComparison.OrdinalIgnoreCase)
                || devName.Contains("RTX", StringComparison.OrdinalIgnoreCase))
            {
                bestDevice = i;
                name = devName;
                break;
            }
        }

        if (bestDevice < 0)
            throw new InvalidOperationException($"No accessible CUDA device (count={count}).");

        return bestDevice;
    }

    string FormatCudaError(string message)
        => string.IsNullOrEmpty(deviceName) ? message : $"{message} (CUDA device {deviceIndex}: {deviceName})";

    public void SetBodies(Spread<Vector3> positions, Spread<Vector3> velocities, Spread<float> masses)
    {
        var count = Math.Min(positions.Count, Math.Min(velocities.Count, masses.Count));
        if (count <= 0)
            throw new ArgumentException("Need at least one body.");

        var pos = new Vector3[count];
        var vel = new Vector3[count];
        var mass = new float[count];
        for (var i = 0; i < count; i++)
        {
            pos[i] = positions[i];
            vel[i] = velocities[i];
            mass[i] = masses[i];
        }

        SetBodiesFromHost(pos, vel, mass, count);
    }

    public void SetBodiesFromHost(Vector3[] positions, Vector3[] velocities, float[] masses, int count)
    {
        if (!ready)
            throw new InvalidOperationException("CUDA is not available. Build PTX via scripts/build_nbody_ptx.ps1");

        EnsureContext();
        EnsureKernelsLoaded();

        if (count <= 0)
            throw new ArgumentException("Need at least one body.");
        if (count > positions.Length || count > velocities.Length || count > masses.Length)
            throw new ArgumentException("Load body count exceeds buffer length.");

        Allocate(count);
        for (var i = 0; i < count; i++)
        {
            var p = positions[i];
            var v = velocities[i];
            var m = masses[i];
            hostPos[i] = new float4(p.X, p.Y, p.Z, m);
            hostVel[i] = new float4(v.X, v.Y, v.Z, 0f);
        }

        UploadAll();
        pendingVirialScale = virialScaleOnLoad;
        UpdateInitialCentroid();
        simulationTime = 0f;
        CaptureInitialMeanRadius();
        renderOutputsFresh = false;

        if (physicsMode == NBodyPhysicsMode.BarnesHut)
            EnsureBarnesHutCapacity();
        else if (physicsMode == NBodyPhysicsMode.GridMonopole)
            EnsureGridFieldCapacity();
    }

    /// <summary>Load initial state from Stride structured buffers (e.g. NBodyCsvBufferLoader outputs).</summary>
    public void SetBodiesFromStrideBuffers(
        GraphicsDevice graphicsDevice,
        Stride.Graphics.Buffer positionsBuffer,
        Stride.Graphics.Buffer velocitiesBuffer,
        Stride.Graphics.Buffer massesBuffer,
        int count)
    {
        if (count <= 0)
            throw new ArgumentException("Load body count must be > 0.");

        var positions = new Vector3[count];
        var velocities = new Vector3[count];
        var masses = new float[count];

        if (!StrideBufferDownload.TryDownloadVector3(graphicsDevice, positionsBuffer, count, positions)
            || !StrideBufferDownload.TryDownloadVector3(graphicsDevice, velocitiesBuffer, count, velocities)
            || !StrideBufferDownload.TryDownloadFloat(graphicsDevice, massesBuffer, count, masses))
        {
            throw new InvalidOperationException("Failed to read body buffers from GPU. Ensure CSV loader ran on the same Graphics Device.");
        }

        SetBodiesFromHost(positions, velocities, masses, count);
    }

    /// <summary>
    /// Append bodies without resetting existing GPU positions/velocities or simulation time.
    /// New velocities are zero. If masses.Count is 1, that mass is used for every added position.
    /// </summary>
    public void AddBodies(Spread<Vector3> positions, Spread<float> masses)
    {
        if (!ready)
            throw new InvalidOperationException("CUDA is not available. Build PTX via scripts/build_nbody_ptx.ps1");

        var addCount = positions.Count;
        if (addCount <= 0)
            throw new ArgumentException("Add Objects needs at least one position.");
        if (masses.Count <= 0)
            throw new ArgumentException("Add Objects needs at least one mass.");

        var addPos = new Vector3[addCount];
        var addMass = new float[addCount];
        var addVel = new Vector3[addCount];
        for (var i = 0; i < addCount; i++)
        {
            addPos[i] = positions[i];
            addMass[i] = masses[Math.Min(i, masses.Count - 1)];
            if (addMass[i] <= 0f)
                throw new ArgumentException($"Add Objects mass must be > 0 (index {i}).");
        }

        if (bodyCount == 0)
        {
            SetBodiesFromHost(addPos, addVel, addMass, addCount);
            return;
        }

        EnsureContext();
        EnsureKernelsLoaded();

        var oldCount = bodyCount;
        var newCount = oldCount + addCount;
        var oldPos = new float4[oldCount];
        var oldVel = new float4[oldCount];
        DownloadPhysicsState(oldPos, oldVel, oldCount);

        ReallocatePhysicsBuffers(newCount);

        Array.Copy(oldPos, hostPos, oldCount);
        Array.Copy(oldVel, hostVel, oldCount);
        for (var i = 0; i < addCount; i++)
        {
            var p = addPos[i];
            hostPos[oldCount + i] = new float4(p.X, p.Y, p.Z, addMass[i]);
            hostVel[oldCount + i] = new float4(0f, 0f, 0f, 0f);
        }

        UploadAll();
        renderOutputsFresh = false;

        if (physicsMode == NBodyPhysicsMode.BarnesHut)
            EnsureBarnesHutCapacity();
        else if (physicsMode == NBodyPhysicsMode.GridMonopole)
            EnsureGridFieldCapacity();
    }

    void DownloadPhysicsState(float4[] pos, float4[] vel, int count)
    {
        if (count <= 0 || posDevice == 0 || velDevice == 0)
            throw new InvalidOperationException("Cannot add objects: no live GPU body state.");

        EnsureContext();
        fixed (float4* p = pos)
            CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2((nint)p, posDevice, (ulong)(count * Float4Bytes)));
        fixed (float4* v = vel)
            CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2((nint)v, velDevice, (ulong)(count * Float4Bytes)));
    }

    /// <summary>Grow pos/vel/acc/render storage. Leaves cluster buffers and simulation time intact.</summary>
    void ReallocatePhysicsBuffers(int count)
    {
        if (posDevice != 0) CudaDriver.cuMemFree_v2(posDevice);
        if (velDevice != 0) CudaDriver.cuMemFree_v2(velDevice);
        if (accDevice != 0) CudaDriver.cuMemFree_v2(accDevice);
        if (renderPackDevice != 0) CudaDriver.cuMemFree_v2(renderPackDevice);
        if (centroidPartial != 0) CudaDriver.cuMemFree_v2(centroidPartial);
        posDevice = velDevice = accDevice = renderPackDevice = centroidPartial = 0;
        centroidBlocks = 0;

        bodyCount = count;
        hostPos = new float4[count];
        hostVel = new float4[count];

        EnsurePositionStorage();
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out velDevice, (ulong)(count * Float4Bytes)));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out accDevice, (ulong)(count * Float4Bytes)));
    }

    public void EnsureGridFieldCapacity()
    {
        if (!ready || bodyCount == 0 || gridField == null)
            return;

        EnsureContext();
        EnsureKernelsLoaded();
        gridField.EnsureCapacity(bodyCount);
    }

    /// <summary>Allocate Barnes–Hut GPU buffers for the current body count.</summary>
    public void EnsureBarnesHutCapacity()
    {
        if (!ready || bodyCount == 0 || barnesHut == null)
            return;

        EnsureContext();
        EnsureKernelsLoaded();
        barnesHut.EnsureCapacity(bodyCount);
    }

    void UpdateInitialCentroid()
    {
        initialCentroid = ComputeMassCentroid();
        cornerDirection = ComputeCornerDirection();
    }

    void CaptureInitialMeanRadius()
    {
        initialMeanRadius = ComputeMeanRadiusFromHostPos();
        lastMeanRadius = initialMeanRadius;
        meanRadiusRatio = 1f;
    }

    float ComputeMeanRadiusFromHostPos()
    {
        if (bodyCount <= 0 || hostPos.Length < bodyCount)
            return 0f;
        var center = initialCentroid;
        double sum = 0;
        for (var i = 0; i < bodyCount; i++)
        {
            var dx = hostPos[i].x - center.X;
            var dy = hostPos[i].y - center.Y;
            var dz = hostPos[i].z - center.Z;
            sum += Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        return (float)(sum / bodyCount);
    }

    /// <summary>Reuse positions already read back for rendering — no extra GPU transfer.</summary>
    public void UpdateMeanRadiusFromRenderHost()
    {
        if (bodyCount <= 0 || hostRender.Length < bodyCount)
            return;

        var center = ComputeMassCentroidFromRenderHost();
        double sum = 0;
        for (var i = 0; i < bodyCount; i++)
        {
            var d = hostRender[i] - center;
            sum += d.Length();
        }

        lastMeanRadius = (float)(sum / bodyCount);
        meanRadiusRatio = initialMeanRadius > 1e-8f
            ? lastMeanRadius / initialMeanRadius
            : 1f;
    }

    /// <summary>Mass centroid from last <see cref="SyncRenderBuffer"/> host copy (no extra GPU transfer).</summary>
    public bool TryComputeMassCentroidFromRenderHost(out Vector3 centroid)
    {
        centroid = Vector3.Zero;
        if (bodyCount <= 0 || hostRender.Length < bodyCount)
            return false;

        var sum = Vector3.Zero;
        var totalMass = 0f;
        for (var i = 0; i < bodyCount; i++)
        {
            var m = hostPos.Length > i ? hostPos[i].w : 1f;
            sum += hostRender[i] * m;
            totalMass += m;
        }

        centroid = totalMass > 0f ? sum / totalMass : Vector3.Zero;
        return true;
    }

    Vector3 ComputeMassCentroidFromRenderHost()
    {
        return TryComputeMassCentroidFromRenderHost(out var c) ? c : Vector3.Zero;
    }

    /// <summary>Rescale host velocities toward virial Q=2K/|U| ≈ 1 (Group #1). Sampled for large N.</summary>
    void ApplyVirialVelocityScaling(float gravity, float softening, float targetQ = 1f)
    {
        if (bodyCount < 2 || hostVel.Length < bodyCount || hostPos.Length < bodyCount)
            return;

        double K = 0;
        for (var i = 0; i < bodyCount; i++)
        {
            var m = hostPos[i].w;
            var vx = hostVel[i].x;
            var vy = hostVel[i].y;
            var vz = hostVel[i].z;
            K += 0.5 * m * (vx * vx + vy * vy + vz * vz);
        }

        var U = EstimateSoftenedPotential(gravity, softening);
        if (K <= 0 || !double.IsFinite(K) || U == 0 || !double.IsFinite(U) || targetQ <= 0f)
            return;

        var lam = Math.Sqrt((targetQ * Math.Abs(U)) / (2.0 * K));
        lam = Math.Clamp(lam, 0.1, 10.0);
        var s = (float)lam;
        for (var i = 0; i < bodyCount; i++)
        {
            hostVel[i].x *= s;
            hostVel[i].y *= s;
            hostVel[i].z *= s;
        }
    }

    double EstimateSoftenedPotential(float gravity, float softening)
    {
        var eps2 = softening * softening;
        const int maxExact = 4096;
        const int samplePairs = 200_000;

        if (bodyCount <= maxExact)
        {
            double U = 0;
            for (var i = 0; i < bodyCount - 1; i++)
            {
                var mi = hostPos[i].w;
                for (var j = i + 1; j < bodyCount; j++)
                {
                    var dx = hostPos[j].x - hostPos[i].x;
                    var dy = hostPos[j].y - hostPos[i].y;
                    var dz = hostPos[j].z - hostPos[i].z;
                    var dist = Math.Sqrt(dx * dx + dy * dy + dz * dz + eps2);
                    if (dist > 0)
                        U -= gravity * mi * hostPos[j].w / dist;
                }
            }
            return U;
        }

        var totalPairs = (long)bodyCount * (bodyCount - 1) / 2;
        var samples = (int)Math.Min(samplePairs, totalPairs);
        var rng = new Random(42);
        double sum = 0;
        for (var s = 0; s < samples; s++)
        {
            var i = rng.Next(bodyCount);
            var j = rng.Next(bodyCount - 1);
            if (j >= i) j++;
            var dx = hostPos[j].x - hostPos[i].x;
            var dy = hostPos[j].y - hostPos[i].y;
            var dz = hostPos[j].z - hostPos[i].z;
            var dist = Math.Sqrt(dx * dx + dy * dy + dz * dz + eps2);
            if (dist > 0)
                sum -= gravity * hostPos[i].w * hostPos[j].w / dist;
        }
        return sum / samples * totalPairs;
    }

    Vector3 ComputeCornerDirection()
    {
        if (bodyCount <= 0)
            return Vector3.Zero;
        var min = new Vector3(hostPos[0].x, hostPos[0].y, hostPos[0].z);
        var max = min;
        for (var i = 1; i < bodyCount; i++)
        {
            var p = new Vector3(hostPos[i].x, hostPos[i].y, hostPos[i].z);
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        var toMin = min - initialCentroid;
        var toMax = max - initialCentroid;
        var dir = toMin.LengthSquared() >= toMax.LengthSquared() ? toMin : toMax;
        return dir.LengthSquared() > 1e-12f ? Vector3.Normalize(dir) : Vector3.Zero;
    }

    public Vector3 InitialCentroid => initialCentroid;
    public Vector3 CornerDirection => cornerDirection;

    public Vector3 ComputeMassCentroid()
    {
        if (!ready || bodyCount == 0 || posDevice == 0)
            return Vector3.Zero;

        EnsureContext();
        EnsureKernelsLoaded();
        EnsureCentroidBuffer();

        var blocks = (uint)centroidBlocks;
        var threads = (uint)BlockSize;
        int n = bodyCount;
        Launch(centroidKernel, blocks, threads, 0, posDevice, n, centroidPartial);

        var partial = new float4[centroidBlocks];
        fixed (float4* p = partial)
        {
            CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2(
                (nint)p, centroidPartial, (ulong)(centroidBlocks * 16)));
        }

        var sum = new Vector3(0, 0, 0);
        var totalMass = 0f;
        for (var i = 0; i < centroidBlocks; i++)
        {
            sum.X += partial[i].x;
            sum.Y += partial[i].y;
            sum.Z += partial[i].z;
            totalMass += partial[i].w;
        }

        return totalMass > 0f ? sum / totalMass : Vector3.Zero;
    }

    void EnsureCentroidBuffer()
    {
        var blocks = (bodyCount + BlockSize - 1) / BlockSize;
        if (centroidPartial != 0 && centroidBlocks == blocks)
            return;
        if (centroidPartial != 0)
            CudaDriver.cuMemFree_v2(centroidPartial);
        centroidBlocks = blocks;
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out centroidPartial, (ulong)(blocks * 16)));
    }

    public void Step(float deltaTime, float gravity, float timeScale, float softening = 2f)
    {
        if (!ready || bodyCount == 0)
            return;

        EnsureContext();
        EnsureKernelsLoaded();
        EnsurePositionStorage();

        var dt = deltaTime * timeScale;
        if (dt <= 0f || gravity <= 0f)
            return;

        if (pendingVirialScale)
        {
            ApplyVirialVelocityScaling(gravity, softening);
            UploadAll();
            pendingVirialScale = false;
        }

        var blocks = (uint)((bodyCount + BlockSize - 1) / BlockSize);
        var threads = (uint)BlockSize;
        var shared = (uint)(BlockSize * Float4Bytes);

        CudaDriver.Check(CudaDriver.cuMemsetD8_v2(accDevice, 0, (ulong)(bodyCount * Float4Bytes)));

        switch (physicsMode)
        {
            case NBodyPhysicsMode.BarnesHut when barnesHut != null:
                try
                {
                    barnesHut.RebuildInterval = barnesHutRebuildInterval;
                    barnesHut.CalculateForces(posDevice, accDevice, bodyCount, gravity, softening, barnesHutTheta);
                    physicsPath = $"barnes-hut/{BarnesHutSolver.SortBackend}";
                }
                catch (Exception ex)
                {
                    var cubHint = BhCubSort.LoadError;
                    lastError = string.IsNullOrEmpty(cubHint)
                        ? $"Barnes–Hut failed ({ex.Message}); using all-pairs."
                        : $"Barnes–Hut failed ({ex.Message}); using all-pairs. {cubHint}";
                    LaunchAllPairsForces(blocks, threads, shared, gravity, softening);
                }
                break;

            case NBodyPhysicsMode.GridMonopole when gridField != null:
                try
                {
                    gridField.SetGridResolution(gridFieldResolution);
                    gridField.CalculateForces(posDevice, accDevice, bodyCount, gravity, softening,
                        gridClusterDensityThreshold, gridClusterGridResolution);
                    physicsPath = $"grid-monopole/G{gridField.GridResolution}";
                }
                catch (Exception ex)
                {
                    lastError = $"Grid field failed ({ex.Message}); using all-pairs.";
                    LaunchAllPairsForces(blocks, threads, shared, gravity, softening);
                }
                break;

            default:
                LaunchAllPairsForces(blocks, threads, shared, gravity, softening);
                break;
        }

        int bodyN = bodyCount;
        float timeStep = dt;
        int expModel = (int)expansionModel;
        float h0 = expansionH0;
        float tSim = simulationTime;
        float pull = centerPull;
        float damp = velocityDamping;
        float vmax = maxSpeed;
        nint dVel = velDevice;
        nint dAcc2 = accDevice;
        Launch(updateKernel, blocks, threads, 0,
            posDevice, dVel, dAcc2, bodyN, timeStep,
            expModel, h0, tSim, pull, damp, vmax);

        simulationTime += dt;
    }

    void LaunchAllPairsForces(uint blocks, uint threads, uint shared, float gravity, float softening)
    {
        int n = bodyCount;
        float grav = gravity;
        float soft = softening;
        Launch(forceKernel, blocks, threads, shared, posDevice, accDevice, n, grav, soft);
        physicsPath = "all-pairs";
    }

    /// <summary>Wait for pending GPU work (timing / readback).</summary>
    public void FlushGpu()
    {
        if (!ready)
            return;
        EnsureContext();
        CudaDriver.Check(CudaDriver.cuCtxSynchronize());
    }

    public Spread<Vector3> DownloadPositions()
    {
        if (!ready || bodyCount == 0 || posDevice == 0)
            return Spread.Create<Vector3>();

        EnsureContext();

        fixed (float4* dst = hostPos)
        {
            CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2((nint)dst, posDevice, (ulong)(bodyCount * Float4Bytes)));
        }

        return HostPositionsToSpread();
    }

    public Spread<Vector3> DownloadPositionsFromHost() => HostPositionsToSpread();

    Spread<Vector3> HostPositionsToSpread()
    {
        if (bodyCount <= 0 || hostPos.Length < bodyCount)
            return Spread.Create<Vector3>();

        var builder = new SpreadBuilder<Vector3>(bodyCount);
        for (var i = 0; i < bodyCount; i++)
            builder.Add(new Vector3(hostPos[i].x, hostPos[i].y, hostPos[i].z));
        return builder.ToSpread();
    }

    void Allocate(int count)
    {
        if (bodyCount == count && velDevice != 0 && HasPositionStorage())
            return;

        FreeDeviceMemory();
        bodyCount = count;
        hostPos = new float4[count];
        hostVel = new float4[count];

        EnsurePositionStorage();

        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out velDevice, (ulong)(count * Float4Bytes)));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out accDevice, (ulong)(count * Float4Bytes)));
    }

    bool HasPositionStorage() => posDevice != 0;

    void EnsurePositionStorage()
    {
        if (bodyCount <= 0)
            return;

        EnsureContext();

        if (posDevice == 0)
            CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out posDevice, (ulong)(bodyCount * Float4Bytes)));

        if (renderDevice == null)
            return;

        renderBuffer ??= new StrideRenderBuffer();
        renderBuffer.Ensure(renderDevice, bodyCount);

        if (renderPackDevice == 0)
            CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out renderPackDevice, (ulong)(bodyCount * Float3Bytes)));

        if (hostRender.Length < bodyCount)
            hostRender = new Vector3[bodyCount];
    }

    void UploadAll()
    {
        EnsureContext();
        fixed (float4* p = hostPos)
        fixed (float4* v = hostVel)
        {
            CudaDriver.Check(CudaDriver.cuMemcpyHtoD_v2(posDevice, (nint)p, (ulong)(bodyCount * Float4Bytes)));
            CudaDriver.Check(CudaDriver.cuMemcpyHtoD_v2(velDevice, (nint)v, (ulong)(bodyCount * Float4Bytes)));
        }
    }

    /// <summary>Pack physics positions into the Fuse render buffer (call once per frame).</summary>
    public void SyncRenderBuffer()
    {
        if (posDevice == 0 || bodyCount == 0 || renderBuffer?.IsReady != true
            || packKernel == 0 || renderDevice == null)
            return;

        try
        {
            EnsureContext();

            if (renderPackDevice == 0)
                CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out renderPackDevice, (ulong)(bodyCount * Float3Bytes)));

            var blocks = (uint)((bodyCount + BlockSize - 1) / BlockSize);
            var threads = (uint)BlockSize;
            var byteCount = bodyCount * Float3Bytes;

            int n = bodyCount;
            Launch(packKernel, blocks, threads, 0, posDevice, renderPackDevice, n);
            CudaDriver.Check(CudaDriver.cuCtxSynchronize());

            if (hostRender.Length < bodyCount)
                hostRender = new Vector3[bodyCount];

            fixed (Vector3* host = hostRender)
            {
                CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2(
                    (nint)host, renderPackDevice, (ulong)byteCount));
            }

            renderBuffer.Upload(renderDevice, hostRender, bodyCount);
            renderPath = "command-list-upload";
            lastError = "";
            UpdateMeanRadiusFromRenderHost();
            renderOutputsFresh = true;
        }
        catch (Exception ex)
        {
            if (!IsBenignUploadError(ex.Message))
                lastError = ex.Message;
        }
    }

    public void CacheDiagnostics(Vector3 positionAverage, float cornerBias)
    {
        cachedPositionAverage = positionAverage;
        cachedCornerBias = cornerBias;
    }

    static int ClusterCapacityForResolution(int clusterGridResolution)
    {
        var res = Math.Clamp(clusterGridResolution > 0 ? clusterGridResolution : 24, 4, 32);
        return res * res * res;
    }

    /// <summary>Allocate Stride cluster output buffers (no CUDA interop — small payloads).</summary>
    public void EnsureClusterBuffers(int clusterGridResolution, bool stubOnly = false)
    {
        if (renderDevice == null || gridClusterDensityThreshold <= 0)
            return;

        var maxClusters = stubOnly
            ? 1
            : gridField?.MaxClusters ?? 0;
        if (!stubOnly && maxClusters <= 0)
            maxClusters = ClusterCapacityForResolution(clusterGridResolution);

        clusterCentersBuffer ??= new StrideRenderBuffer();
        clusterDensitiesBuffer ??= new StrideFloatBuffer();
        clusterCentersBuffer.Ensure(renderDevice, maxClusters);
        clusterDensitiesBuffer.Ensure(renderDevice, maxClusters);
    }

    /// <summary>1-element buffers for ReadBack when cluster detection is off or count is zero.</summary>
    public void EnsureClusterReadbackStubs()
    {
        if (renderDevice == null)
            return;

        clusterCentersBuffer ??= new StrideRenderBuffer();
        clusterDensitiesBuffer ??= new StrideFloatBuffer();
        clusterCentersBuffer.Ensure(renderDevice, 1);
        clusterDensitiesBuffer.Ensure(renderDevice, 1);
    }

    /// <summary>Upload one zero entry so Stride ReadBack never receives element count 0 (GPU hang).</summary>
    public void UploadClusterBufferPlaceholder()
    {
        if (renderDevice == null || clusterCentersBuffer == null || clusterDensitiesBuffer == null)
            return;

        hostClusterCenters = [Vector3.Zero];
        hostClusterDensities = [0f];
        clusterCentersBuffer.Upload(renderDevice, hostClusterCenters, 1);
        clusterDensitiesBuffer.Upload(renderDevice, hostClusterDensities, 1);
    }

    /// <summary>Upload cluster centers/densities into Stride GPU buffers via DtoH + CommandList.</summary>
    public void SyncClusterBuffers(int clusterGridResolution)
    {
        EnsureClusterBuffers(clusterGridResolution);

        if (gridField == null || renderDevice == null || gridClusterDensityThreshold <= 0)
            return;

        var clusterCount = Math.Max(0, gridField.LastClusterCount);
        if (clusterCount == 0 || gridField.ClusterCentersDevice == 0)
        {
            UploadClusterBufferPlaceholder();
            return;
        }

        try
        {
            EnsureContext();

            if (hostClusterCenters.Length < clusterCount)
                hostClusterCenters = new Vector3[clusterCount];
            if (hostClusterDensities.Length < clusterCount)
                hostClusterDensities = new float[clusterCount];

            fixed (Vector3* centers = hostClusterCenters)
            fixed (float* densities = hostClusterDensities)
            {
                CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2(
                    (nint)centers, gridField.ClusterCentersDevice, (ulong)(clusterCount * Float3Bytes)));
                CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2(
                    (nint)densities, gridField.ClusterDensityDevice, (ulong)(clusterCount * sizeof(float))));
            }

            clusterCentersBuffer!.Upload(renderDevice, hostClusterCenters, clusterCount);
            clusterDensitiesBuffer!.Upload(renderDevice, hostClusterDensities, clusterCount);
        }
        catch (Exception ex)
        {
            if (!IsBenignUploadError(ex.Message))
                lastError = CombineErrors(lastError, ex.Message);
        }
    }

    public Spread<Vector3> DownloadClusterCenters()
    {
        var count = gridField?.LastClusterCount ?? 0;
        if (!ready || count <= 0 || gridField?.ClusterCentersDevice == 0)
            return Spread.Create<Vector3>();

        EnsureContext();
        if (hostClusterCenters.Length < count)
            hostClusterCenters = new Vector3[count];

        fixed (Vector3* host = hostClusterCenters)
        {
            CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2(
                (nint)host, gridField!.ClusterCentersDevice, (ulong)(count * Float3Bytes)));
        }

        var builder = new SpreadBuilder<Vector3>(count);
        for (var i = 0; i < count; i++)
            builder.Add(hostClusterCenters[i]);
        return builder.ToSpread();
    }

    public Spread<float> DownloadClusterDensities()
    {
        var count = gridField?.LastClusterCount ?? 0;
        if (!ready || count <= 0 || gridField?.ClusterDensityDevice == 0)
            return Spread.Create<float>();

        EnsureContext();
        if (hostClusterDensities.Length < count)
            hostClusterDensities = new float[count];

        fixed (float* host = hostClusterDensities)
        {
            CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2(
                (nint)host, gridField!.ClusterDensityDevice, (ulong)(count * sizeof(float))));
        }

        var builder = new SpreadBuilder<float>(count);
        for (var i = 0; i < count; i++)
            builder.Add(hostClusterDensities[i]);
        return builder.ToSpread();
    }

    static string CombineErrors(string a, string b)
    {
        if (string.IsNullOrEmpty(a)) return b;
        if (string.IsNullOrEmpty(b)) return a;
        return $"{a} | {b}";
    }

    static bool IsBenignUploadError(string? message)
    {
        if (string.IsNullOrEmpty(message))
            return false;

        return message.Contains("DataPointer", StringComparison.OrdinalIgnoreCase)
               || message.Contains("UpdateSubresource", StringComparison.OrdinalIgnoreCase)
               || message.Contains("Constructor on type", StringComparison.OrdinalIgnoreCase)
               || message.Contains("register:", StringComparison.OrdinalIgnoreCase)
               || message.Contains("invalid argument", StringComparison.OrdinalIgnoreCase);
    }

    internal static string SanitizeInitError(string? error)
    {
        if (string.IsNullOrWhiteSpace(error))
            return "";

        var parts = error.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var kept = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            if (!IsBenignUploadError(part))
                kept.Add(part);
        }

        return kept.Count == 0 ? "" : string.Join(" | ", kept);
    }

    void Launch(nint kernel, uint gridX, uint blockX, uint sharedBytes, params object[] args)
    {
        var n = args.Length;
        try
        {
            for (var i = 0; i < n; i++)
            {
                launchArgHandles[i] = GCHandle.Alloc(args[i], GCHandleType.Pinned);
                launchArgPtrs[i] = launchArgHandles[i].AddrOfPinnedObject();
                launchIndHandles[i] = GCHandle.Alloc(launchArgPtrs[i], GCHandleType.Pinned);
                launchParamArray[i] = Marshal.ReadIntPtr(launchIndHandles[i].AddrOfPinnedObject());
            }

            fixed (nint* kernelParams = launchParamArray)
            {
                CudaDriver.Check(CudaDriver.cuLaunchKernel(
                    kernel,
                    gridX, 1, 1,
                    blockX, 1, 1,
                    sharedBytes,
                    0,
                    (nint)kernelParams,
                    0));
            }
        }
        finally
        {
            for (var i = 0; i < n; i++)
            {
                if (launchIndHandles[i].IsAllocated) launchIndHandles[i].Free();
                if (launchArgHandles[i].IsAllocated) launchArgHandles[i].Free();
            }
        }
    }

    void EnsureContext()
    {
        if (renderDevice != null)
        {
            CudaD3D11Binding.EnsureContext(
                renderDevice, ref context, ref deviceIndex, ref ownsContext, ref boundD3d11Device, ref deviceName);
            return;
        }

        if (context == 0)
        {
            deviceIndex = SelectCudaDevice(out deviceName);
            var primary = CudaDriver.cuDevicePrimaryCtxRetain(out context, deviceIndex);
            if (primary == CudaDriver.CUDA_SUCCESS)
                ownsContext = false;
            else
            {
                CudaDriver.Check(CudaDriver.cuCtxCreate_v2(out context, 0, deviceIndex));
                ownsContext = true;
            }
        }

        CudaDriver.Check(CudaDriver.cuCtxSetCurrent(context));
        BhCubSort.BindCudaDevice(deviceIndex);
    }

    static List<(byte[] image, string kind)> LoadEmbeddedKernelImages()
    {
        var results = new List<(byte[] image, string kind)>();
        var asm = typeof(CudaNBodySolver).Assembly;
        // Prefer multi-arch fatbin; legacy cubin/ptx kept as fallbacks.
        foreach (var suffix in new[] { "nbody_kernels.fatbin", "nbody_kernels.cubin", "nbody_kernels.ptx" })
        {
            var name = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
            if (name == null)
                continue;
            using var stream = asm.GetManifestResourceStream(name);
            if (stream == null)
                continue;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            var kind = suffix.EndsWith(".fatbin", StringComparison.OrdinalIgnoreCase) ? "fatbin"
                : suffix.EndsWith(".cubin", StringComparison.OrdinalIgnoreCase) ? "cubin"
                : "ptx";
            results.Add((ms.ToArray(), kind));
        }

        return results;
    }

    void FreeDeviceMemory()
    {
        renderBuffer?.Dispose();
        renderBuffer = null;
        clusterCentersBuffer?.Dispose();
        clusterCentersBuffer = null;
        clusterDensitiesBuffer?.Dispose();
        clusterDensitiesBuffer = null;

        if (renderPackDevice != 0) CudaDriver.cuMemFree_v2(renderPackDevice);
        if (centroidPartial != 0) CudaDriver.cuMemFree_v2(centroidPartial);
        if (posDevice != 0) CudaDriver.cuMemFree_v2(posDevice);
        if (velDevice != 0) CudaDriver.cuMemFree_v2(velDevice);
        if (accDevice != 0) CudaDriver.cuMemFree_v2(accDevice);
        posDevice = velDevice = accDevice = renderPackDevice = centroidPartial = 0;
        centroidBlocks = 0;
        bodyCount = 0;
    }

    void FreeDevice() => FreeDeviceMemory();

    public void Dispose()
    {
        barnesHut?.Dispose();
        barnesHut = null;
        FreeDevice();
        if (module != 0)
            CudaDriver.cuModuleUnload(module);
        if (context != 0)
        {
            if (renderDevice != null)
                CudaD3D11Binding.ReleaseContext(ref context, ref deviceIndex, ref ownsContext);
            else if (ownsContext)
                CudaDriver.cuCtxDestroy_v2(context);
            else
                CudaDriver.cuDevicePrimaryCtxRelease(deviceIndex);
            context = 0;
        }
        boundD3d11Device = 0;
        module = 0;
        ready = false;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct float4
    {
        public float x, y, z, w;
        public float4(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
    }
}

static unsafe class CudaDriver
{
    public const int CUDA_SUCCESS = 0;

    [DllImport("nvcuda.dll")]
    public static extern int cuInit(uint flags);

    [DllImport("nvcuda.dll")]
    public static extern int cuDeviceGet(out int device, int ordinal);

    [DllImport("nvcuda.dll")]
    public static extern int cuDeviceGetCount(out int count);

    [DllImport("nvcuda.dll")]
    public static extern int cuDeviceGetName(byte[] name, int len, int dev);

    public static string? TryGetDeviceName(int device)
    {
        var buffer = new byte[256];
        if (cuDeviceGetName(buffer, buffer.Length, device) != CUDA_SUCCESS)
            return null;
        var end = Array.IndexOf(buffer, (byte)0);
        if (end < 0)
            end = buffer.Length;
        return System.Text.Encoding.ASCII.GetString(buffer, 0, end);
    }

    [DllImport("nvcuda.dll")]
    public static extern int cuCtxCreate_v2(out nint ctx, uint flags, int dev);

    [DllImport("nvcuda.dll")]
    public static extern int cuCtxSetCurrent(nint ctx);

    [DllImport("nvcuda.dll")]
    public static extern int cuDevicePrimaryCtxRetain(out nint pctx, int dev);

    [DllImport("nvcuda.dll")]
    public static extern int cuDevicePrimaryCtxRelease(int dev);

    [DllImport("nvcuda.dll")]
    public static extern int cuCtxDestroy_v2(nint ctx);

    [DllImport("nvcuda.dll")]
    public static extern int cuModuleLoadData(out nint module, nint image);

    [DllImport("nvcuda.dll")]
    public static extern int cuModuleUnload(nint module);

    [DllImport("nvcuda.dll")]
    public static extern int cuModuleGetFunction(out nint hfunc, nint module, [MarshalAs(UnmanagedType.LPStr)] string name);

    [DllImport("nvcuda.dll")]
    public static extern int cuMemAlloc_v2(out nint dptr, ulong bytesize);

    [DllImport("nvcuda.dll")]
    public static extern int cuMemFree_v2(nint dptr);

    [DllImport("nvcuda.dll")]
    public static extern int cuMemcpyHtoD_v2(nint dst, nint src, ulong bytesize);

    [DllImport("nvcuda.dll")]
    public static extern int cuMemcpyDtoH_v2(nint dst, nint src, ulong bytesize);

    [DllImport("nvcuda.dll")]
    public static extern int cuMemsetD8_v2(nint dst, byte value, ulong count);

    [DllImport("nvcuda.dll")]
    public static extern int cuLaunchKernel(
        nint f,
        uint gridDimX, uint gridDimY, uint gridDimZ,
        uint blockDimX, uint blockDimY, uint blockDimZ,
        uint sharedMemBytes,
        nint stream,
        nint kernelParams,
        nint extra);

    [DllImport("nvcuda.dll")]
    public static extern int cuLaunchCooperativeKernel(
        nint f,
        uint gridDimX, uint gridDimY, uint gridDimZ,
        uint blockDimX, uint blockDimY, uint blockDimZ,
        uint sharedMemBytes,
        nint stream,
        nint kernelParams);

    [DllImport("nvcuda.dll")]
    public static extern int cuMemcpyDtoD_v2(nint dst, nint src, ulong bytesize);

    [DllImport("nvcuda.dll")]
    public static extern int cuGraphicsResourceSetMapFlags(nint resource, uint flags);

    [DllImport("nvcuda.dll")]
    public static extern int cuD3D11GetDevices(
        out uint cudaDeviceCount,
        int[] cudaDevices,
        uint cudaDeviceCountMax,
        nint d3d11Device,
        uint deviceList);

    [DllImport("nvcuda.dll")]
    public static extern int cuGraphicsD3D11RegisterResource(out nint pCudaResource, nint pD3DResource, uint flags);

    [DllImport("nvcuda.dll")]
    public static extern int cuGraphicsUnregisterResource(nint resource);

    [DllImport("nvcuda.dll")]
    public static extern int cuGraphicsMapResources(uint count, nint* resources, nint stream);

    [DllImport("nvcuda.dll")]
    public static extern int cuGraphicsUnmapResources(uint count, nint* resources, nint stream);

    [DllImport("nvcuda.dll")]
    public static extern int cuGraphicsResourceGetMappedPointer(out nint pDevicePointer, out ulong pSize, nint resource);

    [DllImport("nvcuda.dll")]
    public static extern int cuCtxSynchronize();

    public static void Check(int result)
    {
        if (result != CUDA_SUCCESS)
        {
            cuGetErrorString(result, out var ptr);
            var msg = Marshal.PtrToStringAnsi(ptr);
            throw new InvalidOperationException(string.IsNullOrEmpty(msg) ? $"CUDA driver error {result}" : msg);
        }
    }

    [DllImport("nvcuda.dll")]
    static extern int cuGetErrorString(int error, out nint pStr);
}
