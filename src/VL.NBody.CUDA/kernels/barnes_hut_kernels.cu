// Barnes–Hut kernels — binary Karras LBVH + force traversal.
#include <cuda_runtime.h>

#define BH_BLOCK 256

#pragma pack(push, 4)
struct BhNode
{
    float com[3];
    float mass;
    float center[3];
    float size;
    int left;
    int right;
    int body; // leaf body index, -1 = internal
};
#pragma pack(pop)

__device__ __forceinline__ float3 float4_xyz(float4 v) { return make_float3(v.x, v.y, v.z); }

__device__ __forceinline__ unsigned int expand_bits(unsigned int v)
{
    v = (v | (v << 16)) & 0x030000FFu;
    v = (v | (v << 8)) & 0x0300F00Fu;
    v = (v | (v << 4)) & 0x030C30C3u;
    v = (v | (v << 2)) & 0x09249249u;
    return v;
}

__device__ __forceinline__ unsigned int morton3d(float x, float y, float z)
{
    x = fminf(fmaxf(x, 0.f), 1.f);
    y = fminf(fmaxf(y, 0.f), 1.f);
    z = fminf(fmaxf(z, 0.f), 1.f);
    const unsigned int ix = min(1023u, (unsigned int)(x * 1023.f));
    const unsigned int iy = min(1023u, (unsigned int)(y * 1023.f));
    const unsigned int iz = min(1023u, (unsigned int)(z * 1023.f));
    return (expand_bits(ix) << 2) | (expand_bits(iy) << 1) | expand_bits(iz);
}

extern "C" __global__ void bh_reduce_bounds(
    const float4* __restrict__ pos,
    const int numBodies,
    float4* __restrict__ blockMin,
    float4* __restrict__ blockMax)
{
    __shared__ float smin[3][BH_BLOCK];
    __shared__ float smax[3][BH_BLOCK];

    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    const int t = threadIdx.x;

    float3 p = make_float3(0.f, 0.f, 0.f);
    if (i < numBodies)
        p = float4_xyz(pos[i]);

    smin[0][t] = smin[1][t] = smin[2][t] = (i < numBodies) ? p.x : 1e30f;
    smax[0][t] = smax[1][t] = smax[2][t] = (i < numBodies) ? p.x : -1e30f;
    if (i < numBodies)
    {
        smin[1][t] = p.y; smax[1][t] = p.y;
        smin[2][t] = p.z; smax[2][t] = p.z;
    }
    __syncthreads();

    for (int stride = blockDim.x / 2; stride > 0; stride >>= 1)
    {
        if (t < stride)
        {
            for (int a = 0; a < 3; a++)
            {
                smin[a][t] = fminf(smin[a][t], smin[a][t + stride]);
                smax[a][t] = fmaxf(smax[a][t], smax[a][t + stride]);
            }
        }
        __syncthreads();
    }

    if (t == 0)
    {
        const int b = blockIdx.x;
        blockMin[b] = make_float4(smin[0][0], smin[1][0], smin[2][0], 0.f);
        blockMax[b] = make_float4(smax[0][0], smax[1][0], smax[2][0], 0.f);
    }
}

extern "C" __global__ void bh_finalize_bounds(
    const float4* __restrict__ blockMin,
    const float4* __restrict__ blockMax,
    const int numBlocks,
    float4* __restrict__ globalMin,
    float4* __restrict__ globalMax)
{
    if (blockIdx.x != 0 || threadIdx.x != 0)
        return;

    float3 mn = make_float3(1e30f, 1e30f, 1e30f);
    float3 mx = make_float3(-1e30f, -1e30f, -1e30f);
    for (int b = 0; b < numBlocks; ++b)
    {
        const float3 bmn = float4_xyz(blockMin[b]);
        const float3 bmx = float4_xyz(blockMax[b]);
        mn.x = fminf(mn.x, bmn.x);
        mn.y = fminf(mn.y, bmn.y);
        mn.z = fminf(mn.z, bmn.z);
        mx.x = fmaxf(mx.x, bmx.x);
        mx.y = fmaxf(mx.y, bmx.y);
        mx.z = fmaxf(mx.z, bmx.z);
    }

    const float pad = 1e-3f;
    *globalMin = make_float4(mn.x - pad, mn.y - pad, mn.z - pad, 0.f);
    *globalMax = make_float4(mx.x + pad, mx.y + pad, mx.z + pad, 0.f);
}

__device__ __forceinline__ float bh_node_extent(
    const float cx, const float cy, const float cz, const BhNode& child)
{
    const float dx = child.com[0] - cx;
    const float dy = child.com[1] - cy;
    const float dz = child.com[2] - cz;
    return sqrtf(dx * dx + dy * dy + dz * dz) + child.size;
}

extern "C" __global__ void bh_aggregate_nodes(
    BhNode* __restrict__ nodes,
    const int numBodies)
{
    if (blockIdx.x != 0 || threadIdx.x != 0)
        return;

    const int n = numBodies;
    for (int i = n - 2; i >= 0; --i)
    {
        BhNode node = nodes[i];
        if (node.body >= 0)
            continue;

        const BhNode left = nodes[node.left];
        const BhNode right = nodes[node.right];
        const float totalMass = left.mass + right.mass;
        if (totalMass <= 0.f)
            continue;

        node.mass = totalMass;
        node.com[0] = (left.com[0] * left.mass + right.com[0] * right.mass) / totalMass;
        node.com[1] = (left.com[1] * left.mass + right.com[1] * right.mass) / totalMass;
        node.com[2] = (left.com[2] * left.mass + right.com[2] * right.mass) / totalMass;
        node.center[0] = node.com[0];
        node.center[1] = node.com[1];
        node.center[2] = node.com[2];
        const float extL = bh_node_extent(node.com[0], node.com[1], node.com[2], left);
        const float extR = bh_node_extent(node.com[0], node.com[1], node.com[2], right);
        node.size = fmaxf(fmaxf(left.size, right.size) * 1.25f, fmaxf(extL, extR));
        nodes[i] = node;
    }
}

// Parallel bottom-up aggregation (Karras: child index > parent index).
__device__ __forceinline__ void bh_aggregate_node(BhNode* __restrict__ nodes, const int i, const int n)
{
    if (i >= n - 1)
        return;

    BhNode node = nodes[i];
    if (node.body >= 0)
        return;

    const BhNode left = nodes[node.left];
    const BhNode right = nodes[node.right];
    const float totalMass = left.mass + right.mass;
    if (totalMass <= 0.f)
        return;

    node.mass = totalMass;
    node.com[0] = (left.com[0] * left.mass + right.com[0] * right.mass) / totalMass;
    node.com[1] = (left.com[1] * left.mass + right.com[1] * right.mass) / totalMass;
    node.com[2] = (left.com[2] * left.mass + right.com[2] * right.mass) / totalMass;
    node.center[0] = node.com[0];
    node.center[1] = node.com[1];
    node.center[2] = node.com[2];
    const float extL = bh_node_extent(node.com[0], node.com[1], node.com[2], left);
    const float extR = bh_node_extent(node.com[0], node.com[1], node.com[2], right);
    node.size = fmaxf(fmaxf(left.size, right.size) * 1.25f, fmaxf(extL, extR));
    nodes[i] = node;
}

extern "C" __global__ void bh_aggregate_pass(
    BhNode* __restrict__ nodes,
    const int numBodies)
{
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    bh_aggregate_node(nodes, i, numBodies);
}

extern "C" __global__ void bh_morton_codes(
    const float4* __restrict__ pos,
    const int numBodies,
    const float4 boundsMin,
    const float4 boundsMax,
    unsigned int* __restrict__ codes)
{
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i >= numBodies)
        return;

    const float3 p = float4_xyz(pos[i]);
    const float3 mn = make_float3(boundsMin.x, boundsMin.y, boundsMin.z);
    const float3 mx = make_float3(boundsMax.x, boundsMax.y, boundsMax.z);
    const float3 ext = make_float3(mx.x - mn.x, mx.y - mn.y, mx.z - mn.z);

    const float nx = (ext.x > 0.f) ? (p.x - mn.x) / ext.x : 0.5f;
    const float ny = (ext.y > 0.f) ? (p.y - mn.y) / ext.y : 0.5f;
    const float nz = (ext.z > 0.f) ? (p.z - mn.z) / ext.z : 0.5f;

    codes[i] = morton3d(nx, ny, nz);
}

extern "C" __global__ void bh_morton_codes_dp(
    const float4* __restrict__ pos,
    const int numBodies,
    const float4* __restrict__ boundsMin,
    const float4* __restrict__ boundsMax,
    unsigned int* __restrict__ codes)
{
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i >= numBodies)
        return;

    const float4 bmin = *boundsMin;
    const float4 bmax = *boundsMax;
    const float3 p = float4_xyz(pos[i]);
    const float3 mn = make_float3(bmin.x, bmin.y, bmin.z);
    const float3 mx = make_float3(bmax.x, bmax.y, bmax.z);
    const float3 ext = make_float3(mx.x - mn.x, mx.y - mn.y, mx.z - mn.z);

    const float nx = (ext.x > 0.f) ? (p.x - mn.x) / ext.x : 0.5f;
    const float ny = (ext.y > 0.f) ? (p.y - mn.y) / ext.y : 0.5f;
    const float nz = (ext.z > 0.f) ? (p.z - mn.z) / ext.z : 0.5f;

    codes[i] = morton3d(nx, ny, nz);
}

extern "C" __global__ void bh_init_indices(int* __restrict__ indices, const int numBodies)
{
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i >= numBodies)
        return;
    indices[i] = i;
}

extern "C" __global__ void bh_pad_sort(
    unsigned int* __restrict__ keys,
    int* __restrict__ values,
    const int numBodies,
    const int sortN)
{
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i < numBodies || i >= sortN)
        return;
    keys[i] = 0xFFFFFFFFu;
    values[i] = -1;
}

extern "C" __global__ void bh_radix_count(
    const unsigned int* __restrict__ keys,
    int* __restrict__ hist,
    const int n,
    const int shift)
{
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i >= n)
        return;
    atomicAdd(&hist[(keys[i] >> shift) & 0xFF], 1);
}

extern "C" __global__ void bh_radix_scatter(
    const unsigned int* __restrict__ keysIn,
    unsigned int* __restrict__ keysOut,
    const int* __restrict__ valsIn,
    int* __restrict__ valsOut,
    int* __restrict__ offsets,
    const int n,
    const int shift)
{
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i >= n)
        return;

    const unsigned int k = keysIn[i];
    const int bucket = (k >> shift) & 0xFF;
    const int dst = atomicAdd(&offsets[bucket], 1);
    keysOut[dst] = k;
    valsOut[dst] = valsIn[i];
}

extern "C" __global__ void bh_bitonic_step(
    unsigned int* __restrict__ keys,
    int* __restrict__ values,
    const int sortN,
    const int k,
    const int j)
{
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i >= sortN)
        return;

    const int ixj = i ^ j;
    if (ixj > i)
    {
        const bool ascending = ((i & k) == 0);
        const unsigned int keyI = keys[i];
        const unsigned int keyJ = keys[ixj];
        const bool swap = ascending ? (keyI > keyJ) : (keyI < keyJ);
        if (swap)
        {
            keys[i] = keyJ;
            keys[ixj] = keyI;
            const int valI = values[i];
            const int valJ = values[ixj];
            values[i] = valJ;
            values[ixj] = valI;
        }
    }
}

__device__ __forceinline__ int delta_morton(const unsigned int* codes, const int i, const int j, const int n)
{
    if (j < 0 || j >= n)
        return -1;
    return __clz(codes[i] ^ codes[j]);
}

__device__ __forceinline__ int clamp_index(const long long j, const int n)
{
    if (j < 0 || j >= n)
        return -1;
    return (int)j;
}

__device__ __forceinline__ int sign_int(const int a)
{
    return (a > 0) - (a < 0);
}

__device__ __forceinline__ int2 determine_range(const unsigned int* codes, const int n, const int idx)
{
    const int d = sign_int(delta_morton(codes, idx, idx + 1, n) - delta_morton(codes, idx, idx - 1, n));
    const int delta_node = delta_morton(codes, idx, idx + d, n);
    int lmax = 2;
    for (;;)
    {
        const int j = clamp_index((long long)idx + (long long)lmax * d, n);
        if (j < 0 || delta_morton(codes, idx, j, n) <= delta_node)
            break;
        lmax <<= 1;
    }

    int l = 0;
    int t = lmax >> 1;
    while (t > 0)
    {
        const int j = clamp_index((long long)idx + (long long)(l + t) * d, n);
        if (j >= 0 && delta_morton(codes, idx, j, n) > delta_node)
            l += t;
        t >>= 1;
    }

    const int j = idx + l * d;
    return make_int2(min(idx, j), max(idx, j));
}

__device__ __forceinline__ int find_split(const unsigned int* codes, const int n, const int first, const int last)
{
    const int common_prefix = delta_morton(codes, first, last, n);
    int split = first;
    int step = last - first;
    do
    {
        step = (step + 1) >> 1;
        const int new_split = split + step;
        if (new_split < last)
        {
            const int split_prefix = delta_morton(codes, first, new_split, n);
            if (split_prefix > common_prefix)
                split = new_split;
        }
    } while (step > 1);
    return split;
}

extern "C" __global__ void bh_build_links_dp(
    const unsigned int* __restrict__ morton,
    const int* __restrict__ sortedBodies,
    const float4* __restrict__ pos,
    BhNode* __restrict__ nodes,
    const int numBodies,
    const float4* __restrict__ boundsMin,
    const float4* __restrict__ boundsMax)
{
    const float4 bmin = *boundsMin;
    const float4 bmax = *boundsMax;
    const int n = numBodies;
    const int i = blockIdx.x * blockDim.x + threadIdx.x;

    const float3 mn = make_float3(bmin.x, bmin.y, bmin.z);
    const float3 mx = make_float3(bmax.x, bmax.y, bmax.z);
    const float3 ext = make_float3(mx.x - mn.x, mx.y - mn.y, mx.z - mn.z);
    const float rootSize = 0.5f * fmaxf(fmaxf(ext.x, ext.y), ext.z);

    if (i < n)
    {
        const int leafIdx = n + i;
        const int body = sortedBodies[i];
        const float4 p = pos[body];
        BhNode leaf{};
        leaf.com[0] = p.x;
        leaf.com[1] = p.y;
        leaf.com[2] = p.z;
        leaf.mass = p.w;
        leaf.body = body;
        leaf.left = leaf.right = -1;
        leaf.center[0] = p.x;
        leaf.center[1] = p.y;
        leaf.center[2] = p.z;
        leaf.size = fmaxf(rootSize / powf((float)n, 1.f / 3.f), 1e-3f);
        nodes[leafIdx] = leaf;
    }

    if (i < n - 1)
    {
        const int2 range = determine_range(morton, n, i);
        const int split = find_split(morton, n, range.x, range.y);

        int left = (split == range.x) ? (n + split) : split;
        int right = (split + 1 == range.y) ? (n + split + 1) : (split + 1);
        if (left == n - 1) left = n + n - 1;
        if (right == n - 1) right = n + n - 1;

        BhNode internal{};
        internal.body = -1;
        internal.left = left;
        internal.right = right;
        internal.mass = 0.f;
        internal.size = 0.f;
        internal.com[0] = internal.com[1] = internal.com[2] = 0.f;
        internal.center[0] = 0.5f * (mn.x + mx.x);
        internal.center[1] = 0.5f * (mn.y + mx.y);
        internal.center[2] = 0.5f * (mn.z + mx.z);
        nodes[i] = internal;
    }
}

extern "C" __global__ void bh_build_links(
    const unsigned int* __restrict__ morton,
    const int* __restrict__ sortedBodies,
    const float4* __restrict__ pos,
    BhNode* __restrict__ nodes,
    const int numBodies,
    const float4 boundsMin,
    const float4 boundsMax)
{
    const int n = numBodies;
    const int i = blockIdx.x * blockDim.x + threadIdx.x;

    const float3 mn = make_float3(boundsMin.x, boundsMin.y, boundsMin.z);
    const float3 mx = make_float3(boundsMax.x, boundsMax.y, boundsMax.z);
    const float3 ext = make_float3(mx.x - mn.x, mx.y - mn.y, mx.z - mn.z);
    const float rootSize = 0.5f * fmaxf(fmaxf(ext.x, ext.y), ext.z);

    if (i < n)
    {
        const int leafIdx = n + i;
        const int body = sortedBodies[i];
        const float4 p = pos[body];
        BhNode leaf{};
        leaf.com[0] = p.x;
        leaf.com[1] = p.y;
        leaf.com[2] = p.z;
        leaf.mass = p.w;
        leaf.body = body;
        leaf.left = leaf.right = -1;
        leaf.center[0] = p.x;
        leaf.center[1] = p.y;
        leaf.center[2] = p.z;
        leaf.size = fmaxf(rootSize / powf((float)n, 1.f / 3.f), 1e-3f);
        nodes[leafIdx] = leaf;
    }

    if (i < n - 1)
    {
        const int2 range = determine_range(morton, n, i);
        const int split = find_split(morton, n, range.x, range.y);

        int left = (split == range.x) ? (n + split) : split;
        int right = (split + 1 == range.y) ? (n + split + 1) : (split + 1);
        // Internal index n-1 is the unused gap slot; morton position n-1 is leaf 2n-1.
        if (left == n - 1) left = n + n - 1;
        if (right == n - 1) right = n + n - 1;

        BhNode internal{};
        internal.body = -1;
        internal.left = left;
        internal.right = right;
        internal.mass = 0.f;
        internal.size = 0.f;
        internal.com[0] = internal.com[1] = internal.com[2] = 0.f;
        internal.center[0] = 0.5f * (mn.x + mx.x);
        internal.center[1] = 0.5f * (mn.y + mx.y);
        internal.center[2] = 0.5f * (mn.z + mx.z);
        nodes[i] = internal;
    }
}

extern "C" __global__ void __launch_bounds__(256, 4) bh_calculate_forces(
    const float4* __restrict__ pos,
    float4* __restrict__ acc,
    const BhNode* __restrict__ nodes,
    const int numBodies,
    const int numNodes,
    const float gravity,
    const float softening,
    const float theta)
{
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i >= numBodies)
        return;

    const float4 my = pos[i];
    const float3 myp = float4_xyz(my);
    const float softeningSq = softening * softening;
    const float thetaSq = theta * theta;

    float3 a = make_float3(0.f, 0.f, 0.f);

    int stack[64];
    int sp = 0;
    stack[sp++] = 0;

    while (sp > 0)
    {
        const int nodeIdx = stack[--sp];
        if (nodeIdx < 0 || nodeIdx >= numNodes || nodeIdx == numBodies - 1)
            continue;

        const BhNode n = nodes[nodeIdx];

        const float rx = n.com[0] - myp.x;
        const float ry = n.com[1] - myp.y;
        const float rz = n.com[2] - myp.z;
        const float distSq = rx * rx + ry * ry + rz * rz + softeningSq;

        if (n.mass <= 0.f)
            continue;

        if (n.body < 0)
        {
            const float size = fmaxf(n.size, 1e-4f);
            const float sizeSq = size * size;
            if (sizeSq / distSq >= thetaSq)
            {
                if (n.right >= 0 && sp < 64) stack[sp++] = n.right;
                if (n.left >= 0 && sp < 64) stack[sp++] = n.left;
                continue;
            }
        }
        else if (n.body == i)
        {
            continue;
        }

        const float invDist = rsqrtf(distSq);
        const float invDist3 = invDist * invDist * invDist;
        const float scale = gravity * n.mass * invDist3;
        a.x += scale * rx;
        a.y += scale * ry;
        a.z += scale * rz;
    }

    acc[i] = make_float4(a.x, a.y, a.z, 0.f);
}

#define BH_WARP_SIZE 32
#define BH_WARPS_PER_BLOCK 4
#define BH_FORCE_BLOCK (BH_WARP_SIZE * BH_WARPS_PER_BLOCK)
#define BH_STACK_CAP 64

// One body per warp; shared stack reduces register pressure vs per-thread stacks.
extern "C" __global__ void __launch_bounds__(BH_FORCE_BLOCK, 4) bh_calculate_forces_warp(
    const float4* __restrict__ pos,
    float4* __restrict__ acc,
    const BhNode* __restrict__ nodes,
    const int numBodies,
    const int numNodes,
    const float gravity,
    const float softening,
    const float theta)
{
    __shared__ int sStack[BH_WARPS_PER_BLOCK][BH_STACK_CAP];
    __shared__ int sSp[BH_WARPS_PER_BLOCK];

    const int warpInBlock = threadIdx.x / BH_WARP_SIZE;
    const int lane = threadIdx.x & (BH_WARP_SIZE - 1);
    const int bodyIdx = blockIdx.x * BH_WARPS_PER_BLOCK + warpInBlock;
    if (bodyIdx >= numBodies)
        return;

    const unsigned int mask = 0xffffffffu;

    if (lane == 0)
    {
        sSp[warpInBlock] = 1;
        sStack[warpInBlock][0] = 0;
    }
    __syncwarp();

    const float4 my = pos[bodyIdx];
    const float3 myp = float4_xyz(my);
    const float softeningSq = softening * softening;
    const float thetaSq = theta * theta;
    float3 a = make_float3(0.f, 0.f, 0.f);
    int guard = 0;

    for (;;)
    {
        if (++guard > 8192)
            break;
        int sp = lane == 0 ? sSp[warpInBlock] : 0;
        sp = __shfl_sync(mask, sp, 0);
        if (sp <= 0)
            break;

        int nodeIdx = -1;
        if (lane == 0)
            nodeIdx = sStack[warpInBlock][--sSp[warpInBlock]];
        nodeIdx = __shfl_sync(mask, nodeIdx, 0);

        if (nodeIdx < 0 || nodeIdx >= numNodes || nodeIdx == numBodies - 1)
            continue;

        const BhNode n = nodes[nodeIdx];
        if (n.mass <= 0.f)
            continue;

        const float rx = n.com[0] - myp.x;
        const float ry = n.com[1] - myp.y;
        const float rz = n.com[2] - myp.z;
        const float distSq = rx * rx + ry * ry + rz * rz + softeningSq;

        if (n.body < 0)
        {
            const float size = fmaxf(n.size, 1e-4f);
            const float sizeSq = size * size;
            if (sizeSq / distSq >= thetaSq)
            {
                if (lane == 0)
                {
                    int top = sSp[warpInBlock];
                    if (n.right >= 0 && top < BH_STACK_CAP)
                        sStack[warpInBlock][top++] = n.right;
                    if (n.left >= 0 && top < BH_STACK_CAP)
                        sStack[warpInBlock][top++] = n.left;
                    sSp[warpInBlock] = top;
                }
                __syncwarp();
                continue;
            }
        }
        else if (n.body == bodyIdx)
        {
            continue;
        }

        const float invDist = rsqrtf(distSq);
        const float invDist3 = invDist * invDist * invDist;
        const float scale = gravity * n.mass * invDist3;
        a.x += scale * rx;
        a.y += scale * ry;
        a.z += scale * rz;
    }

    if (lane == 0)
        acc[bodyIdx] = make_float4(a.x, a.y, a.z, 0.f);
}
