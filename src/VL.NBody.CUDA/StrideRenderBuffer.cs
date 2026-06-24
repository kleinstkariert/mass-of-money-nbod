using System.Reflection;
using Stride.Graphics;

namespace VL.NBody.CUDA;

/// <summary>Stride Vector3 buffer for Fuse — updated via command list or D3D11 UpdateSubresource.</summary>
sealed class StrideRenderBuffer : IDisposable
{
    const int Float3Bytes = 12;

    Stride.Graphics.Buffer? strideBuffer;
    GraphicsDevice? device;
    int elementCount;

    public bool IsReady => strideBuffer != null;

    public Stride.Graphics.Buffer? StrideBuffer => strideBuffer;

    public bool Matches(GraphicsDevice graphicsDevice, int count)
        => IsReady
           && elementCount == count
           && ReferenceEquals(device, graphicsDevice);

    public void Ensure(GraphicsDevice graphicsDevice, int count)
    {
        if (Matches(graphicsDevice, count))
            return;

        DisposeBuffer();
        device = graphicsDevice;
        elementCount = count;

        strideBuffer = Stride.Graphics.Buffer.New(graphicsDevice, new Vector3[count],
            BufferFlags.StructuredBuffer | BufferFlags.ShaderResource,
            GraphicsResourceUsage.Default);
    }

    public void Upload(GraphicsDevice graphicsDevice, Vector3[] positions, int count)
    {
        if (strideBuffer == null || count <= 0 || count > positions.Length)
            return;

        device = graphicsDevice;
        var bytes = count * Float3Bytes;

        if (!TrySetDataViaCommandList(graphicsDevice, positions, bytes))
            StrideBufferUpload.UpdateSubresource(graphicsDevice, strideBuffer, positions, count, bytes);
    }

    bool TrySetDataViaCommandList(GraphicsDevice graphicsDevice, Vector3[] positions, int bytes)
    {
        var commandList = InvokeParameterless(graphicsDevice, "ImmediateContext")
                          ?? InvokeParameterless(graphicsDevice, "GetOrCreateImmediateContext");
        if (commandList == null || strideBuffer == null)
            return false;

        foreach (var method in strideBuffer.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            if (method.Name != "SetData" || !method.IsGenericMethodDefinition)
                continue;

            var parameters = method.GetParameters();
            if (parameters.Length < 2 || parameters[0].ParameterType != commandList.GetType())
                continue;

            try
            {
                var generic = method.MakeGenericMethod(typeof(Vector3));
                object?[] args = parameters.Length switch
                {
                    2 => [commandList, positions],
                    3 => [commandList, positions, 0],
                    _ => [commandList, positions, 0, bytes]
                };
                generic.Invoke(strideBuffer, args);
                return true;
            }
            catch
            {
                // try next overload
            }
        }

        return false;
    }

    static object? InvokeParameterless(object target, string methodName)
    {
        var method = target.GetType().GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
        return method?.Invoke(target, null);
    }

    void DisposeBuffer()
    {
        strideBuffer?.Dispose();
        strideBuffer = null;
        elementCount = 0;
        device = null;
    }

    public void Dispose() => DisposeBuffer();
}
