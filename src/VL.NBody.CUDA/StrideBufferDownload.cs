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
            // Stride GetData copies destination.Length elements — use a tight array so we
            // never pull the full particle buffer when only the first N are needed.
            if (destination.Length == count)
            {
                buffer.GetData(commandList, destination);
            }
            else
            {
                var slice = new Vector3[count];
                buffer.GetData(commandList, slice);
                Array.Copy(slice, destination, count);
            }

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
            if (destination.Length == count)
            {
                buffer.GetData(commandList, destination);
            }
            else
            {
                var slice = new float[count];
                buffer.GetData(commandList, slice);
                Array.Copy(slice, destination, count);
            }

            commandList.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }
}
