using Stride.Core.Mathematics;
using Stride.Graphics;

namespace VL.NBody.CUDA;

/// <summary>Stride Vector3 D3D11 buffer registered for CUDA — Fuse Position attribute compatible.</summary>
sealed unsafe class CudaInteropBuffer : IDisposable
{
    const uint RegisterFlagsWriteDiscard = 2;

    Stride.Graphics.Buffer? strideBuffer;
    nint cudaResource;
    bool isMapped;
    int elementCount;
    GraphicsDevice? device;

    public bool IsReady => cudaResource != 0 && strideBuffer != null;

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

        ensureCudaContext();

        var initial = new Vector3[count];
        strideBuffer = Stride.Graphics.Buffer.New(graphicsDevice, initial,
            BufferFlags.StructuredBuffer | BufferFlags.ShaderResource,
            GraphicsResourceUsage.Default);

        var nativePtr = StrideNativeInterop.GetD3D11ResourcePointer(strideBuffer);
        CudaDriver.Check(CudaDriver.cuGraphicsD3D11RegisterResource(
            out cudaResource, nativePtr, RegisterFlagsWriteDiscard));
    }

    /// <summary>Map interop buffer, run action with device pointer, then always unmap.</summary>
    public void WithMappedPointer(Action<nint> action, Action ensureCudaContext)
    {
        if (!IsReady)
            return;

        ensureCudaContext();
        ForceUnmap();

        nint resource = cudaResource;
        CudaDriver.Check(CudaDriver.cuGraphicsMapResources(1, &resource, 0));
        CudaDriver.Check(CudaDriver.cuGraphicsResourceGetMappedPointer(out var mappedPtr, out _, cudaResource));
        isMapped = true;

        try
        {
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
        if (!IsReady || !isMapped)
            return;

        nint resource = cudaResource;
        CudaDriver.cuGraphicsUnmapResources(1, &resource, 0);
        isMapped = false;
    }

    void DisposeInterop()
    {
        ForceUnmap();

        if (cudaResource != 0)
        {
            CudaDriver.cuGraphicsUnregisterResource(cudaResource);
            cudaResource = 0;
        }

        strideBuffer?.Dispose();
        strideBuffer = null;
        elementCount = 0;
        device = null;
    }

    public void Dispose() => DisposeInterop();
}
