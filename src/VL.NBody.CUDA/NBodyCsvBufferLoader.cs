using Stride.Graphics;

namespace VL.NBody.CUDA;

/// <summary>
/// Load Schaufler CSV into GPU structured buffers (positions, velocities, colors, masses).
/// Wire buffer outputs into simulation nodes and Fuse rendering.
/// </summary>
[ProcessNode]
public sealed class NBodyCsvBufferLoader : IDisposable
{
    readonly StrideRenderBuffer positionsGpu = new();
    readonly StrideRenderBuffer velocitiesGpu = new();
    readonly StrideVector4Buffer colorsGpu = new();
    readonly StrideFloatBuffer massesGpu = new();

    NBodyCsvDataset? dataset;
    string loadError = "";
    int bodyCount;

    public void Update(
        out Stride.Graphics.Buffer? positionsBuffer,
        out Stride.Graphics.Buffer? velocitiesBuffer,
        out Stride.Graphics.Buffer? colorsBuffer,
        out Stride.Graphics.Buffer? massesBuffer,
        out int count,
        out string error,
        GraphicsDevice graphicsDevice,
        string filePath,
        bool reload)
    {
        if (reload && !string.IsNullOrWhiteSpace(filePath))
        {
            if (graphicsDevice == null)
            {
                loadError = "Graphics Device not connected.";
            }
            else
            {
                try
                {
                    dataset = NBodyCsv.LoadDataset(filePath);
                    bodyCount = dataset.Count;

                    positionsGpu.Ensure(graphicsDevice, bodyCount);
                    velocitiesGpu.Ensure(graphicsDevice, bodyCount);
                    colorsGpu.Ensure(graphicsDevice, bodyCount);
                    massesGpu.Ensure(graphicsDevice, bodyCount);

                    positionsGpu.Upload(graphicsDevice, dataset.Positions, bodyCount);
                    velocitiesGpu.Upload(graphicsDevice, dataset.Velocities, bodyCount);
                    colorsGpu.Upload(graphicsDevice, dataset.Colors, bodyCount);
                    massesGpu.Upload(graphicsDevice, dataset.Masses, bodyCount);

                    loadError = "";
                }
                catch (Exception ex)
                {
                    loadError = ex.Message;
                }
            }
        }

        positionsBuffer = positionsGpu.StrideBuffer;
        velocitiesBuffer = velocitiesGpu.StrideBuffer;
        colorsBuffer = colorsGpu.StrideBuffer;
        massesBuffer = massesGpu.StrideBuffer;
        count = bodyCount;
        error = loadError;
    }

    public void Dispose()
    {
        positionsGpu.Dispose();
        velocitiesGpu.Dispose();
        colorsGpu.Dispose();
        massesGpu.Dispose();
    }
}
