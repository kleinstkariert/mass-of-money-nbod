namespace VL.NBody.CUDA;

/// <summary>Comoving expansion model (Group #1). 0 = None = current Newtonian behavior.</summary>
public enum ExpansionModel
{
    None = 0,
    Linear = 1,
    Exponential = 2
}

/// <summary>Scale factor a(t) and Hubble rate H(t) for comoving expansion.</summary>
static class Cosmology
{
    const float MinA = 1e-12f;

    public static float ScaleFactor(float t, float H0, ExpansionModel model)
    {
        if (model == ExpansionModel.None || H0 == 0f)
            return 1f;
        return model switch
        {
            ExpansionModel.Linear => Math.Max(MinA, 1f + H0 * t),
            ExpansionModel.Exponential => Math.Max(MinA, MathF.Exp(Math.Clamp(H0 * t, -70f, 70f))),
            _ => 1f
        };
    }

    public static float ExpansionRate(float t, float H0, ExpansionModel model)
    {
        if (model == ExpansionModel.None || H0 == 0f)
            return 0f;
        return model switch
        {
            ExpansionModel.Linear => H0 / ScaleFactor(t, H0, model),
            ExpansionModel.Exponential => H0,
            _ => 0f
        };
    }
}
