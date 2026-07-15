using System.Globalization;

namespace VL.NBody.CUDA;

/// <summary>Parsed CSV body data (host arrays).</summary>
public sealed class NBodyCsvDataset
{
    public required Vector3[] Positions { get; init; }
    public required Vector3[] Velocities { get; init; }
    public required float[] Masses { get; init; }
    public required Vector4[] Colors { get; init; }

    public int Count => Positions.Length;
}

/// <summary>Parse MoM / Schaufler CSV datasets into host arrays and spreads.</summary>
public static class NBodyCsv
{
    /// <summary>
    /// Load bodies from a CSV file.
    /// Required: x, y, z, mass (or Mass). Optional: vx/vy/vz or xv/yv/zv, hue (color).
    /// </summary>
    public static void LoadFile(
        string path,
        out Spread<Vector3> positions,
        out Spread<Vector3> velocities,
        out Spread<float> masses)
    {
        var dataset = LoadDataset(path);
        positions = HostToSpread(dataset.Positions);
        velocities = HostToSpread(dataset.Velocities);
        masses = HostToSpread(dataset.Masses);
    }

    public static NBodyCsvDataset LoadDataset(string path)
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
        var colM = IndexOf(headers, "mass", "Mass");
        var colVx = IndexOf(headers, "vx", "xv");
        var colVy = IndexOf(headers, "vy", "yv");
        var colVz = IndexOf(headers, "vz", "zv");
        var colHue = IndexOf(headers, "hue");

        if (colX < 0 || colY < 0 || colZ < 0 || colM < 0)
            throw new InvalidDataException("CSV must contain x, y, z, and mass (or Mass) columns.");

        var pos = new List<Vector3>(lines.Length - 1);
        var vel = new List<Vector3>(lines.Length - 1);
        var mass = new List<float>(lines.Length - 1);
        var colors = new List<Vector4>(lines.Length - 1);

        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            var cells = SplitCsvLine(line);
            if (cells.Length <= Math.Max(colM, Math.Max(colZ, colY)))
                continue;

            var m = Sanitize(ParseFloat(cells[colM]));
            if (m <= 0f)
                continue;

            pos.Add(new Vector3(
                Sanitize(ParseFloat(cells[colX])),
                Sanitize(ParseFloat(cells[colY])),
                Sanitize(ParseFloat(cells[colZ]))));

            vel.Add(new Vector3(
                colVx >= 0 && colVx < cells.Length ? Sanitize(ParseFloat(cells[colVx])) : 0f,
                colVy >= 0 && colVy < cells.Length ? Sanitize(ParseFloat(cells[colVy])) : 0f,
                colVz >= 0 && colVz < cells.Length ? Sanitize(ParseFloat(cells[colVz])) : 0f));

            mass.Add(m);

            var hue = colHue >= 0 && colHue < cells.Length ? Sanitize(ParseFloat(cells[colHue])) : 0f;
            colors.Add(HueToRgba(hue));
        }

        if (pos.Count == 0)
            throw new InvalidDataException("No valid body rows found in CSV.");

        return new NBodyCsvDataset
        {
            Positions = pos.ToArray(),
            Velocities = vel.ToArray(),
            Masses = mass.ToArray(),
            Colors = colors.ToArray()
        };
    }

    internal static Vector4 HueToRgba(float hue)
    {
        hue = hue - MathF.Floor(hue);
        if (hue < 0f)
            hue += 1f;

        var h = hue * 6f;
        var i = (int)h;
        var f = h - i;

        return (i % 6) switch
        {
            0 => new Vector4(1f, f, 0f, 1f),
            1 => new Vector4(1f - f, 1f, 0f, 1f),
            2 => new Vector4(0f, 1f, f, 1f),
            3 => new Vector4(0f, 1f - f, 1f, 1f),
            4 => new Vector4(f, 0f, 1f, 1f),
            _ => new Vector4(1f, 0f, 1f - f, 1f)
        };
    }

    static Spread<T> HostToSpread<T>(T[] values)
    {
        var builder = new SpreadBuilder<T>(values.Length);
        foreach (var v in values)
            builder.Add(v);
        return builder.ToSpread();
    }

    static int IndexOf(string[] headers, params string[] names)
    {
        foreach (var name in names)
        {
            for (var i = 0; i < headers.Length; i++)
            {
                if (string.Equals(headers[i].Trim(), name, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
        }
        return -1;
    }

    static string[] SplitCsvLine(string line)
        => line.Split(',', StringSplitOptions.TrimEntries);

    static float ParseFloat(string text)
        => float.Parse(text, CultureInfo.InvariantCulture);

    static float Sanitize(float value)
        => float.IsFinite(value) ? value : 0f;
}
