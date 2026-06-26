// Barnes–Hut kernels (work in progress). Built with nbody_kernels.cu via build_nbody_ptx.ps1
#include <cuda_runtime.h>

#define BH_BLOCK 256

struct BhNode
{
    float3 com;      // center of mass
    float mass;
    float3 center;   // node geometric center
    float size;      // half-width of cube
    int child[8];    // -1 = no child
    int body;        // leaf body index, -1 = internal
};

__device__ __forceinline__ float3 float4_xyz(float4 v) { return make_float3(v.x, v.y, v.z); }

__device__ __forceinline__ int octant_index(float3 p, float3 center)
{
    int o = 0;
    if (p.x >= center.x) o |= 1;
    if (p.y >= center.y) o |= 2;
    if (p.z >= center.z) o |= 4;
    return o;
}

// Parallel reduction helper: per-block min/max, host merges blocks (phase 1).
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
    if (i < numBodies) {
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

// 10-bit per axis Morton code (30 bits) normalized to unit cube [0,1]^3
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

    float nx = (ext.x > 0.f) ? (p.x - mn.x) / ext.x : 0.5f;
    float ny = (ext.y > 0.f) ? (p.y - mn.y) / ext.y : 0.5f;
    float nz = (ext.z > 0.f) ? (p.z - mn.z) / ext.z : 0.5f;

    const unsigned int ix = min(1023u, (unsigned int)(nx * 1023.f));
    const unsigned int iy = min(1023u, (unsigned int)(ny * 1023.f));
    const unsigned int iz = min(1023u, (unsigned int)(nz * 1023.f));

    unsigned int code = 0;
    for (int b = 0; b < 10; b++)
    {
        code |= ((ix >> b) & 1u) << (3 * b + 0);
        code |= ((iy >> b) & 1u) << (3 * b + 1);
        code |= ((iz >> b) & 1u) << (3 * b + 2);
    }
    codes[i] = code;
}

// Barnes–Hut force walk over flat tree (θ via opening angle squared).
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

    // Stack-based traversal from root (node 0)
    int stack[64];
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

        const float rx = n.com.x - myp.x;
        const float ry = n.com.y - myp.y;
        const float rz = n.com.z - myp.z;
        const float distSq = rx * rx + ry * ry + rz * rz + softeningSq;

        const bool isLeaf = n.body >= 0;
        const float sizeSq = n.size * n.size * 4.f; // (2*size)^2
        const bool open = isLeaf || (sizeSq / distSq < thetaSq);

        if (open)
        {
            if (isLeaf)
            {
                if (n.body == i)
                    continue;
            }
            else
            {
                for (int c = 0; c < 8; c++)
                {
                    if (n.child[c] >= 0 && sp < 64)
                        stack[sp++] = n.child[c];
                }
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
