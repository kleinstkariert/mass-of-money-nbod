using Stride.Graphics;

namespace VL.NBody.CUDA;

/// <summary>Stride Vector4 buffer (e.g. RGBA colors) — CommandList upload.</summary>
sealed class StrideVector4Buffer : IDisposable
{
    const int Float4Bytes = 16;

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

        strideBuffer = Stride.Graphics.Buffer.New(graphicsDevice, new Vector4[count],
            BufferFlags.StructuredBuffer | BufferFlags.ShaderResource,
            GraphicsResourceUsage.Default);
    }

    public void Upload(GraphicsDevice graphicsDevice, Vector4[] values, int count)
    {
        if (strideBuffer == null || count <= 0 || count > values.Length)
            return;

        device = graphicsDevice;

        if (TryUploadViaCommandList(graphicsDevice, values, count))
            return;

        // Vector4 fallback uses CommandList only; no UpdateSubresource overload yet.
    }

    bool TryUploadViaCommandList(GraphicsDevice graphicsDevice, Vector4[] values, int count)
    {
        var commandList = StrideBufferUpload.GetImmediateCommandList(graphicsDevice);
        if (commandList == null || strideBuffer == null)
            return false;

        try
        {
            strideBuffer.SetData(commandList, new ReadOnlySpan<Vector4>(values, 0, count), 0);
            return true;
        }
        catch
        {
            return false;
        }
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
