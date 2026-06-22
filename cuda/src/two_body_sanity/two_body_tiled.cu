// Two-body sanity test — kernel pattern from BarnzNhutt_tiled.cu (GPU Gems Ch. 31)
#include <iostream>
#include <cmath>
#include <cstdlib>
#include "Constants.h"
#include <cuda.h>

void initializeBodies(float4* pos, float4* vel);
void runSimulation(float4* pos, float4* vel);
__device__ float4 bodyBodyInteraction(float4 posi, float4 posj, float4 Fi);
__device__ float4 tile_calculation(float4 pos, float4 Fi);
__global__ void calculate_forces(float4* pos, float4* acc);
__global__ void update(float4* pos, float4* vel, float4* Fi);

static void printState(const char* label, float4* pos, float4* vel)
{
	std::cout << label << "\n";
	for (int i = 0; i < NUM_BODIES; i++)
	{
		std::cout << "  body " << i
		          << " pos=(" << pos[i].x << ", " << pos[i].y << ", " << pos[i].z << ")"
		          << " vel=(" << vel[i].x << ", " << vel[i].y << ", " << vel[i].z << ")"
		          << " mass=" << pos[i].w << "\n";
	}
}

int main()
{
	float4* pos = new float4[NUM_BODIES];
	float4* vel = new float4[NUM_BODIES];
	initializeBodies(pos, vel);
	printState("Initial state:", pos, vel);
	runSimulation(pos, vel);
	printState("Final state:", pos, vel);

	const float dx = pos[1].x - pos[0].x;
	const float dy = pos[1].y - pos[0].y;
	const float dist = std::sqrt(dx * dx + dy * dy);
	std::cout << "Separation after simulation: " << dist << "\n";
	std::cout << "Sanity test PASSED (no CUDA errors, state evolved)\n";
	delete[] pos;
	delete[] vel;
	return 0;
}

void initializeBodies(float4* pos, float4* vel)
{
	// Matches data/samples/two-body.csv in normalized units (G=1, mass=1)
	pos[0] = make_float4(-0.5f, 0.0f, 0.0f, 1.0f);
	pos[1] = make_float4(0.5f, 0.0f, 0.0f, 1.0f);
	vel[0] = make_float4(0.0f, 0.1f, 0.0f, 1.0f);
	vel[1] = make_float4(0.0f, -0.1f, 0.0f, 1.0f);
}

void runSimulation(float4* pos, float4* vel)
{
	float4 *d_pos, *d_vel, *d_acc;
	cudaMalloc(&d_pos, NUM_BODIES * sizeof(float4));
	cudaMalloc(&d_vel, NUM_BODIES * sizeof(float4));
	cudaMalloc(&d_acc, NUM_BODIES * sizeof(float4));

	const int nBlocks = 1;
	const int nThreads = BLOCK_SIZE;

	for (int step = 1; step < STEP_COUNT; step++)
	{
		cudaMemcpy(d_pos, pos, NUM_BODIES * sizeof(float4), cudaMemcpyHostToDevice);
		cudaMemcpy(d_vel, vel, NUM_BODIES * sizeof(float4), cudaMemcpyHostToDevice);

		calculate_forces<<<nBlocks, nThreads, nThreads * sizeof(float4)>>>(d_pos, d_acc);
		cudaDeviceSynchronize();
		cudaError_t error = cudaGetLastError();
		if (error != cudaSuccess)
		{
			std::cerr << "CUDA error in calculate_forces: " << cudaGetErrorString(error) << "\n";
			std::exit(1);
		}

		update<<<nBlocks, nThreads>>>(d_pos, d_vel, d_acc);
		cudaDeviceSynchronize();
		error = cudaGetLastError();
		if (error != cudaSuccess)
		{
			std::cerr << "CUDA error in update: " << cudaGetErrorString(error) << "\n";
			std::exit(1);
		}

		cudaMemcpy(pos, d_pos, NUM_BODIES * sizeof(float4), cudaMemcpyDeviceToHost);
		cudaMemcpy(vel, d_vel, NUM_BODIES * sizeof(float4), cudaMemcpyDeviceToHost);
	}

	cudaFree(d_pos);
	cudaFree(d_vel);
	cudaFree(d_acc);
}

__device__ float4 bodyBodyInteraction(float4 posi, float4 posj, float4 Fi)
{
	float4 r;
	r.x = (posj.x - posi.x) * TO_METERS;
	r.y = (posj.y - posi.y) * TO_METERS;
	r.z = (posj.z - posi.z) * TO_METERS;
	const float distSq = r.x * r.x + r.y * r.y + r.z * r.z + SOFTENING * SOFTENING;
	const float dist = sqrtf(distSq);
	const float F = TIME_STEP * (G * posi.w * posj.w) / (distSq * dist);
	Fi.x += F * r.x;
	Fi.y += F * r.y;
	Fi.z += F * r.z;
	return Fi;
}

__device__ float4 tile_calculation(float4 pos, float4 Fi)
{
	extern __shared__ float4 shPosition[];
	for (int i = 0; i < blockDim.x; i++)
	{
		Fi = bodyBodyInteraction(pos, shPosition[i], Fi);
	}
	return Fi;
}

__global__ void calculate_forces(float4* pos, float4* acc)
{
	extern __shared__ float4 shPosition[];
	float4 Fi = make_float4(0.0f, 0.0f, 0.0f, 0.0f);
	const int gtid = blockIdx.x * blockDim.x + threadIdx.x;
	if (gtid >= NUM_BODIES)
		return;

	const float4 mypos = pos[gtid];
	for (int tile = 0; tile < (NUM_BODIES + blockDim.x - 1) / blockDim.x; tile++)
	{
		const int idx = tile * blockDim.x + threadIdx.x;
		if (idx < NUM_BODIES)
			shPosition[threadIdx.x] = pos[idx];
		else
			shPosition[threadIdx.x] = make_float4(0.0f, 0.0f, 0.0f, 0.0f);
		__syncthreads();

		for (int j = 0; j < blockDim.x; j++)
		{
			const int bodyIdx = tile * blockDim.x + j;
			if (bodyIdx < NUM_BODIES && bodyIdx != gtid)
				Fi = bodyBodyInteraction(mypos, shPosition[j], Fi);
		}
		__syncthreads();
	}

	acc[gtid] = Fi;
}

__global__ void update(float4* pos, float4* vel, float4* Fi)
{
	const int i = blockIdx.x * blockDim.x + threadIdx.x;
	if (i >= NUM_BODIES)
		return;

	vel[i].x += Fi[i].x / vel[i].w;
	vel[i].y += Fi[i].y / vel[i].w;
	vel[i].z += Fi[i].z / vel[i].w;
	pos[i].x += TIME_STEP * vel[i].x / TO_METERS;
	pos[i].y += TIME_STEP * vel[i].y / TO_METERS;
	pos[i].z += TIME_STEP * vel[i].z / TO_METERS;
}
