namespace VL.NBody.CUDA;

/// <summary>Single N-body particle in normalized simulation units.</summary>
public record struct NBodyParticle(Vector3 Position, Vector3 Velocity, float Mass);
