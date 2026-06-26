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
    nint impulseKernel;
    nint packKernel;
    nint centroidKernel;
    BarnesHutSolver? barnesHut;
    nint posDevice;
    nint velDevice;
    nint accDevice;
    nint impulseDevice;
    nint renderPackDevice;
    nint centroidPartial;
    int centroidBlocks;
    CudaInteropRenderBuffer? renderBuffer;
    GraphicsDevice? renderDevice;
    int bodyCount;
    int deviceIndex;
    float4[] hostPos = [];
    float4[] hostVel = [];
    Vector3[] hostRender = [];
    bool ready;
    bool kernelsLoaded;
    bool ownsContext;
    nint boundD3d11Device;
    string lastError = "";
    string renderPath = "";
    string physicsPath = "all-pairs";
    string deviceName = "";
    bool forceAllPairsOnly;
    bool useBarnesHut;
    Vector3 initialCentroid;
    Vector3 cornerDirection;
    readonly GCHandle[] launchArgHandles = new GCHandle[16];
    readonly nint[] launchArgPtrs = new nint[16];
    readonly GCHandle[] launchIndHandles = new GCHandle[16];
    readonly nint[] launchParamArray = new nint[16];

    public bool IsReady => ready;
    public string LastError => lastError;
    public string DeviceName => deviceName;
    public string RenderPath => renderPath;
    public string PhysicsPath => physicsPath;
    public int BodyCount => bodyCount;
    public Stride.Graphics.Buffer? PositionsBuffer => renderBuffer?.StrideBuffer;

    public void ForceAllPairsOnly(bool enabled) => forceAllPairsOnly = enabled;

    /// <summary>When true, use Barnes–Hut instead of all-pairs (manual toggle; no body-count auto-switch).</summary>
    public bool UseBarnesHut
    {
        get => useBarnesHut;
        set => useBarnesHut = value;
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

            barnesHut!.CalculateForces(posDevice, accBh, bodyCount, gravity, softening, BarnesHutSolver.DefaultTheta);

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

        var (image, kind) = LoadEmbeddedKernelImage()
            ?? throw new InvalidOperationException("Embedded kernel image not found. Run scripts\\build_nbody_ptx.ps1");

        fixed (byte* imagePtr = image)
        {
            CudaDriver.Check(CudaDriver.cuModuleLoadData(out module, (nint)imagePtr));
        }

        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out forceKernel, module, "calculate_forces"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out updateKernel, module, "update"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out impulseKernel, module, "apply_impulses"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out packKernel, module, "pack_positions"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out centroidKernel, module, "reduce_centroid"));
        barnesHut = new BarnesHutSolver(module);
        kernelsLoaded = true;
        lastError = "";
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
        if (!ready)
            throw new InvalidOperationException("CUDA is not available. Build PTX via scripts/build_nbody_ptx.ps1");

        EnsureContext();
        EnsureKernelsLoaded();

        var count = Math.Min(positions.Count, Math.Min(velocities.Count, masses.Count));
        if (count <= 0)
            throw new ArgumentException("Need at least one body.");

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
        UpdateInitialCentroid();

        if (useBarnesHut)
            EnsureBarnesHutCapacity();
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

        var blocks = (uint)((bodyCount + BlockSize - 1) / BlockSize);
        var threads = (uint)BlockSize;
        var shared = (uint)(BlockSize * Float4Bytes);

        CudaDriver.Check(CudaDriver.cuMemsetD8_v2(accDevice, 0, (ulong)(bodyCount * Float4Bytes)));

        if (useBarnesHut && !forceAllPairsOnly && barnesHut != null)
        {
            try
            {
                barnesHut.CalculateForces(posDevice, accDevice, bodyCount, gravity, softening, BarnesHutSolver.DefaultTheta);
                physicsPath = "barnes-hut";
            }
            catch (Exception ex)
            {
                lastError = $"Barnes–Hut failed ({ex.Message}); using all-pairs.";
                int n = bodyCount;
                float grav = gravity;
                float soft = softening;
                Launch(forceKernel, blocks, threads, shared, posDevice, accDevice, n, grav, soft);
                physicsPath = "all-pairs";
            }
        }
        else
        {
            int n = bodyCount;
            float grav = gravity;
            float soft = softening;
            nint dPos = posDevice;
            nint dAcc = accDevice;

            Launch(forceKernel, blocks, threads, shared,
                dPos, dAcc, n, grav, soft);
            physicsPath = "all-pairs";
        }

        int bodyN = bodyCount;
        float timeStep = dt;
        nint dVel = velDevice;
        nint dAcc2 = accDevice;
        Launch(updateKernel, blocks, threads, 0,
            posDevice, dVel, dAcc2, bodyN, timeStep);
    }

    public void ApplyImpulses(Spread<Vector3> impulses, float impulseStrength)
    {
        if (!ready || bodyCount == 0 || impulseStrength == 0f)
            return;

        EnsureContext();

        var impulseHost = new float4[bodyCount];
        var count = Math.Min(impulses.Count, bodyCount);
        for (var i = 0; i < count; i++)
        {
            var imp = impulses[i];
            impulseHost[i] = new float4(imp.X, imp.Y, imp.Z, 0f);
        }

        fixed (float4* src = impulseHost)
        {
            CudaDriver.Check(CudaDriver.cuMemcpyHtoD_v2(impulseDevice, (nint)src, (ulong)(bodyCount * Float4Bytes)));
        }

        int n = bodyCount;
        float strength = impulseStrength;
        Launch(impulseKernel, (uint)((bodyCount + BlockSize - 1) / BlockSize), (uint)BlockSize, 0,
            velDevice, impulseDevice, n, strength);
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
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out impulseDevice, (ulong)(count * Float4Bytes)));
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

        renderBuffer ??= new CudaInteropRenderBuffer();
        renderBuffer.Ensure(renderDevice, bodyCount, EnsureContext);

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

            string? interopError = null;
            if (renderBuffer.UsesGpuInterop
                && renderBuffer.TryCopyDeviceToD3D(
                    renderDevice, renderPackDevice, byteCount, EnsureContext, out interopError))
            {
                lastError = "";
                renderPath = "cuda-d3d11-interop";
                return;
            }

            if (!string.IsNullOrEmpty(interopError))
            {
                var stage = renderBuffer.LastFailureStage ?? "map/copy";
                renderBuffer.DisableInterop($"CUDA–D3D11 interop {stage} failed: {interopError}");
            }
            else if (!string.IsNullOrEmpty(renderBuffer.InteropError))
            {
                lastError = renderBuffer.InteropError;
            }

            if (hostRender.Length < bodyCount)
                hostRender = new Vector3[bodyCount];

            fixed (Vector3* host = hostRender)
            {
                CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2(
                    (nint)host, renderPackDevice, (ulong)byteCount));
            }

            renderBuffer.UploadCpu(renderDevice, hostRender, bodyCount);
            renderPath = "command-list-upload";
            lastError = "";
        }
        catch (Exception ex)
        {
            lastError = ex.Message;
        }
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
    }

    static (byte[] image, string kind)? LoadEmbeddedKernelImage()
    {
        var asm = typeof(CudaNBodySolver).Assembly;
        foreach (var suffix in new[] { "nbody_kernels.cubin", "nbody_kernels.ptx" })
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
            return (ms.ToArray(), suffix.EndsWith(".cubin") ? "cubin" : "ptx");
        }

        return null;
    }

    void FreeDeviceMemory()
    {
        renderBuffer?.Dispose();
        renderBuffer = null;

        if (renderPackDevice != 0) CudaDriver.cuMemFree_v2(renderPackDevice);
        if (centroidPartial != 0) CudaDriver.cuMemFree_v2(centroidPartial);
        if (posDevice != 0) CudaDriver.cuMemFree_v2(posDevice);
        if (velDevice != 0) CudaDriver.cuMemFree_v2(velDevice);
        if (accDevice != 0) CudaDriver.cuMemFree_v2(accDevice);
        if (impulseDevice != 0) CudaDriver.cuMemFree_v2(impulseDevice);
        posDevice = velDevice = accDevice = impulseDevice = renderPackDevice = centroidPartial = 0;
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
