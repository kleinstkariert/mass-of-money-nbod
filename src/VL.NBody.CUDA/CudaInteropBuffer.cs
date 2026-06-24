using Stride.Core.Mathematics;
using Stride.Graphics;

namespace VL.NBody.CUDA;

/// <summary>Stride D3D11 structured buffer registered for CUDA kernel access (zero-copy render path).</summary>
sealed unsafe class CudaInteropBuffer : IDisposable
{
    const int Float4Bytes = 16;

    Stride.Graphics.Buffer? strideBuffer;
    nint cudaResource;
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

        // StructuredBuffer flag is required — without it Stride leaves StructureByteStride at 0
        // and internal view setup can throw DivideByZeroException.
        var initial = new Vector4[count];
        strideBuffer = Stride.Graphics.Buffer.New(graphicsDevice, initial,
            BufferFlags.StructuredBuffer | BufferFlags.ShaderResource,
            GraphicsResourceUsage.Default);

        var nativePtr = StrideNativeInterop.GetD3D11ResourcePointer(strideBuffer);
        CudaDriver.Check(CudaDriver.cuGraphicsD3D11RegisterResource(out cudaResource, nativePtr, 0));
    }

    /// <summary>GPU-only copy from a CUDA device pointer into the registered D3D11 buffer.</summary>
    public void CopyFromDevice(nint srcDevice, int count, Action ensureCudaContext)
    {
        if (!IsReady || count <= 0 || srcDevice == 0)
            return;

        ensureCudaContext();

        var dst = MapDevicePointer();
        try
        {
            CudaDriver.Check(CudaDriver.cuMemcpyDtoD_v2(
                dst, srcDevice, (ulong)(count * Float4Bytes)));
            CudaDriver.Check(CudaDriver.cuCtxSynchronize());
        }
        finally
        {
            Unmap();
        }
    }

    public nint MapDevicePointer()
    {
        if (!IsReady)
            throw new InvalidOperationException("CUDA graphics resource is not registered.");

        nint resource = cudaResource;
        CudaDriver.Check(CudaDriver.cuGraphicsMapResources(1, &resource, 0));
        CudaDriver.Check(CudaDriver.cuGraphicsResourceGetMappedPointer(out var ptr, out _, cudaResource));
        return ptr;
    }

    public void Unmap()
    {
        if (!IsReady)
            return;

        nint resource = cudaResource;
        CudaDriver.Check(CudaDriver.cuGraphicsUnmapResources(1, &resource, 0));
    }

    void DisposeInterop()
    {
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
