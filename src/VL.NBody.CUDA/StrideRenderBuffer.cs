using Stride.Graphics;

namespace VL.NBody.CUDA;

/// <summary>Stride Vector3 buffer for Fuse — updated via immediate CommandList.SetData.</summary>
sealed class StrideRenderBuffer : IDisposable
{
    const int Float3Bytes = 12;

    Stride.Graphics.Buffer? strideBuffer;
    GraphicsDevice? device;
    int elementCount;

    public bool IsReady => strideBuffer != null;
    public bool OwnsBuffer => strideBuffer != null;

    public Stride.Graphics.Buffer? StrideBuffer => strideBuffer;

    /// <summary>Share an existing buffer for CPU fallback upload (interop path).</summary>
    public void Adopt(Stride.Graphics.Buffer buffer, GraphicsDevice graphicsDevice, int count)
    {
        strideBuffer = buffer;
        device = graphicsDevice;
        elementCount = count;
    }

    public void ReleaseBufferReference()
    {
        strideBuffer = null;
        elementCount = 0;
        device = null;
    }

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

        if (TryUploadViaCommandList(graphicsDevice, positions, count))
            return;

        try
        {
            StrideBufferUpload.UpdateSubresource(graphicsDevice, strideBuffer, positions, count, count * Float3Bytes);
        }
        catch
        {
            // Best-effort fallback when CommandList is not ready yet.
        }
    }

    bool TryUploadViaCommandList(GraphicsDevice graphicsDevice, Vector3[] positions, int count)
    {
        var commandList = StrideBufferUpload.GetImmediateCommandList(graphicsDevice);
        if (commandList == null || strideBuffer == null)
            return false;

        try
        {
            strideBuffer.SetData(commandList, new ReadOnlySpan<Vector3>(positions, 0, count), 0);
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
