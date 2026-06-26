using System.Reflection;
using Stride.Graphics;

namespace VL.NBody.CUDA;

static class StrideNativeInterop
{
    public static nint GetD3D11DevicePointer(GraphicsDevice device)
    {
        var native = GetNativeObject(device, isDevice: true)
            ?? throw new NotSupportedException("Could not resolve native D3D11 device from Stride GraphicsDevice.");

        return ExtractNativePointer(native);
    }

    public static object GetNativeResource(GraphicsResource resource)
        => GetNativeObject(resource, isDevice: false)
           ?? throw new NotSupportedException($"Could not resolve native D3D11 resource from {resource.GetType().Name}.");

    public static nint GetD3D11ResourcePointer(GraphicsResource resource)
        => ExtractNativePointer(GetNativeResource(resource));

    static object? GetNativeObject(object resource, bool isDevice)
    {
        foreach (var marshalTypeName in new[]
                 {
                     "Stride.Graphics.SharpDXInterop",
                     "Stride.Graphics.GraphicsMarshal"
                 })
        {
            var marshalType = typeof(GraphicsDevice).Assembly.GetType(marshalTypeName)
                              ?? Type.GetType($"{marshalTypeName}, Stride.Graphics");
            if (marshalType == null)
                continue;

            var methodName = isDevice ? "GetNativeDevice" : "GetNativeResource";
            var paramType = isDevice ? typeof(GraphicsDevice) : typeof(GraphicsResource);
            var method = marshalType.GetMethod(
                methodName,
                BindingFlags.Public | BindingFlags.Static,
                binder: null,
                types: [paramType],
                modifiers: null);
            if (method == null)
                continue;

            if (isDevice && resource is GraphicsDevice graphicsDevice)
                return method.Invoke(null, [graphicsDevice]);
            if (!isDevice && resource is GraphicsResource graphicsResource)
                return method.Invoke(null, [graphicsResource]);
        }

        for (var type = resource.GetType(); type != null; type = type.BaseType)
        {
            foreach (var name in new[]
                     {
                         "NativeDevice", "NativeDeviceBuffer", "NativeBuffer",
                         "NativeDeviceResource", "NativeResource"
                     })
            {
                var prop = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (prop == null)
                    continue;
                var value = prop.GetValue(resource);
                if (value != null)
                    return value;
            }

            foreach (var name in new[] { "nativeDevice", "nativeDeviceBuffer", "nativeBuffer", "nativeDeviceChild", "nativeResource" })
            {
                var field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
                if (field == null)
                    continue;
                var value = field.GetValue(resource);
                if (value != null)
                    return value;
            }
        }

        return null;
    }

    static nint ExtractNativePointer(object native)
    {
        if (native is nint ptr)
            return ptr;

        if (native is IntPtr intPtr)
            return intPtr;

        for (var type = native.GetType(); type != null; type = type.BaseType)
        {
            foreach (var name in new[] { "NativePointer", "Handle", "Pointer" })
            {
                var prop = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (prop == null)
                    continue;

                var value = prop.GetValue(native);
                if (value is nint n && n != 0)
                    return n;
                if (value is IntPtr ip && ip != IntPtr.Zero)
                    return ip;
            }

            foreach (var name in new[] { "native", "handle", "ptr" })
            {
                var field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (field == null)
                    continue;

                var value = field.GetValue(native);
                if (value is nint n && n != 0)
                    return n;
                if (value is IntPtr ip && ip != IntPtr.Zero)
                    return ip;
            }
        }

        throw new NotSupportedException($"Unsupported native type: {native.GetType().FullName}");
    }
}
