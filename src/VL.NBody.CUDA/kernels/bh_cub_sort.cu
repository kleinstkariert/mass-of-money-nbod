// CUB radix sort for Barnes–Hut Morton keys (host API, shared library).
#include <cuda_runtime.h>
#include <cub/device/device_radix_sort.cuh>

#ifdef _WIN32
#define BH_API extern "C" __declspec(dllexport)
#else
#define BH_API extern "C"
#endif

BH_API int bh_cub_sort_pairs_temp_bytes(int num_items, size_t* temp_bytes)
{
    if (num_items <= 0 || temp_bytes == nullptr)
        return (int)cudaErrorInvalidValue;
    *temp_bytes = 0;
    return (int)cub::DeviceRadixSort::SortPairs(
        nullptr, *temp_bytes,
        (unsigned int*)nullptr, (unsigned int*)nullptr,
        (int*)nullptr, (int*)nullptr,
        num_items, 0, 32);
}

BH_API int bh_cub_sort_pairs(
    unsigned int* d_keys_in,
    unsigned int* d_keys_out,
    int* d_vals_in,
    int* d_vals_out,
    int num_items,
    void* d_temp,
    size_t temp_bytes,
    cudaStream_t stream)
{
    if (num_items <= 0)
        return (int)cudaSuccess;
    return (int)cub::DeviceRadixSort::SortPairs(
        d_temp, temp_bytes,
        d_keys_in, d_keys_out,
        d_vals_in, d_vals_out,
        num_items, 0, 32, stream);
}
