using System.Runtime.InteropServices;

namespace VL.NBody.CUDA;

/// <summary>Uniform-grid monopole field (FMM-lite). Separate physics node — not auto-selected.</summary>
sealed unsafe class GridFieldSolver : IDisposable
{
    public const int DefaultGridRes = 12;

    public const int MaxCellParticles = 64;

    const int BlockSize = 256;

    readonly nint module;
    nint reduceKernel;
    nint finalizeBoundsKernel;
    nint padBoundsKernel;
    nint clearKernel;
    nint accumulateKernel;
    nint forceKernel;
    nint clearClusterCountKernel;
    nint extractClustersKernel;
    nint clearClusterCellsKernel;
    nint accumulateClusterCellsKernel;

    nint blockMin;
    nint blockMax;
    nint globalBoundsMin;
    nint globalBoundsMax;
    nint cellMass;
    nint cellMomX;
    nint cellMomY;
    nint cellMomZ;
    nint cellCount;
    nint cellParticleIds;
    nint particleCell;
    nint clusterCentersDevice;
    nint clusterDensityDevice;
    nint clusterCountDevice;
    nint occupiedCellsDevice;
    nint maxCellCountDevice;
    nint clusterCellMass;
    nint clusterCellMomX;
    nint clusterCellMomY;
    nint clusterCellMomZ;
    nint clusterCellCount;

    int capacity;
    int allocatedNCells;
    int allocatedClusterNCells;
    int gridRes;
    int nCells;
    int clusterGridRes;
    int clusterNCells;
    int numBlocks;
    int lastClusterCount;
    int lastOccupiedCells;
    int lastMaxCellCount;

    public int LastClusterCount => lastClusterCount;
    public int LastOccupiedCells => lastOccupiedCells;
    public int LastMaxCellCount => lastMaxCellCount;
    public int MaxClusters => clusterNCells > 0 ? clusterNCells : nCells;
    public int ClusterGridResolution => clusterGridRes > 0 ? clusterGridRes : gridRes;

    readonly GCHandle[] launchArgHandles = new GCHandle[16];
    readonly nint[] launchArgPtrs = new nint[16];
    readonly GCHandle[] launchIndHandles = new GCHandle[16];
    readonly nint[] launchParamArray = new nint[16];

    public int GridResolution => gridRes;

    public GridFieldSolver(nint cudaModule, int gridResolution = DefaultGridRes)
    {
        module = cudaModule;
        SetGridResolution(gridResolution);
    }

    public void SetGridResolution(int gridResolution)
    {
        var res = Math.Clamp(gridResolution, 4, 32);
        if (res == gridRes && nCells > 0)
            return;

        FreeBuffers();
        gridRes = res;
        nCells = gridRes * gridRes * gridRes;
    }

    public void EnsureKernelsLoaded()
    {
        if (forceKernel != 0)
            return;

        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out reduceKernel, module, "bh_reduce_bounds"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out finalizeBoundsKernel, module, "bh_finalize_bounds"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out padBoundsKernel, module, "grid_pad_bounds"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out clearKernel, module, "grid_clear_cells"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out accumulateKernel, module, "grid_accumulate_cells"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out forceKernel, module, "grid_cell_forces"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out clearClusterCountKernel, module, "grid_clear_cluster_count"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out extractClustersKernel, module, "grid_extract_clusters"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out clearClusterCellsKernel, module, "grid_clear_cluster_cells"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out accumulateClusterCellsKernel, module, "grid_accumulate_cluster_cells"));
    }

    public void EnsureCapacity(int bodyCount)
    {
        if (bodyCount <= capacity && nCells == allocatedNCells)
            return;

        FreeBuffers();
        capacity = bodyCount;
        allocatedNCells = nCells;
        numBlocks = (bodyCount + BlockSize - 1) / BlockSize;

        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out blockMin, (ulong)(numBlocks * 16)));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out blockMax, (ulong)(numBlocks * 16)));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out globalBoundsMin, (ulong)16));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out globalBoundsMax, (ulong)16));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out cellMass, (ulong)(nCells * sizeof(float))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out cellMomX, (ulong)(nCells * sizeof(float))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out cellMomY, (ulong)(nCells * sizeof(float))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out cellMomZ, (ulong)(nCells * sizeof(float))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out cellCount, (ulong)(nCells * sizeof(uint))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out cellParticleIds, (ulong)(nCells * MaxCellParticles * sizeof(int))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out particleCell, (ulong)(bodyCount * sizeof(uint))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out clusterCountDevice, (ulong)sizeof(uint)));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out occupiedCellsDevice, (ulong)sizeof(uint)));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out maxCellCountDevice, (ulong)sizeof(uint)));
    }

    void EnsureClusterOutputBuffers(int resolution)
    {
        var res = Math.Clamp(resolution, 4, 32);
        var cells = res * res * res;
        if (cells == clusterNCells && clusterCentersDevice != 0)
        {
            clusterGridRes = res;
            return;
        }

        if (clusterCentersDevice != 0) CudaDriver.cuMemFree_v2(clusterCentersDevice);
        if (clusterDensityDevice != 0) CudaDriver.cuMemFree_v2(clusterDensityDevice);
        clusterGridRes = res;
        clusterNCells = cells;
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out clusterCentersDevice, (ulong)(cells * 3 * sizeof(float))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out clusterDensityDevice, (ulong)(cells * sizeof(float))));
    }

    void EnsureFineClusterCellBuffers(int resolution)
    {
        var res = Math.Clamp(resolution, 4, 32);
        var cells = res * res * res;
        if (cells == allocatedClusterNCells && clusterCellMass != 0)
            return;

        FreeFineClusterCellBuffers();
        allocatedClusterNCells = cells;
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out clusterCellMass, (ulong)(cells * sizeof(float))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out clusterCellMomX, (ulong)(cells * sizeof(float))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out clusterCellMomY, (ulong)(cells * sizeof(float))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out clusterCellMomZ, (ulong)(cells * sizeof(float))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out clusterCellCount, (ulong)(cells * sizeof(uint))));
    }

    void FreeFineClusterCellBuffers()
    {
        if (clusterCellMass != 0) CudaDriver.cuMemFree_v2(clusterCellMass);
        if (clusterCellMomX != 0) CudaDriver.cuMemFree_v2(clusterCellMomX);
        if (clusterCellMomY != 0) CudaDriver.cuMemFree_v2(clusterCellMomY);
        if (clusterCellMomZ != 0) CudaDriver.cuMemFree_v2(clusterCellMomZ);
        if (clusterCellCount != 0) CudaDriver.cuMemFree_v2(clusterCellCount);
        clusterCellMass = clusterCellMomX = clusterCellMomY = clusterCellMomZ = clusterCellCount = 0;
        allocatedClusterNCells = 0;
    }

    public nint ClusterCentersDevice => clusterCentersDevice;
    public nint ClusterDensityDevice => clusterDensityDevice;

    public void CalculateForces(
        nint posDevice,
        nint accDevice,
        int bodyCount,
        float gravity,
        float softening,
        int clusterDensityThreshold = 0,
        int clusterGridResolution = 0)
    {
        EnsureKernelsLoaded();
        EnsureCapacity(bodyCount);

        var blocks = (uint)((bodyCount + BlockSize - 1) / BlockSize);
        var threads = (uint)BlockSize;
        var cellBlocks = (uint)((nCells + BlockSize - 1) / BlockSize);

        CudaDriver.Check(CudaDriver.cuMemsetD8_v2(accDevice, 0, (ulong)(bodyCount * 16)));

        Launch(reduceKernel, blocks, threads, 0, posDevice, bodyCount, blockMin, blockMax);
        Launch(finalizeBoundsKernel, 1, 1, 0, blockMin, blockMax, numBlocks, globalBoundsMin, globalBoundsMax);
        Launch(padBoundsKernel, 1, 1, 0, globalBoundsMin, globalBoundsMax);

        Launch(clearKernel, cellBlocks, threads, 0, cellMass, cellMomX, cellMomY, cellMomZ, cellCount, cellParticleIds, nCells);
        Launch(accumulateKernel, blocks, threads, 0,
            posDevice, bodyCount, globalBoundsMin, globalBoundsMax, gridRes,
            cellMass, cellMomX, cellMomY, cellMomZ, particleCell, cellCount, cellParticleIds);

        if (clusterDensityThreshold > 0 && extractClustersKernel != 0)
        {
            var extractRes = Math.Clamp(
                clusterGridResolution > gridRes ? clusterGridResolution : gridRes, 4, 32);
            var useFineGrid = extractRes > gridRes;
            EnsureClusterOutputBuffers(extractRes);

            nint extractMass;
            nint extractMomX;
            nint extractMomY;
            nint extractMomZ;
            nint extractCount;
            var extractNCells = clusterNCells;
            var extractCellBlocks = (uint)((extractNCells + BlockSize - 1) / BlockSize);

            if (useFineGrid)
            {
                EnsureFineClusterCellBuffers(extractRes);
                Launch(clearClusterCellsKernel, extractCellBlocks, threads, 0,
                    clusterCellMass, clusterCellMomX, clusterCellMomY, clusterCellMomZ, clusterCellCount, extractNCells);
                Launch(accumulateClusterCellsKernel, blocks, threads, 0,
                    posDevice, bodyCount, globalBoundsMin, globalBoundsMax, extractRes,
                    clusterCellMass, clusterCellMomX, clusterCellMomY, clusterCellMomZ, clusterCellCount);
                extractMass = clusterCellMass;
                extractMomX = clusterCellMomX;
                extractMomY = clusterCellMomY;
                extractMomZ = clusterCellMomZ;
                extractCount = clusterCellCount;
            }
            else
            {
                extractMass = cellMass;
                extractMomX = cellMomX;
                extractMomY = cellMomY;
                extractMomZ = cellMomZ;
                extractCount = cellCount;
            }

            Launch(clearClusterCountKernel, 1, 1, 0, clusterCountDevice);
            CudaDriver.Check(CudaDriver.cuMemsetD8_v2(occupiedCellsDevice, 0, (ulong)sizeof(uint)));
            CudaDriver.Check(CudaDriver.cuMemsetD8_v2(maxCellCountDevice, 0, (ulong)sizeof(uint)));
            var minCount = (uint)Math.Max(1, clusterDensityThreshold);
            Launch(extractClustersKernel, extractCellBlocks, threads, 0,
                extractMass, extractMomX, extractMomY, extractMomZ, extractCount, extractNCells, minCount,
                clusterCentersDevice, clusterDensityDevice, clusterCountDevice,
                occupiedCellsDevice, maxCellCountDevice);
            CudaDriver.Check(CudaDriver.cuCtxSynchronize());
            Span<uint> stats = stackalloc uint[3];
            fixed (uint* statsPtr = stats)
            {
                CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2((nint)statsPtr, clusterCountDevice, (ulong)sizeof(uint)));
                CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2((nint)(statsPtr + 1), occupiedCellsDevice, (ulong)sizeof(uint)));
                CudaDriver.Check(CudaDriver.cuMemcpyDtoH_v2((nint)(statsPtr + 2), maxCellCountDevice, (ulong)sizeof(uint)));
            }
            lastClusterCount = (int)Math.Min(stats[0], (uint)extractNCells);
            lastOccupiedCells = (int)stats[1];
            lastMaxCellCount = (int)stats[2];
        }
        else
        {
            lastClusterCount = 0;
            lastOccupiedCells = 0;
            lastMaxCellCount = 0;
        }

        Launch(forceKernel, blocks, threads, 0,
            posDevice, accDevice, particleCell, cellMass, cellMomX, cellMomY, cellMomZ,
            cellCount, cellParticleIds, bodyCount, gridRes, nCells, gravity, softening);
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
        if (cellMass != 0) CudaDriver.cuMemFree_v2(cellMass);
        if (cellMomX != 0) CudaDriver.cuMemFree_v2(cellMomX);
        if (cellMomY != 0) CudaDriver.cuMemFree_v2(cellMomY);
        if (cellMomZ != 0) CudaDriver.cuMemFree_v2(cellMomZ);
        if (cellCount != 0) CudaDriver.cuMemFree_v2(cellCount);
        if (cellParticleIds != 0) CudaDriver.cuMemFree_v2(cellParticleIds);
        if (particleCell != 0) CudaDriver.cuMemFree_v2(particleCell);
        if (clusterCentersDevice != 0) CudaDriver.cuMemFree_v2(clusterCentersDevice);
        if (clusterDensityDevice != 0) CudaDriver.cuMemFree_v2(clusterDensityDevice);
        if (clusterCountDevice != 0) CudaDriver.cuMemFree_v2(clusterCountDevice);
        if (occupiedCellsDevice != 0) CudaDriver.cuMemFree_v2(occupiedCellsDevice);
        if (maxCellCountDevice != 0) CudaDriver.cuMemFree_v2(maxCellCountDevice);
        FreeFineClusterCellBuffers();
        blockMin = blockMax = globalBoundsMin = globalBoundsMax = 0;
        cellMass = cellMomX = cellMomY = cellMomZ = cellCount = cellParticleIds = particleCell = 0;
        clusterCentersDevice = clusterDensityDevice = clusterCountDevice = 0;
        occupiedCellsDevice = maxCellCountDevice = 0;
        clusterNCells = clusterGridRes = 0;
        capacity = allocatedNCells = numBlocks = 0;
        lastClusterCount = 0;
        lastOccupiedCells = 0;
        lastMaxCellCount = 0;
    }

    public void Dispose() => FreeBuffers();
}
