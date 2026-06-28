using System.Reflection;
using System.Runtime.InteropServices;

namespace VL.NBody.CUDA;

/// <summary>CUB radix sort via bh_cub_sort.dll (CUDA runtime + CCCL).</summary>
static unsafe class BhCubSort
{
    const string CubDll = "bh_cub_sort.dll";

    static bool loadAttempted;
    static bool available;
    static string? loadError;

    [DllImport(CubDll, EntryPoint = "bh_cub_sort_pairs_temp_bytes")]
    static extern int NativeSortTempBytes(int numItems, out UIntPtr tempBytes);

    [DllImport(CubDll, EntryPoint = "bh_cub_sort_pairs")]
    static extern int NativeSortPairs(
        nint dKeysIn,
        nint dKeysOut,
        nint dValsIn,
        nint dValsOut,
        int numItems,
        nint dTemp,
        UIntPtr tempBytes,
        nint stream);

    [DllImport("cudart64_13", CallingConvention = CallingConvention.Cdecl, EntryPoint = "cudaSetDevice")]
    static extern int cudaSetDevice13(int device);

    [DllImport("cudart64_12", CallingConvention = CallingConvention.Cdecl, EntryPoint = "cudaSetDevice")]
    static extern int cudaSetDevice12(int device);

    public static string? LoadError
    {
        get
        {
            EnsureLoaded();
            return loadError;
        }
    }

    public static void BindCudaDevice(int deviceIndex)
    {
        EnsureLoaded();
        if (!available)
            return;
        SetCudaDevice(deviceIndex);
    }

    public static bool IsAvailable
    {
        get
        {
            EnsureLoaded();
            return available;
        }
    }

    static void SetCudaDevice(int deviceIndex)
    {
        if (cudaSetDevice13(deviceIndex) == 0)
            return;
        cudaSetDevice12(deviceIndex);
    }

    static void EnsureLoaded()
    {
        if (loadAttempted)
            return;
        loadAttempted = true;

        foreach (var path in EnumerateDllPaths())
        {
            try
            {
                if (!File.Exists(path))
                    continue;

                NativeLibrary.Load(path);
                available = NativeSortTempBytes(1, out _) == 0;
                if (available)
                    return;

                loadError = $"bh_cub_sort.dll loaded from {path} but temp-bytes probe failed.";
            }
            catch (Exception ex)
            {
                loadError = ex.Message;
            }
        }

        available = false;
        loadError ??= $"{CubDll} not found. Run scripts\\build_bh_cub_sort.ps1 and copy it next to VL.NBody.CUDA.dll.";
    }

    static IEnumerable<string> EnumerateDllPaths()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var dir in EnumerateSearchDirs())
        {
            var path = Path.GetFullPath(Path.Combine(dir, CubDll));
            if (seen.Add(path))
                yield return path;
        }
    }

    static IEnumerable<string> EnumerateSearchDirs()
    {
        yield return AppContext.BaseDirectory;
        yield return Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "";
        yield return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
        yield return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "lib"));

        var dir = AppContext.BaseDirectory;
        for (var depth = 0; depth < 8 && !string.IsNullOrEmpty(dir); depth++)
        {
            var lib = Path.Combine(dir, "lib");
            if (Directory.Exists(lib))
                yield return lib;
            dir = Directory.GetParent(dir)?.FullName ?? "";
        }
    }

    public static void SortPairs(
        nint keysIn,
        nint keysOut,
        nint valsIn,
        nint valsOut,
        int count,
        nint temp,
        ulong tempBytes,
        int cudaDevice = 0)
    {
        if (!IsAvailable)
            throw new InvalidOperationException(LoadError ?? $"CUB sort unavailable ({CubDll}).");

        SetCudaDevice(cudaDevice);
        var rc = NativeSortPairs(
            keysIn, keysOut, valsIn, valsOut, count, temp, (UIntPtr)tempBytes, 0);
        if (rc != 0)
            throw new InvalidOperationException($"bh_cub_sort_pairs failed: CUDA error {rc}");
    }

    public static ulong QueryTempBytes(int count, int cudaDevice = 0)
    {
        if (!IsAvailable)
            return 0;
        SetCudaDevice(cudaDevice);
        var rc = NativeSortTempBytes(count, out var bytes);
        if (rc != 0)
            throw new InvalidOperationException($"bh_cub_sort_pairs_temp_bytes failed: CUDA error {rc}");
        return bytes.ToUInt64();
    }
}
