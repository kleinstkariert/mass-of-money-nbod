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
    const float timeStep,
    const int expansionModel,
    const float H0,
    const float simTime,
    const float centerPull,
    const float damping,
    const float maxSpeed)
{
    // Identity (current behavior): expansionModel==0 or H0==0, centerPull==0,
    // damping not in (0,1), maxSpeed<=0 → same as classic vel+=dt*acc; pos+=dt*vel.
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i >= numBodies)
        return;

    float ax = acc[i].x;
    float ay = acc[i].y;
    float az = acc[i].z;

    float x = pos[i].x;
    float y = pos[i].y;
    float z = pos[i].z;

    // Group #2 center pull: a -= k * x (k=0 → no-op).
    ax -= centerPull * x;
    ay -= centerPull * y;
    az -= centerPull * z;

    // Group #1 comoving expansion: a = a_g / a(t)^3 - 2 H(t) v
    if (expansionModel != 0 && H0 != 0.f)
    {
        float aScale = 1.f;
        float Ht = 0.f;
        if (expansionModel == 1)
        {
            // linear: a(t) = 1 + H0*t
            aScale = fmaxf(1.0e-12f, 1.f + H0 * simTime);
            Ht = H0 / aScale;
        }
        else if (expansionModel == 2)
        {
            // exponential: a(t) = exp(H0*t)
            const float arg = fminf(fmaxf(H0 * simTime, -70.f), 70.f);
            aScale = fmaxf(1.0e-12f, expf(arg));
            Ht = H0;
        }

        const float invA3 = 1.f / (aScale * aScale * aScale);
        ax = ax * invA3 - 2.f * Ht * vel[i].x;
        ay = ay * invA3 - 2.f * Ht * vel[i].y;
        az = az * invA3 - 2.f * Ht * vel[i].z;
    }

    float vx = vel[i].x + timeStep * ax;
    float vy = vel[i].y + timeStep * ay;
    float vz = vel[i].z + timeStep * az;

    // Group #2 frame damping multiply (1 = off). Values in (0,1) damp.
    const float damp = (damping > 0.f && damping < 1.f) ? damping : 1.f;
    vx *= damp;
    vy *= damp;
    vz *= damp;

    if (maxSpeed > 0.f)
    {
        const float v2 = vx * vx + vy * vy + vz * vz;
        const float max2 = maxSpeed * maxSpeed;
        if (v2 > max2)
        {
            const float s = maxSpeed * rsqrtf(v2 + 1.0e-12f);
            vx *= s;
            vy *= s;
            vz *= s;
        }
    }

    x += timeStep * vx;
    y += timeStep * vy;
    z += timeStep * vz;

    vel[i].x = vx;
    vel[i].y = vy;
    vel[i].z = vz;
    pos[i].x = x;
    pos[i].y = y;
    pos[i].z = z;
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
