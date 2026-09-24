using Stride.Graphics;

namespace VL.NBody.CUDA;

/// <summary>
/// Pick in-view particles that are both near the camera and near the screen center.
/// Intended for the first <c>Candidate Count</c> buffer entries (e.g. ~3400 billionaires).
/// Returns Ids and 2D view positions (0..1) for overlays — not a GPU buffer.
/// </summary>
/// <remarks>
/// Wire <c>Camera Component → ViewProjectionMatrix</c>. Score is a blend of normalized
/// camera depth and NDC distance to screen center (<paramref name="centerWeight"/> =
/// 0.5 averages both). Only the first <paramref name="candidateCount"/> positions are
/// read back. Raise <paramref name="updateEvery"/> to skip frames and cut cost.
/// </remarks>
[ProcessNode]
public sealed class ClosestToViewCenter
{
    /// <summary>Max NDC radius inside the view frustum (corner of the screen).</summary>
    const float MaxScreenDistInView = 1.41421356f; // √2

    Vector3[]? hostPositions;
    Candidate[]? scratch;
    Spread<int> lastIds = Spread.Create<int>();
    Spread<Vector2> lastViewPositions = Spread.Create<Vector2>();
    int frameCounter;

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
        float centerWeight = 0.5f,
        int updateEvery = 2,
        bool enabled = true)
    {
        if (!enabled)
        {
            ids = lastIds;
            viewPositions = lastViewPositions;
            return;
        }

        var every = Math.Max(1, updateEvery);
        frameCounter++;
        if (frameCounter % every != 0 && lastIds.Count > 0)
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

        ScoreCandidates(valid, Math.Clamp(centerWeight, 0f, 1f));

        var take = Math.Min(topCount, valid);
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

            if (clip.W <= 1e-6f)
                continue;

            var invW = 1f / clip.W;
            var ndcX = clip.X * invW;
            var ndcY = clip.Y * invW;
            var ndcZ = clip.Z * invW;

            if (requireInView
                && (ndcX < -1f || ndcX > 1f || ndcY < -1f || ndcY > 1f || ndcZ < 0f || ndcZ > 1f))
            {
                continue;
            }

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
                MathF.Sqrt(ndcX * ndcX + ndcY * ndcY),
                score: 0f);
        }

        return valid;
    }

    void ScoreCandidates(int valid, float centerWeight)
    {
        var minDepth = float.MaxValue;
        var maxDepth = float.MinValue;
        for (var i = 0; i < valid; i++)
        {
            var d = scratch![i].CameraDepth;
            if (d < minDepth) minDepth = d;
            if (d > maxDepth) maxDepth = d;
        }

        var depthRange = MathF.Max(maxDepth - minDepth, 1e-6f);
        var depthWeight = 1f - centerWeight;

        for (var i = 0; i < valid; i++)
        {
            ref var c = ref scratch![i];
            var normDepth = (c.CameraDepth - minDepth) / depthRange;
            var normScreen = MathF.Min(c.ScreenDist / MaxScreenDistInView, 1f);
            c = new Candidate(
                c.Id,
                c.ViewPosition,
                c.CameraDepth,
                c.ScreenDist,
                depthWeight * normDepth + centerWeight * normScreen);
        }
    }

    void EnsureHost(int count)
    {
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
        public readonly float ScreenDist;
        public readonly float Score;

        public Candidate(int id, Vector2 viewPosition, float cameraDepth, float screenDist, float score)
        {
            Id = id;
            ViewPosition = viewPosition;
            CameraDepth = cameraDepth;
            ScreenDist = screenDist;
            Score = score;
        }
    }

    sealed class CandidateComparer : IComparer<Candidate>
    {
        public static readonly CandidateComparer Instance = new();

        public int Compare(Candidate a, Candidate b) => a.Score.CompareTo(b.Score);
    }
}
