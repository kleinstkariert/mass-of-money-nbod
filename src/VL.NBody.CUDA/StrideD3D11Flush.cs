using System.Reflection;
using Stride.Graphics;

namespace VL.NBody.CUDA;

static class StrideD3D11Flush
{
    public static void Flush(GraphicsDevice device)
    {
        var nativeContext = GetNativeDeviceContext(device);
        if (nativeContext == null)
            return;

        var flush = nativeContext.GetType().GetMethod(
            "Flush",
            BindingFlags.Instance | BindingFlags.Public,
            binder: null,
            types: Type.EmptyTypes,
            modifiers: null);
        flush?.Invoke(nativeContext, null);
    }

    static object? GetNativeDeviceContext(GraphicsDevice device)
    {
        var interop = typeof(GraphicsDevice).Assembly.GetType("Stride.Graphics.SharpDXInterop");
        var method = interop?.GetMethod(
            "GetNativeDeviceContext",
            BindingFlags.Public | BindingFlags.Static,
            binder: null,
            types: [typeof(GraphicsDevice)],
            modifiers: null);
        if (method != null)
        {
            var value = method.Invoke(null, [device]);
            if (value != null)
                return value;
        }

        var prop = device.GetType().GetProperty(
            "NativeDeviceContext",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return prop?.GetValue(device);
    }
}
