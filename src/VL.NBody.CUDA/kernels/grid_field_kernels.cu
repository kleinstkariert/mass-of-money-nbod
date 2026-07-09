// FMM-lite: uniform grid with near-field direct + far-field monopole.
#include <cuda_runtime.h>

#define GRID_BLOCK 256
#define GRID_MAX_CELL_PARTICLES 64

__device__ __forceinline__ int grid_cell_index(const int g, const int ix, const int iy, const int iz)
{
    return ix + g * (iy + g * iz);
}

__device__ __forceinline__ void grid_decode_cell(const int g, const int cell, int& ix, int& iy, int& iz)
{
    iz = cell / (g * g);
    const int rem = cell - iz * g * g;
    iy = rem / g;
    ix = rem - iy * g;
}

extern "C" __global__ void grid_pad_bounds(
    float4* __restrict__ boundsMin,
    float4* __restrict__ boundsMax)
{
    if (blockIdx.x != 0 || threadIdx.x != 0)
        return;

    const float3 mn = make_float3(boundsMin->x, boundsMin->y, boundsMin->z);
    const float3 mx = make_float3(boundsMax->x, boundsMax->y, boundsMax->z);
    const float3 ext = make_float3(mx.x - mn.x, mx.y - mn.y, mx.z - mn.z);
    const float maxExt = fmaxf(ext.x, fmaxf(ext.y, ext.z));
    const float pad = fmaxf(0.05f, maxExt * 0.05f);

    boundsMin->x = mn.x - pad;
    boundsMin->y = mn.y - pad;
    boundsMin->z = mn.z - pad;
    boundsMax->x = mx.x + pad;
    boundsMax->y = mx.y + pad;
    boundsMax->z = mx.z + pad;
}

extern "C" __global__ void grid_clear_cells(
    float* __restrict__ cellMass,
    float* __restrict__ cellMomX,
    float* __restrict__ cellMomY,
    float* __restrict__ cellMomZ,
    unsigned int* __restrict__ cellCount,
    int* __restrict__ cellParticleIds,
    const int nCells)
{
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i >= nCells)
        return;
    cellMass[i] = 0.f;
    cellMomX[i] = 0.f;
    cellMomY[i] = 0.f;
    cellMomZ[i] = 0.f;
    cellCount[i] = 0u;
    for (int k = 0; k < GRID_MAX_CELL_PARTICLES; ++k)
        cellParticleIds[i * GRID_MAX_CELL_PARTICLES + k] = -1;
}

extern "C" __global__ void grid_accumulate_cells(
    const float4* __restrict__ pos,
    const int numBodies,
    const float4* __restrict__ boundsMin,
    const float4* __restrict__ boundsMax,
    const int gridRes,
    float* __restrict__ cellMass,
    float* __restrict__ cellMomX,
    float* __restrict__ cellMomY,
    float* __restrict__ cellMomZ,
    unsigned int* __restrict__ particleCell,
    unsigned int* __restrict__ cellCount,
    int* __restrict__ cellParticleIds)
{
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i >= numBodies)
        return;

    const float4 p = pos[i];
    const float m = fmaxf(p.w, 1e-6f);
    const float4 bmin = *boundsMin;
    const float4 bmax = *boundsMax;
    const float3 mn = make_float3(bmin.x, bmin.y, bmin.z);
    const float3 mx = make_float3(bmax.x, bmax.y, bmax.z);
    const float3 ext = make_float3(mx.x - mn.x, mx.y - mn.y, mx.z - mn.z);

    const float nx = (ext.x > 0.f) ? (p.x - mn.x) / ext.x : 0.5f;
    const float ny = (ext.y > 0.f) ? (p.y - mn.y) / ext.y : 0.5f;
    const float nz = (ext.z > 0.f) ? (p.z - mn.z) / ext.z : 0.5f;

    const int g = gridRes;
    const int ix = min(g - 1, max(0, (int)(nx * (float)g)));
    const int iy = min(g - 1, max(0, (int)(ny * (float)g)));
    const int iz = min(g - 1, max(0, (int)(nz * (float)g)));
    const int cell = grid_cell_index(g, ix, iy, iz);

    particleCell[i] = (unsigned int)cell;
    atomicAdd(&cellMass[cell], m);
    atomicAdd(&cellMomX[cell], m * p.x);
    atomicAdd(&cellMomY[cell], m * p.y);
    atomicAdd(&cellMomZ[cell], m * p.z);

    const unsigned int slot = atomicAdd(&cellCount[cell], 1u);
    if (slot < (unsigned int)GRID_MAX_CELL_PARTICLES)
        cellParticleIds[cell * GRID_MAX_CELL_PARTICLES + (int)slot] = i;
}

__device__ __forceinline__ void grid_add_pair_force(
    const float4& my,
    const float4& other,
    const float gravity,
    const float softeningSq,
    float3& a)
{
    const float rx = other.x - my.x;
    const float ry = other.y - my.y;
    const float rz = other.z - my.z;
    const float distSq = rx * rx + ry * ry + rz * rz + softeningSq;
    const float invDist = rsqrtf(distSq);
    const float invDist3 = invDist * invDist * invDist;
    const float om = fmaxf(other.w, 1e-6f);
    const float scale = gravity * om * invDist3;
    a.x += scale * rx;
    a.y += scale * ry;
    a.z += scale * rz;
}

extern "C" __global__ void __launch_bounds__(256, 4) grid_cell_forces(
    const float4* __restrict__ pos,
    float4* __restrict__ acc,
    const unsigned int* __restrict__ particleCell,
    const float* __restrict__ cellMass,
    const float* __restrict__ cellMomX,
    const float* __restrict__ cellMomY,
    const float* __restrict__ cellMomZ,
    const unsigned int* __restrict__ cellCount,
    const int* __restrict__ cellParticleIds,
    const int numBodies,
    const int gridRes,
    const int nCells,
    const float gravity,
    const float softening)
{
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i >= numBodies)
        return;

    const float4 my = pos[i];
    const unsigned int ownCell = particleCell[i];
    const float softeningSq = softening * softening;
    float3 a = make_float3(0.f, 0.f, 0.f);

    int oix, oiy, oiz;
    grid_decode_cell(gridRes, (int)ownCell, oix, oiy, oiz);

    for (int dz = -1; dz <= 1; ++dz)
    for (int dy = -1; dy <= 1; ++dy)
    for (int dx = -1; dx <= 1; ++dx)
    {
        const int nix = oix + dx;
        const int niy = oiy + dy;
        const int niz = oiz + dz;
        if (nix < 0 || niy < 0 || niz < 0 || nix >= gridRes || niy >= gridRes || niz >= gridRes)
            continue;

        const int nc = grid_cell_index(gridRes, nix, niy, niz);
        const unsigned int fullCount = cellCount[nc];
        if (fullCount == 0u)
            continue;

        if (fullCount <= (unsigned int)GRID_MAX_CELL_PARTICLES)
        {
            for (unsigned int k = 0; k < fullCount; ++k)
            {
                const int j = cellParticleIds[nc * GRID_MAX_CELL_PARTICLES + (int)k];
                if (j < 0 || j == i)
                    continue;
                grid_add_pair_force(my, pos[j], gravity, softeningSq, a);
            }
        }
        else
        {
            const float cm = cellMass[nc];
            if (cm <= 1e-12f)
                continue;
            float cx = cellMomX[nc] / cm;
            float cy = cellMomY[nc] / cm;
            float cz = cellMomZ[nc] / cm;
            if (nc == (int)ownCell)
            {
                const float myMass = fmaxf(my.w, 1e-6f);
                const float cmOther = cm - myMass;
                if (cmOther <= 1e-12f)
                    continue;
                cx = (cellMomX[nc] - myMass * my.x) / cmOther;
                cy = (cellMomY[nc] - myMass * my.y) / cmOther;
                cz = (cellMomZ[nc] - myMass * my.z) / cmOther;
            }
            const float rx = cx - my.x;
            const float ry = cy - my.y;
            const float rz = cz - my.z;
            const float distSq = rx * rx + ry * ry + rz * rz + softeningSq;
            const float invDist = rsqrtf(distSq);
            const float invDist3 = invDist * invDist * invDist;
            const float scale = gravity * cm * invDist3;
            a.x += scale * rx;
            a.y += scale * ry;
            a.z += scale * rz;
        }
    }

    for (int c = 0; c < nCells; ++c)
    {
        int cix, ciy, ciz;
        grid_decode_cell(gridRes, c, cix, ciy, ciz);
        if (abs(cix - oix) <= 1 && abs(ciy - oiy) <= 1 && abs(ciz - oiz) <= 1)
            continue;

        const float cm = cellMass[c];
        if (cm <= 1e-12f)
            continue;

        float cx = cellMomX[c] / cm;
        float cy = cellMomY[c] / cm;
        float cz = cellMomZ[c] / cm;
        const float rx = cx - my.x;
        const float ry = cy - my.y;
        const float rz = cz - my.z;
        const float distSq = rx * rx + ry * ry + rz * rz + softeningSq;
        const float invDist = rsqrtf(distSq);
        const float invDist3 = invDist * invDist * invDist;
        const float scale = gravity * cm * invDist3;
        a.x += scale * rx;
        a.y += scale * ry;
        a.z += scale * rz;
    }

    acc[i] = make_float4(a.x, a.y, a.z, 0.f);
}

extern "C" __global__ void grid_clear_cluster_cells(
    float* __restrict__ cellMass,
    float* __restrict__ cellMomX,
    float* __restrict__ cellMomY,
    float* __restrict__ cellMomZ,
    unsigned int* __restrict__ cellCount,
    const int nCells)
{
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i >= nCells)
        return;
    cellMass[i] = 0.f;
    cellMomX[i] = 0.f;
    cellMomY[i] = 0.f;
    cellMomZ[i] = 0.f;
    cellCount[i] = 0u;
}

extern "C" __global__ void grid_accumulate_cluster_cells(
    const float4* __restrict__ pos,
    const int numBodies,
    const float4* __restrict__ boundsMin,
    const float4* __restrict__ boundsMax,
    const int gridRes,
    float* __restrict__ cellMass,
    float* __restrict__ cellMomX,
    float* __restrict__ cellMomY,
    float* __restrict__ cellMomZ,
    unsigned int* __restrict__ cellCount)
{
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i >= numBodies)
        return;

    const float4 p = pos[i];
    const float m = fmaxf(p.w, 1e-6f);
    const float4 bmin = *boundsMin;
    const float4 bmax = *boundsMax;
    const float3 mn = make_float3(bmin.x, bmin.y, bmin.z);
    const float3 mx = make_float3(bmax.x, bmax.y, bmax.z);
    const float3 ext = make_float3(mx.x - mn.x, mx.y - mn.y, mx.z - mn.z);

    const float nx = (ext.x > 0.f) ? (p.x - mn.x) / ext.x : 0.5f;
    const float ny = (ext.y > 0.f) ? (p.y - mn.y) / ext.y : 0.5f;
    const float nz = (ext.z > 0.f) ? (p.z - mn.z) / ext.z : 0.5f;

    const int g = gridRes;
    const int ix = min(g - 1, max(0, (int)(nx * (float)g)));
    const int iy = min(g - 1, max(0, (int)(ny * (float)g)));
    const int iz = min(g - 1, max(0, (int)(nz * (float)g)));
    const int cell = grid_cell_index(g, ix, iy, iz);

    atomicAdd(&cellMass[cell], m);
    atomicAdd(&cellMomX[cell], m * p.x);
    atomicAdd(&cellMomY[cell], m * p.y);
    atomicAdd(&cellMomZ[cell], m * p.z);
    atomicAdd(&cellCount[cell], 1u);
}

extern "C" __global__ void grid_clear_cluster_count(unsigned int* __restrict__ clusterOutCount)
{
    if (blockIdx.x == 0 && threadIdx.x == 0)
        *clusterOutCount = 0u;
}

extern "C" __global__ void grid_extract_clusters(
    const float* __restrict__ cellMass,
    const float* __restrict__ cellMomX,
    const float* __restrict__ cellMomY,
    const float* __restrict__ cellMomZ,
    const unsigned int* __restrict__ cellCount,
    const int nCells,
    const unsigned int minCount,
    float* __restrict__ clusterCenters,
    float* __restrict__ clusterDensity,
    unsigned int* __restrict__ clusterOutCount,
    unsigned int* __restrict__ occupiedCellsOut,
    unsigned int* __restrict__ maxCellCountOut)
{
    const int i = blockIdx.x * blockDim.x + threadIdx.x;
    if (i >= nCells)
        return;

    const unsigned int cnt = cellCount[i];
    if (cnt > 0u)
    {
        if (occupiedCellsOut != nullptr)
            atomicAdd(occupiedCellsOut, 1u);
        if (maxCellCountOut != nullptr)
            atomicMax(maxCellCountOut, cnt);
    }

    if (cnt < minCount)
        return;

    const float cm = cellMass[i];
    if (cm <= 1e-12f)
        return;

    const unsigned int outIdx = atomicAdd(clusterOutCount, 1u);
    const float invM = 1.f / cm;
    clusterCenters[outIdx * 3 + 0] = cellMomX[i] * invM;
    clusterCenters[outIdx * 3 + 1] = cellMomY[i] * invM;
    clusterCenters[outIdx * 3 + 2] = cellMomZ[i] * invM;
    clusterDensity[outIdx] = (float)cnt;
}
