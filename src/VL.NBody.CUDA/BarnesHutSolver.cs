using System.Runtime.InteropServices;

namespace VL.NBody.CUDA;

/// <summary>GPU Barnes–Hut tree build + force dispatch (binary Karras LBVH).</summary>
sealed unsafe class BarnesHutSolver : IDisposable
{
    public const int MinBodies = 4096;
    public const float DefaultTheta = 0.75f;

    const int BlockSize = 256;

    readonly nint module;
    nint reduceKernel;
    nint mortonKernel;
    nint initIndicesKernel;
    nint padSortKernel;
    nint bitonicKernel;
    nint buildLinksKernel;
    nint forceKernel;

    nint blockMin;
    nint blockMax;
    nint mortonCodes;
    nint sortedIndices;
    nint nodesDevice;

    int capacity;
    int sortCapacity;
    int nodeCapacity;
    int numBlocks;

    float4 hostBoundsMin;
    float4 hostBoundsMax;
    BhNode[] hostNodeScratch = [];

    public BarnesHutSolver(nint cudaModule) => module = cudaModule;

    public void EnsureKernelsLoaded()
    {
        if (forceKernel != 0)
            return;

        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out reduceKernel, module, "bh_reduce_bounds"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out mortonKernel, module, "bh_morton_codes"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out initIndicesKernel, module, "bh_init_indices"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out padSortKernel, module, "bh_pad_sort"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out bitonicKernel, module, "bh_bitonic_step"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out buildLinksKernel, module, "bh_build_links"));
        CudaDriver.Check(CudaDriver.cuModuleGetFunction(out forceKernel, module, "bh_calculate_forces"));
    }

    public void EnsureCapacity(int bodyCount)
    {
        if (bodyCount <= capacity)
            return;

        FreeBuffers();
        capacity = bodyCount;
        sortCapacity = NextPowerOfTwo(bodyCount);
        nodeCapacity = bodyCount * 2 - 1;
        numBlocks = (bodyCount + BlockSize - 1) / BlockSize;

        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out blockMin, (ulong)(numBlocks * 16)));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out blockMax, (ulong)(numBlocks * 16)));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out mortonCodes, (ulong)(sortCapacity * sizeof(uint))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out sortedIndices, (ulong)(sortCapacity * sizeof(int))));
        CudaDriver.Check(CudaDriver.cuMemAlloc_v2(out nodesDevice, (ulong)(nodeCapacity * sizeof(BhNode))));

        if (hostNodeScratch.Length < nodeCapacity)
            hostNodeScratch = new BhNode[nodeCapacity];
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

        if (sortCapacity > bodyCount)
            Launch(padSortKernel, (uint)((sortCapacity + BlockSize - 1) / BlockSize), threads, 0,
                mortonCodes, sortedIndices, bodyCount, sortCapacity);

        BitonicSort(sortCapacity);

        Launch(buildLinksKernel, blocks, threads, 0,
            mortonCodes, sortedIndices, posDevice, nodesDevice, bodyCount,
            hostBoundsMin, hostBoundsMax);

        AggregateInternalNodes(bodyCount);

        Launch(forceKernel, blocks, threads, 0,
            posDevice, accDevice, nodesDevice, bodyCount, numNodes, gravity, softening, theta);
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

    void BitonicSort(int sortN)
    {
        var threads = (uint)BlockSize;
        var blocks = (uint)((sortN + BlockSize - 1) / BlockSize);
        for (var k = 2; k <= sortN; k <<= 1)
        {
            for (var j = k >> 1; j > 0; j >>= 1)
                Launch(bitonicKernel, blocks, threads, 0, mortonCodes, sortedIndices, sortN, k, j);
        }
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
                    Extent(node.Com0, node.Com1, node.Com2, left),
                    Extent(node.Com0, node.Com1, node.Com2, right));
                node.Center0 = node.Com0;
                node.Center1 = node.Com1;
                node.Center2 = node.Com2;
                nodesPtr[i] = node;
            }

            CudaDriver.Check(CudaDriver.cuMemcpyHtoD_v2(
                nodesDevice, (nint)nodesPtr, (ulong)(nodeCount * sizeof(BhNode))));
        }
    }

    static float Extent(float cx, float cy, float cz, BhNode child)
    {
        var dx = child.Com0 - cx;
        var dy = child.Com1 - cy;
        var dz = child.Com2 - cz;
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz) + child.Size;
    }

    static int NextPowerOfTwo(int v)
    {
        var p = 1;
        while (p < v)
            p <<= 1;
        return p;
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
        capacity = sortCapacity = nodeCapacity = numBlocks = 0;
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
