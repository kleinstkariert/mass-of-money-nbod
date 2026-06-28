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

    int capacity;
    int gridRes;
    int nCells;
    int numBlocks;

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
    }

    public void EnsureCapacity(int bodyCount)
    {
        if (bodyCount <= capacity)
            return;

        FreeBuffers();
        capacity = bodyCount;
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
    }

    public void CalculateForces(
        nint posDevice,
        nint accDevice,
        int bodyCount,
        float gravity,
        float softening)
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
        blockMin = blockMax = globalBoundsMin = globalBoundsMax = 0;
        cellMass = cellMomX = cellMomY = cellMomZ = cellCount = cellParticleIds = particleCell = 0;
        capacity = numBlocks = 0;
    }

    public void Dispose() => FreeBuffers();
}
