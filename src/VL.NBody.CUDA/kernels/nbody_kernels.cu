// GPU N-body kernels (tiled all-pairs). Build: scripts/build_nbody_ptx.ps1
#define BLOCK 256

extern "C" __global__ void calculate_forces(
    const float4* __restrict__ pos,
    float4* __restrict__ acc,
    const int numBodies,
    const float gravity,
    const float softening)
{
    extern __shared__ float4 shPosition[];
    const int gtid = blockIdx.x * blockDim.x + threadIdx.x;
    if (gtid >= numBodies)
        return;

    const float4 mypos = pos[gtid];
    float4 ai = make_float4(0.f, 0.f, 0.f, 0.f);
    const float softeningSq = softening * softening;

    for (int tile = 0; tile < (numBodies + blockDim.x - 1) / blockDim.x; tile++)
    {
        const int idx = tile * blockDim.x + threadIdx.x;
        shPosition[threadIdx.x] = (idx < numBodies) ? pos[idx] : make_float4(0.f, 0.f, 0.f, 0.f);
        __syncthreads();

        for (int j = 0; j < blockDim.x; j++)
        {
            const int bodyIdx = tile * blockDim.x + j;
            if (bodyIdx >= numBodies || bodyIdx == gtid)
                continue;

            const float4 other = shPosition[j];
            const float rx = other.x - mypos.x;
            const float ry = other.y - mypos.y;
            const float rz = other.z - mypos.z;
            const float distSq = rx * rx + ry * ry + rz * rz + softeningSq;
            const float invDist = rsqrtf(distSq);
            const float invDist3 = invDist * invDist * invDist;
            const float scale = gravity * other.w * invDist3;
            ai.x += scale * rx;
            ai.y += scale * ry;
            ai.z += scale * rz;
        }
        __syncthreads();
    }

    acc[gtid] = ai;
}

extern "C" __global__ void update(
    float4* __restrict__ pos,
    float4* __restrict__ vel,
    const float4* __restrict__ acc,
    const int numBodies,
    const float timeStep)
{
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i >= numBodies)
        return;

    vel[i].x += timeStep * acc[i].x;
    vel[i].y += timeStep * acc[i].y;
    vel[i].z += timeStep * acc[i].z;
    pos[i].x += timeStep * vel[i].x;
    pos[i].y += timeStep * vel[i].y;
    pos[i].z += timeStep * vel[i].z;
}

extern "C" __global__ void apply_impulses(
    float4* __restrict__ vel,
    const float4* __restrict__ impulse,
    const int numBodies,
    const float strength)
{
    // Reserved for future velocity-kick node (removed from Gamma API for now).
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i >= numBodies)
        return;

    vel[i].x += impulse[i].x * strength;
    vel[i].y += impulse[i].y * strength;
    vel[i].z += impulse[i].z * strength;
}

extern "C" __global__ void pack_positions(
    const float4* __restrict__ src,
    float* __restrict__ dst,
    const int numBodies)
{
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i >= numBodies)
        return;

    const float4 p = src[i];
    const int o = i * 3;
    dst[o + 0] = p.x;
    dst[o + 1] = p.y;
    dst[o + 2] = p.z;
}

extern "C" __global__ void reduce_centroid(
    const float4* __restrict__ pos,
    const int numBodies,
    float4* __restrict__ blockSum)
{
    __shared__ float4 shSum[256];
    const int tid = threadIdx.x;
    const int i = blockIdx.x * blockDim.x + tid;

    float4 v = make_float4(0.f, 0.f, 0.f, 0.f);
    if (i < numBodies)
    {
        const float4 p = pos[i];
        const float m = p.w;
        v = make_float4(p.x * m, p.y * m, p.z * m, m);
    }
    shSum[tid] = v;
    __syncthreads();

    for (int stride = blockDim.x / 2; stride > 0; stride >>= 1)
    {
        if (tid < stride)
        {
            shSum[tid].x += shSum[tid + stride].x;
            shSum[tid].y += shSum[tid + stride].y;
            shSum[tid].z += shSum[tid + stride].z;
            shSum[tid].w += shSum[tid + stride].w;
        }
        __syncthreads();
    }

    if (tid == 0)
        blockSum[blockIdx.x] = shSum[0];
}

#include "barnes_hut_kernels.cu"
#include "grid_field_kernels.cu"
