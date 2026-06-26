using System.Runtime.InteropServices;

namespace VL.NBody.CUDA;

/// <summary>GPU Barnes–Hut tree build + force dispatch (binary Karras LBVH).</summary>
sealed unsafe class BarnesHutSolver : IDisposable
{
    public const int MinBodies = 4096;
    public const float DefaultTheta = 0.5f;

    const int BlockSize = 256;

    readonly nint module;
    nint reduceKernel;
    nint mortonKernel;
    nint initIndicesKernel;
    nint buildLinksKernel;
    nint forceKernel;

    nint blockMin;
    nint blockMax;
    nint mortonCodes;
    nint sortedIndices;
    nint nodesDevice;

    int capacity;
    int nodeCapacity;
    int numBlocks;

    float4 hostBoundsMin;
    float4 hostBoundsMax;
    BhNode[] hostNodeScratch = [];
    uint[] hostMorton = [];
    int[] hostIndices = [];

    public BarnesHutSolver(nint cudaModule) => module = cudaModule;

    public void EnsureKernelsLoaded()
    {
        if (forceKernel != 0)
            return;

        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out reduceKernel, module, "bh_reduce_bounds"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out mortonKernel, module, "bh_morton_codes"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out initIndicesKernel, module, "bh_init_indices"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out buildLinksKernel, module, "bh_build_links"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out forceKernel, module, "bh_calculate_forces"));
    }

    public void EnsureCapacity(int bodyCount)
    {
        if (bodyCount <= capacity)
            return;

        FreeBuffers();
        capacity = bodyCount;
        nodeCapacity = bodyCount * 2 - 1;
        numBlocks = (bodyCount + BlockSize - 1) / BlockSize;

        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out blockMin, (ulong)(numBlocks * 16)));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out blockMax, (ulong)(numBlocks * 16)));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out mortonCodes, (ulong)(bodyCount * sizeof(uint))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out sortedIndices, (ulong)(bodyCount * sizeof(int))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out nodesDevice, (ulong)(nodeCapacity * sizeof(BhNode))));

        if (hostNodeScratch.Length < nodeCapacity)
            hostNodeScratch = new BhNode[nodeCapacity];
        if (hostMorton.Length < bodyCount)
            hostMorton = new uint[bodyCount];
        if (hostIndices.Length < bodyCount)
            hostIndices = new int[bodyCount];
    }

    public void CalculateForces(
        nint posDevice,
        nint accDevice,
        int bodyCount,
        float gravity,
        float softening,
        float theta)
    {
        EnsureKernelsLoaded();
        EnsureCapacity(bodyCount);

        var blocks = (uint)((bodyCount + BlockSize - 1) / BlockSize);
        var threads = (uint)BlockSize;
        var numNodes = bodyCount * 2 - 1;

        CudaDriver.Check(CudaDriver.cuMemsetD8_v2(accDevice, 0, (ulong)(bodyCount * 16)));

        Launch(reduceKernel, blocks, threads, 0, posDevice, bodyCount, blockMin, blockMax);
        MergeBoundsOnHost(bodyCount);

        Launch(mortonKernel, blocks, threads, 0,
            posDevice, bodyCount, hostBoundsMin, hostBoundsMax, mortonCodes);
        Launch(initIndicesKernel, blocks, threads, 0, sortedIndices, bodyCount);

        SortMortonOnHost(bodyCount);

        Launch(buildLinksKernel, blocks, threads, 0,
            mortonCodes, sortedIndices, posDevice, nodesDevice, bodyCount,
            hostBoundsMin, hostBoundsMax);

        AggregateInternalNodes(bodyCount);
        ValidateTree(bodyCount);

        Launch(forceKernel, blocks, threads, 0,
            posDevice, accDevice, nodesDevice, bodyCount, numNodes, gravity, softening, theta);
    }

    /// <summary>
    /// Sort morton keys on CPU with body-index tie-break.
    /// Grid datasets produce duplicate morton codes; Karras LCP breaks without unique keys.
    /// </summary>
    void SortMortonOnHost(int bodyCount)
    {
        fixed (uint* mortonPtr = hostMorton)
        fixed (int* indexPtr = hostIndices)
        {
            CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2(
                (nint)mortonPtr, mortonCodes, (ulong)(bodyCount * sizeof(uint))));
            CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2(
                (nint)indexPtr, sortedIndices, (ulong)(bodyCount * sizeof(int))));
        }

        var order = new int[bodyCount];
        for (var i = 0; i < bodyCount; i++)
            order[i] = i;

        Array.Sort(order, (a, b) =>
        {
            var mc = hostMorton[a].CompareTo(hostMorton[b]);
            return mc != 0 ? mc : hostIndices[a].CompareTo(hostIndices[b]);
        });

        var sortedMorton = new uint[bodyCount];
        var sortedBody = new int[bodyCount];
        for (var i = 0; i < bodyCount; i++)
        {
            var src = order[i];
            sortedMorton[i] = hostMorton[src];
            sortedBody[i] = hostIndices[src];
        }

        Array.Copy(sortedMorton, hostMorton, bodyCount);
        Array.Copy(sortedBody, hostIndices, bodyCount);

        fixed (uint* mortonPtr = hostMorton)
        fixed (int* indexPtr = hostIndices)
        {
            CudaDriver.Check(CudaDriver.cuMemcpyHtoD_v2(
                mortonCodes, (nint)mortonPtr, (ulong)(bodyCount * sizeof(uint))));
            CudaDriver.Check(CudaDriver.cuMemcpyHtoD_v2(
                sortedIndices, (nint)indexPtr, (ulong)(bodyCount * sizeof(int))));
        }
    }

    void MergeBoundsOnHost(int bodyCount)
    {
        var mins = new float4[numBlocks];
        var maxs = new float4[numBlocks];
        fixed (float4* pMin = mins)
        fixed (float4* pMax = maxs)
        {
            CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2((nint)pMin, blockMin, (ulong)(numBlocks * 16)));
            CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2((nint)pMax, blockMax, (ulong)(numBlocks * 16)));
        }

        var mn = new float4(float.MaxValue, float.MaxValue, float.MaxValue, 0f);
        var mx = new float4(float.MinValue, float.MinValue, float.MinValue, 0f);
        for (var b = 0; b < numBlocks; b++)
        {
            mn.x = Math.Min(mn.x, mins[b].x);
            mn.y = Math.Min(mn.y, mins[b].y);
            mn.z = Math.Min(mn.z, mins[b].z);
            mx.x = Math.Max(mx.x, maxs[b].x);
            mx.y = Math.Max(mx.y, maxs[b].y);
            mx.z = Math.Max(mx.z, maxs[b].z);
        }

        const float pad = 1e-3f;
        hostBoundsMin = new float4(mn.x - pad, mn.y - pad, mn.z - pad, 0f);
        hostBoundsMax = new float4(mx.x + pad, mx.y + pad, mx.z + pad, 0f);
    }

    void AggregateInternalNodes(int bodyCount)
    {
        var n = bodyCount;
        var nodeCount = n * 2 - 1;

        fixed (BhNode* nodesPtr = hostNodeScratch)
        {
            CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2(
                (nint)nodesPtr, nodesDevice, (ulong)(nodeCount * sizeof(BhNode))));

            for (var i = n - 2; i >= 0; i--)
            {
                ref var node = ref nodesPtr[i];
                var left = nodesPtr[node.Left];
                var right = nodesPtr[node.Right];
                var totalMass = left.Mass + right.Mass;
                if (totalMass <= 0f)
                    continue;

                node.Mass = totalMass;
                node.Com0 = (left.Com0 * left.Mass + right.Com0 * right.Mass) / totalMass;
                node.Com1 = (left.Com1 * left.Mass + right.Com1 * right.Mass) / totalMass;
                node.Com2 = (left.Com2 * left.Mass + right.Com2 * right.Mass) / totalMass;
                node.Size = Math.Max(
                    Math.Max(left.Size, right.Size) * 1.25f,
                    Math.Max(
                        Extent(node.Com0, node.Com1, node.Com2, left),
                        Extent(node.Com0, node.Com1, node.Com2, right)));
                node.Center0 = node.Com0;
                node.Center1 = node.Com1;
                node.Center2 = node.Com2;
                nodesPtr[i] = node;
            }

            CudaDriver.Check(CudaDriver.cuMemcpyHtoD_v2(
                nodesDevice, (nint)nodesPtr, (ulong)(nodeCount * sizeof(BhNode))));
        }
    }

    void ValidateTree(int bodyCount)
    {
        var n = bodyCount;
        var root = hostNodeScratch[0];
        var expectedMass = 0f;
        var expectedCom = new Vector3(0, 0, 0);
        for (var i = n - 1; i < n * 2 - 1; i++)
        {
            ref var leaf = ref hostNodeScratch[i];
            expectedMass += leaf.Mass;
            expectedCom += new Vector3(leaf.Com0, leaf.Com1, leaf.Com2) * leaf.Mass;
        }
        if (expectedMass <= 0f)
            return;
        expectedCom /= expectedMass;
        var rootCom = new Vector3(root.Com0, root.Com1, root.Com2);
        var comErr = (rootCom - expectedCom).Length();
        if (root.Mass <= 0f || MathF.Abs(root.Mass - expectedMass) > expectedMass * 0.01f || comErr > 1f)
            throw new InvalidOperationException(
                $"Barnes–Hut tree invalid: root mass={root.Mass:F3} expected={expectedMass:F3} comErr={comErr:F3}");
    }

    static float Extent(float cx, float cy, float cz, BhNode child)
    {
        var dx = child.Com0 - cx;
        var dy = child.Com1 - cy;
        var dz = child.Com2 - cz;
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz) + child.Size;
    }

    static void Launch(nint kernel, uint gridX, uint blockX, uint sharedBytes, params object[] args)
    {
        var argHandles = new GCHandle[args.Length];
        var argPtrs = new nint[args.Length];
        var indHandles = new GCHandle[args.Length];
        var paramArray = new nint[args.Length];

        try
        {
            for (var i = 0; i < args.Length; i++)
            {
                argHandles[i] = GCHandle.Alloc(args[i], GCHandleType.Pinned);
                argPtrs[i] = argHandles[i].AddrOfPinnedObject();
                indHandles[i] = GCHandle.Alloc(argPtrs[i], GCHandleType.Pinned);
                paramArray[i] = Marshal.ReadIntPtr(indHandles[i].AddrOfPinnedObject());
            }

            fixed (nint* kernelParams = paramArray)
            {
                CudaDriver.Check(CudaDriver.cuLaunchKernel(
                    kernel, gridX, 1, 1, blockX, 1, 1, sharedBytes, 0, (nint)kernelParams, 0));
            }
        }
        finally
        {
            foreach (var h in indHandles)
                if (h.IsAllocated) h.Free();
            foreach (var h in argHandles)
                if (h.IsAllocated) h.Free();
        }
    }

    void FreeBuffers()
    {
        if (blockMin != 0) CudaDriver.cuMemFree_v2(blockMin);
        if (blockMax != 0) CudaDriver.cuMemFree_v2(blockMax);
        if (mortonCodes != 0) CudaDriver.cuMemFree_v2(mortonCodes);
        if (sortedIndices != 0) CudaDriver.cuMemFree_v2(sortedIndices);
        if (nodesDevice != 0) CudaDriver.cuMemFree_v2(nodesDevice);
        blockMin = blockMax = mortonCodes = sortedIndices = nodesDevice = 0;
        capacity = nodeCapacity = numBlocks = 0;
    }

    public void Dispose() => FreeBuffers();

    [StructLayout(LayoutKind.Sequential)]
    struct float4
    {
        public float x, y, z, w;
        public float4(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BhNode
    {
        public float Com0, Com1, Com2;
        public float Mass;
        public float Center0, Center1, Center2;
        public float Size;
        public int Left, Right, Body;
    }
}
