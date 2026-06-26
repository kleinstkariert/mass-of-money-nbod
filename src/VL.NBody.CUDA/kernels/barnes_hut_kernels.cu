// Barnes–Hut kernels — binary Karras LBVH + force traversal.
#include <cuda_runtime.h>

#define BH_BLOCK 256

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

__device__ __forceinline__ int sign_int(const int a)
{
    return (a > 0) - (a < 0);
}

__device__ __forceinline__ int2 determine_range(const unsigned int* codes, const int n, const int idx)
{
    const int d = sign_int(delta_morton(codes, idx, idx + 1, n) - delta_morton(codes, idx, idx - 1, n));
    const int delta_node = delta_morton(codes, idx, idx + d, n);
    int lmax = 2;
    while (delta_morton(codes, idx, idx + lmax * d, n) > delta_node)
        lmax <<= 1;

    int l = 0;
    int t = lmax >> 1;
    while (t > 0)
    {
        if (delta_morton(codes, idx, idx + (l + t) * d, n) > delta_node)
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
        const int leafIdx = n - 1 + i;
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

        const int left = (split == range.x) ? (n - 1 + split) : split;
        const int right = (split + 1 == range.y) ? (n - 1 + split + 1) : (split + 1);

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

extern "C" __global__ void bh_calculate_forces(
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
    const float3 myp = make_float3(my.x, my.y, my.z);
    const float softeningSq = softening * softening;
    const float thetaSq = theta * theta;

    float3 a = make_float3(0.f, 0.f, 0.f);

    int stack[128];
    int sp = 0;
    stack[sp++] = 0;

    while (sp > 0)
    {
        const int nodeIdx = stack[--sp];
        if (nodeIdx < 0 || nodeIdx >= numNodes)
            continue;

        const BhNode n = nodes[nodeIdx];
        if (n.mass <= 0.f)
            continue;

        const float rx = n.com[0] - myp.x;
        const float ry = n.com[1] - myp.y;
        const float rz = n.com[2] - myp.z;
        const float distSq = rx * rx + ry * ry + rz * rz + softeningSq;

        if (n.body >= 0)
        {
            if (n.body == i)
                continue;
        }
        else
        {
            const float size = fmaxf(n.size, 1e-4f);
            const float sizeSq = size * size;
            if (sizeSq / distSq >= thetaSq)
            {
                if (n.left >= 0 && sp < 128) stack[sp++] = n.left;
                if (n.right >= 0 && sp < 128) stack[sp++] = n.right;
                continue;
            }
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
