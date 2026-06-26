using System.Runtime.InteropServices;

namespace VL.NBody.CUDA;

/// <summary>GPU Barnes–Hut tree build + force dispatch (binary Karras LBVH).</summary>
sealed unsafe class BarnesHutSolver : IDisposable
{
    public const int MinBodies = 4096;
    public const float DefaultTheta = 0.5f;

    /// <summary>Grid lattices need CPU Morton sort with index tie-break.</summary>
    public static bool ForceCpuMortonSort { get; set; }

    const int BlockSize = 256;

    readonly nint module;
    nint reduceKernel;
    nint mortonKernel;
    nint mortonKernelDp;
    nint initIndicesKernel;
    nint buildLinksKernel;
    nint buildLinksKernelDp;
    nint finalizeBoundsKernel;
    nint aggregateKernel;
    nint padSortKernel;
    nint bitonicKernel;
    nint forceKernel;

    nint blockMin;
    nint blockMax;
    nint globalBoundsMin;
    nint globalBoundsMax;
    nint mortonCodes;
    nint sortedIndices;
    nint nodesDevice;

    int capacity;
    int nodeCapacity;
    int sortCapacity;
    int numBlocks;

    float4 hostBoundsMin;
    float4 hostBoundsMax;
    BhNode[] hostNodeScratch = [];
    uint[] hostMorton = [];
    int[] hostIndices = [];
    int[] sortOrderScratch = [];
    uint[] sortMortonScratch = [];
    int[] sortIndicesScratch = [];
    readonly GCHandle[] launchArgHandles = new GCHandle[16];
    readonly nint[] launchArgPtrs = new nint[16];
    readonly GCHandle[] launchIndHandles = new GCHandle[16];
    readonly nint[] launchParamArray = new nint[16];

    public BarnesHutSolver(nint cudaModule) => module = cudaModule;

    public void EnsureKernelsLoaded()
    {
        if (forceKernel != 0)
            return;

        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out reduceKernel, module, "bh_reduce_bounds"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out mortonKernel, module, "bh_morton_codes"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out mortonKernelDp, module, "bh_morton_codes_dp"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out initIndicesKernel, module, "bh_init_indices"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out buildLinksKernel, module, "bh_build_links"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out buildLinksKernelDp, module, "bh_build_links_dp"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out finalizeBoundsKernel, module, "bh_finalize_bounds"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out aggregateKernel, module, "bh_aggregate_nodes"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out padSortKernel, module, "bh_pad_sort"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out bitonicKernel, module, "bh_bitonic_step"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out forceKernel, module, "bh_calculate_forces"));
    }

    /// <summary>Pre-allocate GPU tree/sort buffers (call when enabling BH mid-simulation).</summary>
    public void EnsureCapacity(int bodyCount)
    {
        if (bodyCount <= capacity)
            return;

        FreeBuffers();
        capacity = bodyCount;
        nodeCapacity = bodyCount * 2;
        numBlocks = (bodyCount + BlockSize - 1) / BlockSize;

        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out blockMin, (ulong)(numBlocks * 16)));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out blockMax, (ulong)(numBlocks * 16)));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out globalBoundsMin, (ulong)16));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out globalBoundsMax, (ulong)16));
        sortCapacity = NextPow2(bodyCount);
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out mortonCodes, (ulong)(sortCapacity * sizeof(uint))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out sortedIndices, (ulong)(sortCapacity * sizeof(int))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out nodesDevice, (ulong)(nodeCapacity * sizeof(BhNode))));

        if (sortOrderScratch.Length < bodyCount)
            sortOrderScratch = new int[bodyCount];
        if (sortMortonScratch.Length < bodyCount)
            sortMortonScratch = new uint[bodyCount];
        if (sortIndicesScratch.Length < bodyCount)
            sortIndicesScratch = new int[bodyCount];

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
        var numNodes = bodyCount * 2;

        CudaDriver.Check(CudaDriver.cuMemsetD8_v2(accDevice, 0, (ulong)(bodyCount * 16)));

        Launch(reduceKernel, blocks, threads, 0, posDevice, bodyCount, blockMin, blockMax);
        Launch(finalizeBoundsKernel, 1, 1, 0, blockMin, blockMax, numBlocks, globalBoundsMin, globalBoundsMax);

        Launch(mortonKernelDp, blocks, threads, 0,
            posDevice, bodyCount, globalBoundsMin, globalBoundsMax, mortonCodes);
        Launch(initIndicesKernel, blocks, threads, 0, sortedIndices, bodyCount);

        SortMorton(bodyCount);

        Launch(buildLinksKernelDp, blocks, threads, 0,
            mortonCodes, sortedIndices, posDevice, nodesDevice, bodyCount,
            globalBoundsMin, globalBoundsMax);

        Launch(aggregateKernel, 1, 1, 0, nodesDevice, bodyCount);

        Launch(forceKernel, blocks, threads, 0,
            posDevice, accDevice, nodesDevice, bodyCount, numNodes, gravity, softening, theta);

        CudaDriver.Check(CudaDriver.cuCtxSynchronize());
    }

    void ReadGlobalBounds()
    {
        var min = new float4[1];
        var max = new float4[1];
        fixed (float4* pMin = min)
        fixed (float4* pMax = max)
        {
            CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2((nint)pMin, globalBoundsMin, 16));
            CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2((nint)pMax, globalBoundsMax, 16));
        }

        hostBoundsMin = min[0];
        hostBoundsMax = max[0];
    }

    static int NextPow2(int n)
    {
        var p = 1;
        while (p < n)
            p <<= 1;
        return p;
    }

    void SortMorton(int bodyCount)
    {
        if (ForceCpuMortonSort)
            SortMortonOnHost(bodyCount);
        else
            SortMortonOnGpuBitonic(bodyCount);
    }

    void SortMortonOnGpuBitonic(int bodyCount)
    {
        var sortN = NextPow2(bodyCount);
        var sortBlocks = (uint)((sortN + BlockSize - 1) / BlockSize);
        var threads = (uint)BlockSize;

        if (sortN > bodyCount)
            Launch(padSortKernel, sortBlocks, threads, 0, mortonCodes, sortedIndices, bodyCount, sortN);

        for (var k = 2; k <= sortN; k <<= 1)
        {
            for (var j = k >> 1; j > 0; j >>= 1)
                Launch(bitonicKernel, sortBlocks, threads, 0, mortonCodes, sortedIndices, sortN, k, j);
        }
    }

    void ValidateTreeOnHost(int bodyCount)
    {
        var nodeCount = bodyCount * 2;
        if (hostNodeScratch.Length < nodeCount)
            hostNodeScratch = new BhNode[nodeCount];
        fixed (BhNode* nodesPtr = hostNodeScratch)
        {
            CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2(
                (nint)nodesPtr, nodesDevice, (ulong)(nodeCount * sizeof(BhNode))));
        }

        ValidateTree(bodyCount);
    }

    /// <summary>
    /// CPU sort fallback for datasets with duplicate Morton keys (grid lattices).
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

        var order = sortOrderScratch;
        if (order.Length < bodyCount)
            order = sortOrderScratch = new int[bodyCount];

        for (var i = 0; i < bodyCount; i++)
            order[i] = i;

        Array.Sort(order, 0, bodyCount, Comparer<int>.Create((a, b) =>
        {
            var mc = hostMorton[a].CompareTo(hostMorton[b]);
            return mc != 0 ? mc : hostIndices[a].CompareTo(hostIndices[b]);
        }));

        for (var i = 0; i < bodyCount; i++)
        {
            var src = order[i];
            sortMortonScratch[i] = hostMorton[src];
            sortIndicesScratch[i] = hostIndices[src];
        }

        Array.Copy(sortMortonScratch, hostMorton, bodyCount);
        Array.Copy(sortIndicesScratch, hostIndices, bodyCount);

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
        var nodeCount = n * 2;
        if (hostNodeScratch.Length < nodeCount)
            hostNodeScratch = new BhNode[nodeCount];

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
        var nodeCount = n * 2;
        var root = hostNodeScratch[0];
        var expectedMass = 0f;
        var expectedCom = new Vector3(0, 0, 0);
        for (var i = n; i < nodeCount; i++)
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
        if (root.Mass > 0f
            && (MathF.Abs(root.Mass - expectedMass) > expectedMass * 0.01f || comErr > 1f))
            throw new InvalidOperationException(
                $"Barnes–Hut tree invalid: root mass={root.Mass:F3} expected={expectedMass:F3} comErr={comErr:F3}");

        var reachableLeaves = CountReachableLeaves(nodeCount);
        if (reachableLeaves != n)
            throw new InvalidOperationException(
                $"Barnes–Hut tree disconnected: reachable leaves={reachableLeaves} expected={n}");

        ValidateChildLinks(bodyCount);
    }

    int CountReachableLeaves(int nodeCount)
    {
        var visited = new bool[nodeCount];
        var stack = new Stack<int>();
        stack.Push(0);
        var leaves = 0;

        while (stack.Count > 0)
        {
            var idx = stack.Pop();
            if (idx < 0 || idx >= nodeCount || visited[idx])
                continue;
            visited[idx] = true;

            ref var node = ref hostNodeScratch[idx];
            if (node.Body >= 0)
            {
                leaves++;
                continue;
            }

            if (node.Left >= 0) stack.Push(node.Left);
            if (node.Right >= 0) stack.Push(node.Right);
        }

        return leaves;
    }

    static bool IsValidChild(int child, int n)
    {
        if (child < 0)
            return false;
        return child <= n - 2 || child >= n;
    }

    void ValidateChildLinks(int bodyCount)
    {
        var n = bodyCount;
        var nodeCount = n * 2;
        for (var i = 0; i < n - 1; i++)
        {
            ref var node = ref hostNodeScratch[i];
            if (!IsValidChild(node.Left, n) || !IsValidChild(node.Right, n))
                throw new InvalidOperationException(
                    $"Barnes–Hut invalid child link at internal {i}: left={node.Left} right={node.Right}");
        }
    }

    static float Extent(float cx, float cy, float cz, BhNode child)
    {
        var dx = child.Com0 - cx;
        var dy = child.Com1 - cy;
        var dz = child.Com2 - cz;
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz) + child.Size;
    }

    void Launch(nint kernel, uint gridX, uint blockX, uint sharedBytes, params object[] args)
    {
        var n = args.Length;
        try
        {
            for (var i = 0; i < n; i++)
            {
                launchArgHandles[i] = GCHandle.Alloc(args[i], GCHandleType.Pinned);
                launchArgPtrs[i] = launchArgHandles[i].AddrOfPinnedObject();
                launchIndHandles[i] = GCHandle.Alloc(launchArgPtrs[i], GCHandleType.Pinned);
                launchParamArray[i] = Marshal.ReadIntPtr(launchIndHandles[i].AddrOfPinnedObject());
            }

            fixed (nint* kernelParams = launchParamArray)
            {
                CudaDriver.Check(CudaDriver.cuLaunchKernel(
                    kernel, gridX, 1, 1, blockX, 1, 1, sharedBytes, 0, (nint)kernelParams, 0));
            }
        }
        finally
        {
            for (var i = 0; i < n; i++)
            {
                if (launchIndHandles[i].IsAllocated) launchIndHandles[i].Free();
                if (launchArgHandles[i].IsAllocated) launchArgHandles[i].Free();
            }
        }
    }

    void FreeBuffers()
    {
        if (blockMin != 0) CudaDriver.cuMemFree_v2(blockMin);
        if (blockMax != 0) CudaDriver.cuMemFree_v2(blockMax);
        if (globalBoundsMin != 0) CudaDriver.cuMemFree_v2(globalBoundsMin);
        if (globalBoundsMax != 0) CudaDriver.cuMemFree_v2(globalBoundsMax);
        if (mortonCodes != 0) CudaDriver.cuMemFree_v2(mortonCodes);
        if (sortedIndices != 0) CudaDriver.cuMemFree_v2(sortedIndices);
        if (nodesDevice != 0) CudaDriver.cuMemFree_v2(nodesDevice);
        blockMin = blockMax = globalBoundsMin = globalBoundsMax = mortonCodes = sortedIndices = nodesDevice = 0;
        capacity = nodeCapacity = sortCapacity = numBlocks = 0;
    }

    public void Dispose() => FreeBuffers();

    [StructLayout(LayoutKind.Sequential)]
    struct float4
    {
        public float x, y, z, w;
        public float4(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct BhNode
    {
        public float Com0, Com1, Com2;
        public float Mass;
        public float Center0, Center1, Center2;
        public float Size;
        public int Left, Right, Body;
    }
}
