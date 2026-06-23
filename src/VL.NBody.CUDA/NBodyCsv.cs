using System.Globalization;

namespace VL.NBody.CUDA;

/// <summary>Parse MoM / Schaufler CSV datasets into GPU-ready spreads.</summary>
public static class NBodyCsv
{
    /// <summary>
    /// Load bodies from a CSV file (see docs/dataset-schema.md).
    /// Required columns: x, y, z, mass. Optional: vx, vy, vz.
    /// </summary>
    public static void LoadFile(
        string path,
        out Spread<Vector3> positions,
        out Spread<Vector3> velocities,
        out Spread<float> masses)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("CSV path is empty.");

        if (!File.Exists(path))
            throw new FileNotFoundException("CSV not found.", path);

        var lines = File.ReadAllLines(path);
        if (lines.Length < 2)
            throw new InvalidDataException("CSV needs a header row and at least one data row.");

        var headers = SplitCsvLine(lines[0]);
        var colX = IndexOf(headers, "x");
        var colY = IndexOf(headers, "y");
        var colZ = IndexOf(headers, "z");
        var colM = IndexOf(headers, "mass");
        var colVx = IndexOf(headers, "vx");
        var colVy = IndexOf(headers, "vy");
        var colVz = IndexOf(headers, "vz");

        if (colX < 0 || colY < 0 || colZ < 0 || colM < 0)
            throw new InvalidDataException("CSV must contain x, y, z, mass columns.");

        var pos = new SpreadBuilder<Vector3>(lines.Length - 1);
        var vel = new SpreadBuilder<Vector3>(lines.Length - 1);
        var mass = new SpreadBuilder<float>(lines.Length - 1);

        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            var cells = SplitCsvLine(line);
            if (cells.Length <= Math.Max(colM, Math.Max(colZ, colY)))
                continue;

            var m = ParseFloat(cells[colM]);
            if (m <= 0f)
                continue;

            pos.Add(new Vector3(
                ParseFloat(cells[colX]),
                ParseFloat(cells[colY]),
                ParseFloat(cells[colZ])));

            vel.Add(new Vector3(
                colVx >= 0 && colVx < cells.Length ? ParseFloat(cells[colVx]) : 0f,
                colVy >= 0 && colVy < cells.Length ? ParseFloat(cells[colVy]) : 0f,
                colVz >= 0 && colVz < cells.Length ? ParseFloat(cells[colVz]) : 0f));

            mass.Add(m);
        }

        if (pos.Count == 0)
            throw new InvalidDataException("No valid body rows found in CSV.");

        positions = pos.ToSpread();
        velocities = vel.ToSpread();
        masses = mass.ToSpread();
    }

    static int IndexOf(string[] headers, string name)
    {
        for (var i = 0; i < headers.Length; i++)
        {
            if (string.Equals(headers[i].Trim(), name, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    static string[] SplitCsvLine(string line)
        => line.Split(',', StringSplitOptions.TrimEntries);

    static float ParseFloat(string text)
        => float.Parse(text, CultureInfo.InvariantCulture);
}
