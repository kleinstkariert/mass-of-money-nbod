using Stride.Graphics;

namespace VL.NBody.CUDA;

/// <summary>
/// Stride Vector3 render buffer registered for CUDA–D3D11 interop.
/// Receives packed positions via GPU DtoD into the mapped D3D11 resource.
/// </summary>
sealed unsafe class CudaInteropRenderBuffer : IDisposable
{
    const uint RegisterFlagsWriteDiscard = 2;
    const uint MapFlagsWriteDiscard = 2;
    const int Float3Bytes = 12;

    Stride.Graphics.Buffer? strideBuffer;
    readonly StrideRenderBuffer cpuUpload = new();
    nint cudaResource;
    bool interopRegistered;
    bool interopRegisterFailed;
    bool isMapped;
    GraphicsDevice? device;
    int elementCount;

    public bool IsReady => strideBuffer != null;
    public bool UsesGpuInterop => interopRegistered;
    public string? InteropError { get; private set; }
    public string? LastFailureStage { get; private set; }
    public Stride.Graphics.Buffer? StrideBuffer => strideBuffer;

    public bool Matches(GraphicsDevice graphicsDevice, int count)
        => IsReady
           && elementCount == count
           && ReferenceEquals(device, graphicsDevice);

    public void Ensure(GraphicsDevice graphicsDevice, int count, Action ensureCudaContext)
    {
        if (Matches(graphicsDevice, count))
            return;

        DisposeInterop();
        device = graphicsDevice;
        elementCount = count;
        InteropError = null;
        LastFailureStage = null;

        var initial = new Vector3[count];
        strideBuffer = Stride.Graphics.Buffer.New(graphicsDevice, initial,
            BufferFlags.StructuredBuffer | BufferFlags.ShaderResource,
            GraphicsResourceUsage.Default);

        cpuUpload.Adopt(strideBuffer, graphicsDevice, count);
        // Interop registration is deferred until the first copy attempt (D3D11/CUDA must be ready).
    }

    void RegisterInterop(GraphicsDevice graphicsDevice, Action ensureCudaContext)
    {
        interopRegistered = false;
        InteropError = null;
        LastFailureStage = "register";
        if (strideBuffer == null)
            return;

        try
        {
            ensureCudaContext();
            StrideD3D11Flush.Flush(graphicsDevice);

            var nativePtr = StrideNativeInterop.GetD3D11ResourcePointer(strideBuffer);
            CudaDriver.Check(CudaDriver.cuGraphicsD3D11RegisterResource(
                out cudaResource, nativePtr, RegisterFlagsWriteDiscard));
            CudaDriver.Check(CudaDriver.cuGraphicsResourceSetMapFlags(cudaResource, MapFlagsWriteDiscard));
            interopRegistered = true;
            InteropError = null;
            LastFailureStage = null;
        }
        catch (Exception ex)
        {
            InteropError = $"{LastFailureStage}: {ex.Message}";
            if (cudaResource != 0)
            {
                CudaDriver.cuGraphicsUnregisterResource(cudaResource);
                cudaResource = 0;
            }
            interopRegistered = false;
        }
    }

    public bool TryCopyDeviceToD3D(
        GraphicsDevice graphicsDevice,
        nint srcDevice,
        int byteCount,
        Action ensureCudaContext,
        out string? error)
    {
        error = null;
        if (strideBuffer == null || byteCount <= 0)
            return false;

        if (!interopRegistered)
        {
            if (interopRegisterFailed)
                return false;
            RegisterInterop(graphicsDevice, ensureCudaContext);
            if (!interopRegistered)
            {
                interopRegisterFailed = true;
                return false;
            }
        }

        try
        {
            ensureCudaContext();
            StrideD3D11Flush.Flush(graphicsDevice);

            WithMappedPointer(mappedPtr =>
            {
                CudaDriver.Check(CudaDriver.cuMemcpyDtoD_v2(mappedPtr, srcDevice, (ulong)byteCount));
            });

            LastFailureStage = null;
            return true;
        }
        catch (Exception ex)
        {
            LastFailureStage = "map/copy";
            error = ex.Message;
            return false;
        }
    }

    public void DisableInterop(string reason)
    {
        if (!interopRegistered && cudaResource == 0)
        {
            InteropError = reason;
            return;
        }

        ForceUnmap();
        if (cudaResource != 0)
        {
            CudaDriver.cuGraphicsUnregisterResource(cudaResource);
            cudaResource = 0;
        }

        interopRegistered = false;
        InteropError = reason;
    }

    public void UploadCpu(GraphicsDevice graphicsDevice, Vector3[] positions, int count)
        => cpuUpload.Upload(graphicsDevice, positions, count);

    void WithMappedPointer(Action<nint> action)
    {
        if (!interopRegistered || cudaResource == 0)
            throw new InvalidOperationException("CUDA graphics resource is not registered.");

        ForceUnmap();

        nint resource = cudaResource;
        CudaDriver.Check(CudaDriver.cuGraphicsMapResources(1, &resource, 0));
        isMapped = true;

        try
        {
            CudaDriver.Check(CudaDriver.cuGraphicsResourceGetMappedPointer(
                out var mappedPtr, out var mappedSize, cudaResource));

            var required = (ulong)(elementCount * Float3Bytes);
            if (mappedSize < required)
                throw new InvalidOperationException(
                    $"Mapped D3D11 buffer too small ({mappedSize} < {required} bytes).");

            action(mappedPtr);
            CudaDriver.Check(CudaDriver.cuCtxSynchronize());
        }
        finally
        {
            ForceUnmap();
        }
    }

    void ForceUnmap()
    {
        if (!interopRegistered || !isMapped)
            return;

        nint resource = cudaResource;
        CudaDriver.cuGraphicsUnmapResources(1, &resource, 0);
        isMapped = false;
    }

    void DisposeInterop()
    {
        if (cudaResource != 0)
        {
            ForceUnmap();
            CudaDriver.cuGraphicsUnregisterResource(cudaResource);
            cudaResource = 0;
        }

        interopRegistered = false;
        interopRegisterFailed = false;
        strideBuffer?.Dispose();
        strideBuffer = null;
        cpuUpload.ReleaseBufferReference();
        elementCount = 0;
        device = null;
        InteropError = null;
        LastFailureStage = null;
    }

    public void Dispose() => DisposeInterop();
}
