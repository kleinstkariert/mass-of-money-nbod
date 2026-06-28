namespace VL.NBody.CUDA;

/// <summary>Explicit physics backend — no automatic switching by body count.</summary>
public enum NBodyPhysicsMode
{
    AllPairs,
    BarnesHut,
    GridMonopole,
}
