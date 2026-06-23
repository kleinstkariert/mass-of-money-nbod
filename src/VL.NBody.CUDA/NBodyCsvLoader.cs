namespace VL.NBody.CUDA;

/// <summary>Load MoM CSV datasets into spreads for <see cref="NBodySimulation"/>.</summary>
[ProcessNode]
public sealed class NBodyCsvLoader
{
    Spread<Vector3> positions = Spread.Create<Vector3>();
    Spread<Vector3> velocities = Spread.Create<Vector3>();
    Spread<float> masses = Spread.Create<float>();
    string error = "";

    public void Update(
        out Spread<Vector3> bodyPositions,
        out Spread<Vector3> bodyVelocities,
        out Spread<float> bodyMasses,
        out string loadError,
        string filePath,
        bool reload)
    {
        if (reload && !string.IsNullOrWhiteSpace(filePath))
        {
            try
            {
                NBodyCsv.LoadFile(filePath, out positions, out velocities, out masses);
                error = "";
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
        }

        bodyPositions = positions;
        bodyVelocities = velocities;
        bodyMasses = masses;
        loadError = error;
    }
}
