using System.Reflection;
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

    public Stride.Graphics.Buffer? StrideBuffer => strideBuffer;

    public void Ensure(GraphicsDevice graphicsDevice, int count)
    {
        if (strideBuffer != null && elementCount == count && ReferenceEquals(device, graphicsDevice))
            return;

        DisposeInterop();
        device = graphicsDevice;
        elementCount = count;

        var description = new BufferDescription(
            Float4Bytes * count,
            BufferFlags.ShaderResource | BufferFlags.UnorderedAccess,
            GraphicsResourceUsage.Dynamic,
            Float4Bytes);

        strideBuffer = Stride.Graphics.Buffer.New(graphicsDevice, description);
        var nativePtr = GetD3D11NativePointer(strideBuffer);
        CudaDriver.Check(CudaDriver.cuGraphicsD3D11RegisterResource(out cudaResource, nativePtr, 0));
    }

    public nint MapDevicePointer()
    {
        if (cudaResource == 0)
            throw new InvalidOperationException("CUDA graphics resource is not registered.");

        nint resource = cudaResource;
        CudaDriver.Check(CudaDriver.cuGraphicsMapResources(1, &resource, 0));
        CudaDriver.Check(CudaDriver.cuGraphicsResourceGetMappedPointer(out var ptr, out _, cudaResource));
        return ptr;
    }

    public void Unmap()
    {
        if (cudaResource == 0)
            return;

        nint resource = cudaResource;
        CudaDriver.Check(CudaDriver.cuGraphicsUnmapResources(1, &resource, 0));
    }

    static nint GetD3D11NativePointer(Stride.Graphics.Buffer buffer)
    {
        var native = GetNativeObject(buffer)
            ?? throw new NotSupportedException("Could not resolve native D3D11 buffer from Stride buffer.");

        return ExtractNativePointer(native);
    }

    static object? GetNativeObject(object resource)
    {
        var marshalType = Type.GetType("Stride.Graphics.GraphicsMarshal, Stride.Graphics");
        if (marshalType != null)
        {
            var method = marshalType.GetMethod(
                "GetNativeResource",
                BindingFlags.Public | BindingFlags.Static,
                binder: null,
                types: [typeof(GraphicsResource)],
                modifiers: null);
            if (method != null)
                return method.Invoke(null, [resource]);
        }

        for (var type = resource.GetType(); type != null; type = type.BaseType)
        {
            foreach (var name in new[] { "NativeDeviceBuffer", "NativeBuffer", "NativeDeviceResource", "NativeResource" })
            {
                var prop = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (prop == null)
                    continue;
                var value = prop.GetValue(resource);
                if (value != null)
                    return value;
            }

            foreach (var name in new[] { "nativeDeviceBuffer", "nativeBuffer", "nativeDeviceChild", "nativeResource" })
            {
                var field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
                if (field == null)
                    continue;
                var value = field.GetValue(resource);
                if (value != null)
                    return value;
            }
        }

        return null;
    }

    static nint ExtractNativePointer(object native)
    {
        if (native is nint ptr)
            return ptr;

        var type = native.GetType();
        var prop = type.GetProperty("NativePointer", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? type.GetProperty("Handle", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (prop != null)
            return (nint)prop.GetValue(native)!;

        var handleField = type.GetField("handle", BindingFlags.Instance | BindingFlags.NonPublic);
        if (handleField != null)
            return (nint)handleField.GetValue(native)!;

        throw new NotSupportedException($"Unsupported native buffer type: {type.FullName}");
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
