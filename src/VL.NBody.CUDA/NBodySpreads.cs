namespace VL.NBody.CUDA;

/// <summary>Uniform random positions inside a sphere (same role as RandomSpread / GaussianSpread).</summary>
[ProcessNode]
public sealed class SphereSpread
{
    public Spread<Vector3> Update(
        int count,
        Vector3 center,
        float radius,
        int seed)
    {
        if (count <= 0 || radius <= 0f)
            return Spread.Create<Vector3>();

        var rng = new Random(seed);
        var builder = new SpreadBuilder<Vector3>(count);

        for (var i = 0; i < count; i++)
        {
            var u = (float)rng.NextDouble();
            var v = (float)rng.NextDouble();
            var w = (float)rng.NextDouble();

            var theta = 2f * MathF.PI * u;
            var phi = MathF.Acos(2f * v - 1f);
            var rad = radius * MathF.Pow(w, 1f / 3f);

            var x = rad * MathF.Sin(phi) * MathF.Cos(theta);
            var y = rad * MathF.Sin(phi) * MathF.Sin(theta);
            var z = rad * MathF.Cos(phi);
            builder.Add(center + new Vector3(x, y, z));
        }

        return builder.ToSpread();
    }
}

/// <summary>Uniform random positions inside a torus (donut) volume.</summary>
[ProcessNode]
public sealed class TorusSpread
{
    public Spread<Vector3> Update(
        int count,
        Vector3 center,
        float majorRadius,
        float minorRadius,
        int seed)
    {
        if (count <= 0 || majorRadius <= 0f || minorRadius <= 0f)
            return Spread.Create<Vector3>();

        var rng = new Random(seed);
        var builder = new SpreadBuilder<Vector3>(count);
        var twoPi = 2f * MathF.PI;

        for (var i = 0; i < count; i++)
        {
            var u = (float)rng.NextDouble() * twoPi;
            var v = (float)rng.NextDouble() * twoPi;
            var rho = minorRadius * MathF.Sqrt((float)rng.NextDouble());

            var cx = majorRadius + rho * MathF.Cos(v);
            var x = cx * MathF.Cos(u);
            var y = cx * MathF.Sin(u);
            var z = rho * MathF.Sin(v);
            builder.Add(center + new Vector3(x, y, z));
        }

        return builder.ToSpread();
    }
}
