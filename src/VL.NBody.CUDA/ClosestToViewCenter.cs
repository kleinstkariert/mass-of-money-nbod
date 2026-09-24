using Stride.Graphics;

namespace VL.NBody.CUDA;

/// <summary>
/// Pick the particles closest to the camera that are still inside the view frustum.
/// Intended for the first <c>Candidate Count</c> entries in the positions buffer
/// (e.g. ~3400 billionaires). Returns original slice indices and 2D view positions
/// (normalized 0..1) for overlay graphics — not a GPU buffer.
/// </summary>
/// <remarks>
/// Wire <c>Camera Component → ViewProjectionMatrix</c>. Aspect ratio is already in
/// that matrix — no renderer resolution needed for 0..1 coords. Pass
/// <paramref name="outputSize"/> (width, height) only if you want pixel coordinates.
/// Only the first <paramref name="candidateCount"/> positions are read back from the GPU.
/// </remarks>
[ProcessNode]
public sealed class ClosestToViewCenter
{
    Vector3[]? hostPositions;
    Candidate[]? scratch;
    Spread<int> lastIds = Spread.Create<int>();
    Spread<Vector2> lastViewPositions = Spread.Create<Vector2>();

    public void Update(
        out Spread<int> ids,
        out Spread<Vector2> viewPositions,
        GraphicsDevice graphicsDevice,
        Stride.Graphics.Buffer? positionsBuffer,
        Matrix viewProjectionMatrix,
        int bodyCount,
        int candidateCount = 3400,
        int topCount = 10,
        bool requireInView = true,
        bool originTopLeft = true,
        Vector2 outputSize = default,
        bool enabled = true)
    {
        if (!enabled)
        {
            ids = lastIds;
            viewPositions = lastViewPositions;
            return;
        }

        ids = Spread.Create<int>();
        viewPositions = Spread.Create<Vector2>();

        if (graphicsDevice == null || positionsBuffer == null || bodyCount <= 0 || topCount <= 0)
        {
            lastIds = ids;
            lastViewPositions = viewPositions;
            return;
        }

        var count = Math.Min(Math.Max(candidateCount, 0), bodyCount);
        if (count <= 0)
        {
            lastIds = ids;
            lastViewPositions = viewPositions;
            return;
        }

        EnsureHost(count);
        if (!StrideBufferDownload.TryDownloadVector3(graphicsDevice, positionsBuffer, count, hostPositions!))
        {
            ids = lastIds;
            viewPositions = lastViewPositions;
            return;
        }

        var valid = CollectCandidates(count, viewProjectionMatrix, requireInView, originTopLeft, outputSize);
        if (valid <= 0)
        {
            lastIds = ids;
            lastViewPositions = viewPositions;
            return;
        }

        var take = Math.Min(topCount, valid);
        // Partial sort: only order the nearest `take` (avoids full sort of all in-view).
        Array.Sort(scratch!, 0, valid, CandidateComparer.Instance);

        var idBuilder = new SpreadBuilder<int>(take);
        var viewBuilder = new SpreadBuilder<Vector2>(take);
        for (var i = 0; i < take; i++)
        {
            ref readonly var c = ref scratch![i];
            idBuilder.Add(c.Id);
            viewBuilder.Add(c.ViewPosition);
        }

        ids = idBuilder.ToSpread();
        viewPositions = viewBuilder.ToSpread();
        lastIds = ids;
        lastViewPositions = viewPositions;
    }

    int CollectCandidates(
        int count,
        Matrix viewProjection,
        bool requireInView,
        bool originTopLeft,
        Vector2 outputSize)
    {
        var toPixels = outputSize.X > 0f && outputSize.Y > 0f;
        var valid = 0;

        for (var i = 0; i < count; i++)
        {
            var world = hostPositions![i];
            var clip = Vector4.Transform(new Vector4(world, 1f), viewProjection);

            // After View*Projection, W > 0 means in front of the near plane.
            // Smaller W ≈ closer to the camera (view-space depth).
            if (clip.W <= 1e-6f)
                continue;

            var invW = 1f / clip.W;
            var ndcX = clip.X * invW;
            var ndcY = clip.Y * invW;
            var ndcZ = clip.Z * invW;

            // Stride / D3D NDC: xy in [-1,1], z in [0,1].
            if (requireInView
                && (ndcX < -1f || ndcX > 1f || ndcY < -1f || ndcY > 1f || ndcZ < 0f || ndcZ > 1f))
            {
                continue;
            }

            // 0..1 within the view. Aspect is already baked into the projection matrix.
            var u = ndcX * 0.5f + 0.5f;
            var v = originTopLeft
                ? 0.5f - ndcY * 0.5f
                : ndcY * 0.5f + 0.5f;

            var view = toPixels
                ? new Vector2(u * outputSize.X, v * outputSize.Y)
                : new Vector2(u, v);

            scratch![valid++] = new Candidate(
                i,
                view,
                clip.W,
                ndcX * ndcX + ndcY * ndcY);
        }

        return valid;
    }

    void EnsureHost(int count)
    {
        // Exact size so GetData never pulls more than Candidate Count from a large buffer.
        if (hostPositions == null || hostPositions.Length != count)
            hostPositions = new Vector3[count];
        if (scratch == null || scratch.Length < count)
            scratch = new Candidate[count];
    }

    readonly struct Candidate
    {
        public readonly int Id;
        public readonly Vector2 ViewPosition;
        public readonly float CameraDepth;
        public readonly float ScreenDistSq;

        public Candidate(int id, Vector2 viewPosition, float cameraDepth, float screenDistSq)
        {
            Id = id;
            ViewPosition = viewPosition;
            CameraDepth = cameraDepth;
            ScreenDistSq = screenDistSq;
        }
    }

    sealed class CandidateComparer : IComparer<Candidate>
    {
        public static readonly CandidateComparer Instance = new();

        public int Compare(Candidate a, Candidate b)
        {
            var byDepth = a.CameraDepth.CompareTo(b.CameraDepth);
            return byDepth != 0 ? byDepth : a.ScreenDistSq.CompareTo(b.ScreenDistSq);
        }
    }
}
