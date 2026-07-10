using Stride.Graphics;

namespace VL.NBody.CUDA;

/// <summary>Stride float buffer — CommandList.SetData upload (no CUDA interop).</summary>
sealed class StrideFloatBuffer : IDisposable
{
    const int FloatBytes = 4;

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

        strideBuffer = Stride.Graphics.Buffer.New(graphicsDevice, new float[count],
            BufferFlags.StructuredBuffer | BufferFlags.ShaderResource,
            GraphicsResourceUsage.Default);
    }

    public void Upload(GraphicsDevice graphicsDevice, float[] values, int count)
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
            // Best-effort fallback when CommandList is not ready yet.
        }
    }

    bool TryUploadViaCommandList(GraphicsDevice graphicsDevice, float[] values, int count)
    {
        var commandList = StrideBufferUpload.GetImmediateCommandList(graphicsDevice);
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

    void DisposeBuffer()
    {
        strideBuffer?.Dispose();
        strideBuffer = null;
        elementCount = 0;
        device = null;
    }

    public void Dispose() => DisposeBuffer();
}
