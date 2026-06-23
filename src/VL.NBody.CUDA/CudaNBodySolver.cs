using System.Reflection;
using System.Runtime.InteropServices;
using Stride.Graphics;

namespace VL.NBody.CUDA;

/// <summary>CUDA Driver API wrapper for GPU N-body stepping.</summary>
sealed unsafe class CudaNBodySolver : IDisposable
{
    const int BlockSize = 256;
    const int Float4Bytes = 16;

    nint context;
    nint module;
    nint forceKernel;
    nint updateKernel;
    nint impulseKernel;
    nint posDevice;
    nint velDevice;
    nint accDevice;
    nint impulseDevice;
    CudaInteropBuffer? posInterop;
    GraphicsDevice? renderDevice;
    int bodyCount;
    int deviceIndex;
    float4[] hostPos = [];
    float4[] hostVel = [];
    bool ready;
    bool ownsContext;
    string lastError = "";

    public bool IsReady => ready;
    public string LastError => lastError;
    public int BodyCount => bodyCount;
    public Stride.Graphics.Buffer? PositionsBuffer => posInterop?.StrideBuffer;

    public void BindRenderDevice(GraphicsDevice device) => renderDevice = device;

    public CudaNBodySolver()
    {
        ready = TryInitialize();
    }

    bool TryInitialize()
    {
        try
        {
            CudaDriver.Check(CudaDriver.cuInit(0));
            CudaDriver.Check(CudaDriver.cuDeviceGet(out deviceIndex, 0));

            // Share Gamma/Stride's primary CUDA context instead of creating a competing one.
            var primary = CudaDriver.cuDevicePrimaryCtxRetain(out context, deviceIndex);
            if (primary == CudaDriver.CUDA_SUCCESS)
            {
                ownsContext = false;
            }
            else
            {
                CudaDriver.Check(CudaDriver.cuCtxCreate_v2(out context, 0, deviceIndex));
                ownsContext = true;
            }

            CudaDriver.Check(CudaDriver.cuCtxSetCurrent(context));

            var ptx = LoadEmbeddedPtx();
            if (ptx == null)
            {
                lastError = "Embedded PTX not found. Run scripts\\build_nbody_ptx.ps1";
                return false;
            }

            fixed (byte* ptxPtr = ptx)
            {
                CudaDriver.Check(CudaDriver.cuModuleLoadData(out module, (nint)ptxPtr));
            }

            CudaDriver.Check(CudaDriver.cuModuleGetFunction(out forceKernel, module, "calculate_forces"));
            CudaDriver.Check(CudaDriver.cuModuleGetFunction(out updateKernel, module, "update"));
            CudaDriver.Check(CudaDriver.cuModuleGetFunction(out impulseKernel, module, "apply_impulses"));
            return true;
        }
        catch (Exception ex)
        {
            lastError = ex.Message;
            return false;
        }
    }

    public void SetRing(int bodyCount, float radius, float gravity)
    {
        if (!ready)
            throw new InvalidOperationException(lastError.Length > 0 ? lastError : "CUDA is not available.");

        if (bodyCount < 2)
            bodyCount = 2;

        var positions = new SpreadBuilder<Vector3>(bodyCount);
        var velocities = new SpreadBuilder<Vector3>(bodyCount);
        var masses = new SpreadBuilder<float>(bodyCount);

        // Rough circular-orbit speed for a uniform ring (not a stable equilibrium, but sane for GPU smoke test).
        var totalMass = bodyCount;
        var orbitSpeed = MathF.Sqrt(MathF.Max(gravity, 1e-6f) * totalMass / MathF.Max(radius, 1e-6f)) * 0.95f;

        for (var i = 0; i < bodyCount; i++)
        {
            var angle = (float)(2.0 * Math.PI * i / bodyCount);
            var x = radius * MathF.Cos(angle);
            var y = radius * MathF.Sin(angle);
            var tangent = new Vector3(-MathF.Sin(angle), MathF.Cos(angle), 0f);
            positions.Add(new Vector3(x, y, 0f));
            velocities.Add(tangent * orbitSpeed);
            masses.Add(1f);
        }

        SetBodies(positions.ToSpread(), velocities.ToSpread(), masses.ToSpread());
    }

    public void SetBodies(Spread<Vector3> positions, Spread<Vector3> velocities, Spread<float> masses)
    {
        if (!ready)
            throw new InvalidOperationException("CUDA is not available. Build PTX via scripts/build_nbody_ptx.ps1");

        EnsureContext();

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
    }

    public void Step(float deltaTime, float gravity, float timeScale, float softening = 2f)
    {
        if (!ready || bodyCount == 0)
            return;

        EnsureContext();

        var dt = deltaTime * timeScale;
        if (dt <= 0f || gravity <= 0f)
            return;

        var blocks = (uint)((bodyCount + BlockSize - 1) / BlockSize);
        var threads = (uint)BlockSize;
        var shared = (uint)(BlockSize * Float4Bytes);

        CudaDriver.Check(CudaDriver.cuMemsetD8_v2(accDevice, 0, (ulong)(bodyCount * Float4Bytes)));

        var mappedPos = MapPositions();
        try
        {
            int n = bodyCount;
            float timeStep = dt;
            float grav = gravity;
            float soft = softening;
            nint dPos = mappedPos;
            nint dAcc = accDevice;

            Launch(forceKernel, blocks, threads, shared,
                dPos, dAcc, n, grav, soft);

            nint dVel = velDevice;
            Launch(updateKernel, blocks, threads, 0,
                dPos, dVel, dAcc, n, timeStep);
        }
        finally
        {
            UnmapPositions();
        }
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
        if (!ready || bodyCount == 0)
            return Spread.Create<Vector3>();

        EnsureContext();

        var mappedPos = MapPositions();
        try
        {
            fixed (float4* dst = hostPos)
            {
                CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2((nint)dst, mappedPos, (ulong)(bodyCount * Float4Bytes)));
            }
        }
        finally
        {
            UnmapPositions();
        }

        var builder = new SpreadBuilder<Vector3>(bodyCount);
        for (var i = 0; i < bodyCount; i++)
            builder.Add(new Vector3(hostPos[i].x, hostPos[i].y, hostPos[i].z));
        return builder.ToSpread();
    }

    void Allocate(int count)
    {
        var wantInterop = renderDevice != null;
        var hasInterop = posInterop != null;
        if (bodyCount == count && velDevice != 0 && hasInterop == wantInterop && (!wantInterop ? posDevice != 0 : hasInterop))
            return;

        FreeDevice();
        bodyCount = count;
        hostPos = new float4[count];
        hostVel = new float4[count];

        if (renderDevice != null)
        {
            posInterop ??= new CudaInteropBuffer();
            posInterop.Ensure(renderDevice, count);
        }
        else
        {
            CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out posDevice, (ulong)(count * Float4Bytes)));
        }

        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out velDevice, (ulong)(count * Float4Bytes)));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out accDevice, (ulong)(count * Float4Bytes)));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out impulseDevice, (ulong)(count * Float4Bytes)));
    }

    void UploadAll()
    {
        var mappedPos = MapPositions();
        try
        {
            fixed (float4* p = hostPos)
            fixed (float4* v = hostVel)
            {
                CudaDriver.Check(CudaDriver.cuMemcpyHtoD_v2(mappedPos, (nint)p, (ulong)(bodyCount * Float4Bytes)));
                CudaDriver.Check(CudaDriver.cuMemcpyHtoD_v2(velDevice, (nint)v, (ulong)(bodyCount * Float4Bytes)));
            }
        }
        finally
        {
            UnmapPositions();
        }
    }

    nint MapPositions()
    {
        if (posInterop != null)
            return posInterop.MapDevicePointer();
        return posDevice;
    }

    void UnmapPositions()
    {
        posInterop?.Unmap();
    }

    static void Launch(nint kernel, uint gridX, uint blockX, uint sharedBytes, params object[] args)
    {
        var argHandles = new GCHandle[args.Length];
        var argPtrs = new nint[args.Length];
        var indHandles = new GCHandle[args.Length];
        var paramArray = new nint[args.Length];

        try
        {
            for (var i = 0; i < args.Length; i++)
            {
                argHandles[i] = GCHandle.Alloc(args[i], GCHandleType.Pinned);
                argPtrs[i] = argHandles[i].AddrOfPinnedObject();
                indHandles[i] = GCHandle.Alloc(argPtrs[i], GCHandleType.Pinned);
                paramArray[i] = Marshal.ReadIntPtr(indHandles[i].AddrOfPinnedObject());
            }

            fixed (nint* kernelParams = paramArray)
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
            foreach (var h in indHandles)
                if (h.IsAllocated) h.Free();
            foreach (var h in argHandles)
                if (h.IsAllocated) h.Free();
        }
    }

    void EnsureContext()
    {
        if (context != 0)
            CudaDriver.Check(CudaDriver.cuCtxSetCurrent(context));
    }

    static byte[]? LoadEmbeddedPtx()
    {
        var asm = typeof(CudaNBodySolver).Assembly;
        var name = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("nbody_kernels.ptx", StringComparison.OrdinalIgnoreCase));
        if (name == null)
            return null;
        using var stream = asm.GetManifestResourceStream(name);
        if (stream == null)
            return null;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    void FreeDevice()
    {
        posInterop?.Dispose();
        posInterop = null;

        if (posDevice != 0) CudaDriver.cuMemFree_v2(posDevice);
        if (velDevice != 0) CudaDriver.cuMemFree_v2(velDevice);
        if (accDevice != 0) CudaDriver.cuMemFree_v2(accDevice);
        if (impulseDevice != 0) CudaDriver.cuMemFree_v2(impulseDevice);
        posDevice = velDevice = accDevice = impulseDevice = 0;
        bodyCount = 0;
    }

    public void Dispose()
    {
        FreeDevice();
        if (module != 0)
            CudaDriver.cuModuleUnload(module);
        if (context != 0)
        {
            if (ownsContext)
                CudaDriver.cuCtxDestroy_v2(context);
            else
                CudaDriver.cuDevicePrimaryCtxRelease(deviceIndex);
        }
        module = context = 0;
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
    public static extern int cuGraphicsD3D11RegisterResource(out nint pCudaResource, nint pD3DResource, uint flags);

    [DllImport("nvcuda.dll")]
    public static extern int cuGraphicsUnregisterResource(nint resource);

    [DllImport("nvcuda.dll")]
    public static extern int cuGraphicsMapResources(uint count, nint* resources, nint stream);

    [DllImport("nvcuda.dll")]
    public static extern int cuGraphicsUnmapResources(uint count, nint* resources, nint stream);

    [DllImport("nvcuda.dll")]
    public static extern int cuGraphicsResourceGetMappedPointer(out nint pDevicePointer, out ulong pSize, nint resource);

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
