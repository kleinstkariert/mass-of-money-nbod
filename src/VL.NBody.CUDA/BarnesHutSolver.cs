using System.Runtime.InteropServices;

namespace VL.NBody.CUDA;

/// <summary>GPU Barnes–Hut tree build + force dispatch (binary Karras LBVH).</summary>
sealed unsafe class BarnesHutSolver : IDisposable
{
    public const int MinBodies = 4096;
    public const float DefaultTheta = 1.0f;
    public const int WarpsPerForceBlock = 4;
    public const int ForceBlockSize = 256;
    public const int WarpForceBlockSize = 128;

    /// <summary>Grid lattices need CPU Morton sort with index tie-break.</summary>
    public static bool ForceCpuMortonSort { get; set; }

    const int BlockSize = 256;

    readonly nint module;
    nint reduceKernel;
    nint mortonKernelDp;
    nint initIndicesKernel;
    nint buildLinksKernelDp;
    nint finalizeBoundsKernel;
    nint aggregatePassKernel;
    nint aggregateKernel;
    nint padSortKernel;
    nint bitonicKernel;
    nint forceKernel;
    nint forceWarpKernel;

    nint blockMin;
    nint blockMax;
    nint globalBoundsMin;
    nint globalBoundsMax;
    nint mortonCodes;
    nint mortonSorted;
    nint sortedIndices;
    nint indicesSorted;
    nint cubTemp;
    nint nodesDevice;

    int capacity;
    int nodeCapacity;
    int sortCapacity;
    int numBlocks;
    ulong cubTempBytes;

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

    /// <summary>Rebuild Morton tree every N frames (1 = each frame). Higher = faster, less accurate.</summary>
    public int RebuildInterval { get; set; } = 4;

    int frameCounter;
    int builtForBodyCount;

    public static string SortBackend
    {
        get
        {
            if (!BhCubSort.IsAvailable)
                return BhCubSort.LoadError != null ? "gpu-bitonic (no CUB)" : "gpu-bitonic";
            return "cub-radix";
        }
    }

    public void EnsureKernelsLoaded()
    {
        if (forceKernel != 0)
            return;

        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out reduceKernel, module, "bh_reduce_bounds"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out mortonKernelDp, module, "bh_morton_codes_dp"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out initIndicesKernel, module, "bh_init_indices"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out buildLinksKernelDp, module, "bh_build_links_dp"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out finalizeBoundsKernel, module, "bh_finalize_bounds"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out aggregatePassKernel, module, "bh_aggregate_pass"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out aggregateKernel, module, "bh_aggregate_nodes"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out padSortKernel, module, "bh_pad_sort"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out bitonicKernel, module, "bh_bitonic_step"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out forceKernel, module, "bh_calculate_forces"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out forceWarpKernel, module, "bh_calculate_forces_warp"));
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
        sortCapacity = NextPow2(bodyCount);

        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out blockMin, (ulong)(numBlocks * 16)));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out blockMax, (ulong)(numBlocks * 16)));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out globalBoundsMin, (ulong)16));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out globalBoundsMax, (ulong)16));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out mortonCodes, (ulong)(sortCapacity * sizeof(uint))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out mortonSorted, (ulong)(sortCapacity * sizeof(uint))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out sortedIndices, (ulong)(sortCapacity * sizeof(int))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out indicesSorted, (ulong)(sortCapacity * sizeof(int))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out nodesDevice, (ulong)(nodeCapacity * BhNode.Stride)));

        if (BhCubSort.IsAvailable)
        {
            try
            {
                cubTempBytes = BhCubSort.QueryTempBytes(bodyCount, 0);
                if (cubTempBytes > 0)
                    CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out cubTemp, cubTempBytes));
            }
            catch
            {
                cubTempBytes = 0;
                cubTemp = 0;
            }
        }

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

        var rebuild = bodyCount != builtForBodyCount
                      || RebuildInterval <= 1
                      || frameCounter++ % RebuildInterval == 0;

        if (rebuild)
        {
            builtForBodyCount = bodyCount;
            Launch(reduceKernel, blocks, threads, 0, posDevice, bodyCount, blockMin, blockMax);
            Launch(finalizeBoundsKernel, 1, 1, 0, blockMin, blockMax, numBlocks, globalBoundsMin, globalBoundsMax);

            Launch(mortonKernelDp, blocks, threads, 0,
                posDevice, bodyCount, globalBoundsMin, globalBoundsMax, mortonCodes);
            Launch(initIndicesKernel, blocks, threads, 0, sortedIndices, bodyCount);

            SortMorton(bodyCount);

            Launch(buildLinksKernelDp, blocks, threads, 0,
                mortonSorted, indicesSorted, posDevice, nodesDevice, bodyCount,
                globalBoundsMin, globalBoundsMax);

            AggregateParallel(bodyCount, blocks, threads);
        }

        LaunchForces(bodyCount, blocks, threads, numNodes, posDevice, accDevice, gravity, softening, theta);
    }

    void LaunchForces(
        int bodyCount,
        uint blocks,
        uint threads,
        int numNodes,
        nint posDevice,
        nint accDevice,
        float gravity,
        float softening,
        float theta)
    {
        var useWarp = bodyCount >= MinBodies && forceWarpKernel != 0
            && string.Equals(Environment.GetEnvironmentVariable("NBODY_WARP_FORCE"), "1", StringComparison.Ordinal);

        if (useWarp)
        {
            var forceBlocks = (uint)((bodyCount + WarpsPerForceBlock - 1) / WarpsPerForceBlock);
            Launch(forceWarpKernel, forceBlocks, (uint)WarpForceBlockSize, 0,
                posDevice, accDevice, nodesDevice, bodyCount, numNodes, gravity, softening, theta);
        }
        else
        {
            Launch(forceKernel, blocks, threads, 0,
                posDevice, accDevice, nodesDevice, bodyCount, numNodes, gravity, softening, theta);
        }
    }

    static int AggregatePassCount(int bodyCount)
    {
        var numPasses = 0;
        for (var level = bodyCount; level > 1; level = (level + 1) >> 1)
            numPasses++;
        return numPasses;
    }

    void AggregateParallel(int bodyCount, uint blocks, uint threads)
    {
        if (bodyCount < 4096)
        {
            Launch(aggregateKernel, 1, 1, 0, nodesDevice, bodyCount);
            return;
        }

        var numPasses = AggregatePassCount(bodyCount);
        for (var pass = 0; pass < numPasses; pass++)
            Launch(aggregatePassKernel, blocks, threads, 0, nodesDevice, bodyCount);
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
        {
            SortMortonOnHost(bodyCount);
            return;
        }

        if (BhCubSort.IsAvailable && cubTemp != 0)
            SortMortonCub(bodyCount);
        else
            SortMortonOnGpuBitonic(bodyCount);
    }

    void SortMortonCub(int bodyCount)
    {
        try
        {
            BhCubSort.SortPairs(
                mortonCodes, mortonSorted,
                sortedIndices, indicesSorted,
                bodyCount, cubTemp, cubTempBytes);
        }
        catch
        {
            SortMortonOnGpuBitonic(bodyCount);
        }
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

        mortonSorted = mortonCodes;
        indicesSorted = sortedIndices;
    }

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

        mortonSorted = mortonCodes;
        indicesSorted = sortedIndices;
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
        if (mortonSorted != 0 && mortonSorted != mortonCodes) CudaDriver.cuMemFree_v2(mortonSorted);
        if (sortedIndices != 0) CudaDriver.cuMemFree_v2(sortedIndices);
        if (indicesSorted != 0 && indicesSorted != sortedIndices) CudaDriver.cuMemFree_v2(indicesSorted);
        if (cubTemp != 0) CudaDriver.cuMemFree_v2(cubTemp);
        if (nodesDevice != 0) CudaDriver.cuMemFree_v2(nodesDevice);
        blockMin = blockMax = globalBoundsMin = globalBoundsMax = 0;
        mortonCodes = mortonSorted = sortedIndices = indicesSorted = cubTemp = nodesDevice = 0;
        capacity = nodeCapacity = sortCapacity = numBlocks = 0;
        cubTempBytes = 0;
    }

    public void Dispose() => FreeBuffers();

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct BhNode
    {
        public const int Stride = 44;
    }
}
