using System.Reflection;
using Stride.Graphics;

namespace VL.NBody.CUDA;

/// <summary>Stride float buffer for GPU cluster density output (CUDA–D3D11 interop).</summary>
sealed unsafe class CudaInteropFloatBuffer : IDisposable
{
    const uint RegisterFlagsWriteDiscard = 2;
    const uint MapFlagsWriteDiscard = 2;
    const int FloatBytes = 4;

    Stride.Graphics.Buffer? strideBuffer;
    nint cudaResource;
    bool interopRegistered;
    bool isMapped;
    GraphicsDevice? device;
    int elementCount;

    public bool IsReady => strideBuffer != null;
    public bool UsesGpuInterop => interopRegistered;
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

        strideBuffer = Stride.Graphics.Buffer.New(graphicsDevice, new float[count],
            BufferFlags.StructuredBuffer | BufferFlags.ShaderResource,
            GraphicsResourceUsage.Default);

        RegisterInterop(graphicsDevice, ensureCudaContext);
    }

    void RegisterInterop(GraphicsDevice graphicsDevice, Action ensureCudaContext)
    {
        interopRegistered = false;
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
        }
        catch
        {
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
        Action ensureCudaContext)
    {
        if (!interopRegistered || strideBuffer == null || byteCount <= 0)
            return false;

        try
        {
            ensureCudaContext();
            StrideD3D11Flush.Flush(graphicsDevice);

            WithMappedPointer(mappedPtr =>
            {
                CudaDriver.Check(CudaDriver.cuMemcpyDtoD_v2(mappedPtr, srcDevice, (ulong)byteCount));
            });

            return true;
        }
        catch
        {
            return false;
        }
    }

    public void UploadCpu(GraphicsDevice graphicsDevice, float[] values, int count)
    {
        if (strideBuffer == null || count <= 0 || count > values.Length)
            return;

        device = graphicsDevice;

        if (TryUploadViaCommandList(graphicsDevice, values, count))
            return;

        try
        {
            StrideBufferUpload.UpdateSubresource(graphicsDevice, strideBuffer, values, count, count * FloatBytes);
        }
        catch
        {
            // Last resort: partial buffer init (readback may still work via debug spreads).
        }
    }

    bool TryUploadViaCommandList(GraphicsDevice graphicsDevice, float[] values, int count)
    {
        var commandList = GetImmediateCommandList(graphicsDevice);
        if (commandList == null || strideBuffer == null)
            return false;

        try
        {
            strideBuffer.SetData(commandList, new ReadOnlySpan<float>(values, 0, count), 0);
            return true;
        }
        catch
        {
            return false;
        }
    }

    static CommandList? GetImmediateCommandList(GraphicsDevice graphicsDevice)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        for (var type = graphicsDevice.GetType(); type != null; type = type.BaseType)
        {
            foreach (var name in new[] { "InternalMainCommandList", "internalMainCommandList" })
            {
                if (type.GetProperty(name, flags)?.GetValue(graphicsDevice) is CommandList fromProp)
                    return fromProp;
                if (type.GetField(name, flags)?.GetValue(graphicsDevice) is CommandList fromField)
                    return fromField;
            }
        }

        return null;
    }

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

            var required = (ulong)(elementCount * FloatBytes);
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
        strideBuffer?.Dispose();
        strideBuffer = null;
        elementCount = 0;
        device = null;
    }

    public void Dispose() => DisposeInterop();
}
