using Stride.Graphics;

namespace VL.NBody.CUDA;

/// <summary>Download structured Stride GPU buffers to host (one-shot, e.g. on Load Bodies).</summary>
static class StrideBufferDownload
{
    public static bool TryDownloadVector3(GraphicsDevice device, Stride.Graphics.Buffer buffer, int count, Vector3[] destination)
    {
        if (count <= 0 || count > destination.Length)
            return false;

        var commandList = StrideBufferUpload.GetImmediateCommandList(device);
        if (commandList == null)
            return false;

        try
        {
            buffer.GetData(commandList, destination);
            commandList.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryDownloadFloat(GraphicsDevice device, Stride.Graphics.Buffer buffer, int count, float[] destination)
    {
        if (count <= 0 || count > destination.Length)
            return false;

        var commandList = StrideBufferUpload.GetImmediateCommandList(device);
        if (commandList == null)
            return false;

        try
        {
            buffer.GetData(commandList, destination);
            commandList.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }
}
