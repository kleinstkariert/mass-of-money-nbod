// GPU N-body kernels (tiled all-pairs). Build: scripts/build_nbody_ptx.ps1
#define BLOCK 256

extern "C" __global__ void calculate_forces(
    const float4* __restrict__ pos,
    float4* __restrict__ acc,
    const int numBodies,
    const float timeStep,
    const float gravity,
    const float softening)
{
    extern __shared__ float4 shPosition[];
    const int gtid = blockIdx.x * blockDim.x + threadIdx.x;
    if (gtid >= numBodies)
        return;

    const float4 mypos = pos[gtid];
    float4 Fi = make_float4(0.f, 0.f, 0.f, 0.f);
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
            float rx = other.x - mypos.x;
            float ry = other.y - mypos.y;
            float rz = other.z - mypos.z;
            const float distSq = rx * rx + ry * ry + rz * rz + softeningSq;
            const float dist = sqrtf(distSq);
            const float F = timeStep * gravity * mypos.w * other.w / (distSq * dist);
            Fi.x += F * rx;
            Fi.y += F * ry;
            Fi.z += F * rz;
        }
        __syncthreads();
    }

    acc[gtid] = Fi;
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

    const float invMass = 1.f / pos[i].w;
    vel[i].x += acc[i].x * invMass;
    vel[i].y += acc[i].y * invMass;
    vel[i].z += acc[i].z * invMass;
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
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i >= numBodies)
        return;

    vel[i].x += impulse[i].x * strength;
    vel[i].y += impulse[i].y * strength;
    vel[i].z += impulse[i].z * strength;
}
