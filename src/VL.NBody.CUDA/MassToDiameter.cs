using Stride.Graphics;

namespace VL.NBody.CUDA;

/// <summary>
/// Convert a GPU mass buffer to particle diameters for Fuse Size.
/// Treats each mass as volume and uses sphere diameter d = ∛(6V/π),
/// then multiplies by a single overall <paramref name="scale"/>.
/// </summary>
[ProcessNode]
public sealed class MassToDiameter : IDisposable
{
    /// <summary>d = ∛(6V/π) with V = mass (constant factor folded into cube-root).</summary>
    static readonly float VolumeToDiameterFactor = MathF.Cbrt(6f / MathF.PI);

    readonly StrideFloatBuffer diametersGpu = new();
    float[]? hostMasses;
    float[]? hostDiameters;

    GraphicsDevice? lastDevice;
    Stride.Graphics.Buffer? lastMassesBuffer;
    int lastCount = -1;
    float lastScale = float.NaN;
    bool ready;

    public void Update(
        out Stride.Graphics.Buffer? diametersBuffer,
        GraphicsDevice graphicsDevice,
        Stride.Graphics.Buffer? massesBuffer,
        int count,
        float scale = 1f)
    {
        diametersBuffer = null;

        if (graphicsDevice == null || massesBuffer == null || count <= 0)
        {
            ready = false;
            return;
        }

        var massesChanged = !ready
            || !ReferenceEquals(lastDevice, graphicsDevice)
            || !ReferenceEquals(lastMassesBuffer, massesBuffer)
            || lastCount != count;
        var scaleChanged = lastScale != scale;

        if (massesChanged || scaleChanged)
        {
            if (massesChanged)
            {
                EnsureHostArrays(count);
                if (!StrideBufferDownload.TryDownloadFloat(graphicsDevice, massesBuffer, count, hostMasses!))
                {
                    ready = false;
                    return;
                }
            }

            if (hostMasses == null || hostDiameters == null || hostMasses.Length < count)
            {
                ready = false;
                return;
            }

            WriteDiameters(count, scale);
            diametersGpu.Ensure(graphicsDevice, count);
            diametersGpu.Upload(graphicsDevice, hostDiameters, count);

            lastDevice = graphicsDevice;
            lastMassesBuffer = massesBuffer;
            lastCount = count;
            lastScale = scale;
            ready = true;
        }

        diametersBuffer = diametersGpu.StrideBuffer;
    }

    void WriteDiameters(int count, float scale)
    {
        var factor = scale * VolumeToDiameterFactor;
        for (var i = 0; i < count; i++)
        {
            var mass = hostMasses![i];
            // Treat mass as volume → sphere diameter, then apply overall draw scale.
            hostDiameters![i] = mass <= 0f ? 0f : factor * MathF.Cbrt(mass);
        }
    }

    void EnsureHostArrays(int count)
    {
        if (hostMasses == null || hostMasses.Length < count)
            hostMasses = new float[count];
        if (hostDiameters == null || hostDiameters.Length < count)
            hostDiameters = new float[count];
    }

    public void Dispose()
    {
        diametersGpu.Dispose();
        hostMasses = null;
        hostDiameters = null;
        lastDevice = null;
        lastMassesBuffer = null;
        ready = false;
    }
}
