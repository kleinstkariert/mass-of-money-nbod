using Stride.Graphics;

namespace VL.NBody.CUDA;

/// <summary>Bind the CUDA context to the same GPU as Stride's D3D11 device (required for graphics interop).</summary>
static class CudaD3D11Binding
{
    const uint DeviceListAll = 1;
    const int MaxCudaDevices = 16;

    public static int ResolveCudaDevice(GraphicsDevice graphicsDevice)
    {
        var d3d11Device = StrideNativeInterop.GetD3D11DevicePointer(graphicsDevice);
        var cudaDevices = new int[MaxCudaDevices];
        CudaDriver.Check(CudaDriver.cuD3D11GetDevices(
            out var count, cudaDevices, (uint)MaxCudaDevices, d3d11Device, DeviceListAll));

        if (count == 0)
            throw new InvalidOperationException(
                "cuD3D11GetDevices returned no CUDA devices for the Stride D3D11 device.");

        return cudaDevices[0];
    }

    /// <summary>
    /// Retain the D3D11-matched primary context once; do not release until solver dispose
    /// (Stride shares the same primary context on the GPU).
    /// </summary>
    public static void EnsureContext(
        GraphicsDevice graphicsDevice,
        ref nint context,
        ref int deviceIndex,
        ref bool ownsContext,
        ref nint boundD3d11Device,
        ref string deviceName)
    {
        var d3d11Device = StrideNativeInterop.GetD3D11DevicePointer(graphicsDevice);
        var matchedDevice = ResolveCudaDevice(graphicsDevice);

        if (context != 0 && deviceIndex == matchedDevice && boundD3d11Device == d3d11Device)
        {
            CudaDriver.Check(CudaDriver.cuCtxSetCurrent(context));
            BhCubSort.BindCudaDevice(deviceIndex);
            return;
        }

        if (context != 0 && (deviceIndex != matchedDevice || boundD3d11Device != d3d11Device))
            ReleaseContext(ref context, ref deviceIndex, ref ownsContext);

        deviceIndex = matchedDevice;
        deviceName = CudaDriver.TryGetDeviceName(deviceIndex) ?? $"device {deviceIndex}";
        boundD3d11Device = d3d11Device;

        if (context == 0)
        {
            var primary = CudaDriver.cuDevicePrimaryCtxRetain(out context, deviceIndex);
            if (primary == CudaDriver.CUDA_SUCCESS)
                ownsContext = false;
            else
            {
                CudaDriver.Check(CudaDriver.cuCtxCreate_v2(out context, 0, deviceIndex));
                ownsContext = true;
            }
        }

        CudaDriver.Check(CudaDriver.cuCtxSetCurrent(context));
        BhCubSort.BindCudaDevice(deviceIndex);
    }

    public static void ReleaseContext(ref nint context, ref int deviceIndex, ref bool ownsContext)
    {
        if (context == 0)
            return;

        if (ownsContext)
            CudaDriver.cuCtxDestroy_v2(context);
        else
            CudaDriver.cuDevicePrimaryCtxRelease(deviceIndex);

        context = 0;
        ownsContext = false;
    }
}
