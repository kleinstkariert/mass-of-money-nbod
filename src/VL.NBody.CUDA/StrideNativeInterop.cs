using System.Reflection;
using Stride.Graphics;

namespace VL.NBody.CUDA;

static class StrideNativeInterop
{
    public static nint GetD3D11DevicePointer(GraphicsDevice device)
    {
        var native = GetNativeObject(device)
            ?? throw new NotSupportedException("Could not resolve native D3D11 device from Stride GraphicsDevice.");

        return ExtractNativePointer(native);
    }

    public static nint GetD3D11ResourcePointer(GraphicsResource resource)
    {
        var native = GetNativeObject(resource)
            ?? throw new NotSupportedException($"Could not resolve native D3D11 resource from {resource.GetType().Name}.");

        return ExtractNativePointer(native);
    }

    static object? GetNativeObject(object resource)
    {
        var marshalType = Type.GetType("Stride.Graphics.GraphicsMarshal, Stride.Graphics");
        if (marshalType != null)
        {
            var getDevice = marshalType.GetMethod(
                "GetNativeDevice",
                BindingFlags.Public | BindingFlags.Static,
                binder: null,
                types: [typeof(GraphicsDevice)],
                modifiers: null);
            if (getDevice != null && resource is GraphicsDevice graphicsDevice)
                return getDevice.Invoke(null, [graphicsDevice]);

            var getResource = marshalType.GetMethod(
                "GetNativeResource",
                BindingFlags.Public | BindingFlags.Static,
                binder: null,
                types: [typeof(GraphicsResource)],
                modifiers: null);
            if (getResource != null && resource is GraphicsResource graphicsResource)
                return getResource.Invoke(null, [graphicsResource]);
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

        var type = native.GetType();

        var handleProp = type.GetProperty("Handle", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (handleProp != null)
            return (nint)handleProp.GetValue(native)!;

        var pointerProp = type.GetProperty("NativePointer", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (pointerProp != null)
            return (nint)pointerProp.GetValue(native)!;

        var handleField = type.GetField("handle", BindingFlags.Instance | BindingFlags.NonPublic);
        if (handleField != null)
            return (nint)handleField.GetValue(native)!;

        throw new NotSupportedException($"Unsupported native type: {type.FullName}");
    }
}
