using System.Reflection;
using System.Runtime.InteropServices;
using Stride.Graphics;

namespace VL.NBody.CUDA;

static class StrideBufferUpload
{
    public static void UpdateSubresource(GraphicsDevice device, GraphicsResource buffer, float[] data, int count, int bytes)
        => TryUpdateSubresource(device, buffer, data, bytes);

    public static void UpdateSubresource(GraphicsDevice device, GraphicsResource buffer, Vector3[] data, int count, int bytes)
        => TryUpdateSubresource(device, buffer, data, bytes);

    static void TryUpdateSubresource(GraphicsDevice device, GraphicsResource buffer, Array data, int bytes)
    {
        var nativeContext = GetNativeDeviceContext(device);
        var nativeResource = GetNativeResource(buffer);
        if (nativeContext == null || nativeResource == null)
            return;

        var gch = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var pinned = gch.AddrOfPinnedObject();
            var contextType = nativeContext.GetType();
            var resourceType = nativeResource.GetType();
            TryUpdateSubresourceWithIntPtr(contextType, nativeContext, nativeResource, resourceType, pinned, bytes);
        }
        catch
        {
            // CPU upload fallback is best-effort; CommandList / CUDA interop are primary paths.
        }
        finally
        {
            gch.Free();
        }
    }

    static bool TryUpdateSubresourceWithIntPtr(
        Type contextType,
        object nativeContext,
        object nativeResource,
        Type resourceType,
        IntPtr pinned,
        int bytes)
    {
        foreach (var method in contextType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            if (method.Name != "UpdateSubresource")
                continue;

            var p = method.GetParameters();
            if (p.Length != 5
                || !p[0].ParameterType.IsAssignableFrom(resourceType)
                || p[1].ParameterType != typeof(int)
                || p[2].ParameterType != typeof(IntPtr)
                || (p[3].ParameterType != typeof(int) && p[3].ParameterType != typeof(uint))
                || (p[4].ParameterType != typeof(int) && p[4].ParameterType != typeof(uint)))
            {
                continue;
            }

            try
            {
                if (p[3].ParameterType == typeof(uint))
                    method.Invoke(nativeContext, [nativeResource, 0, pinned, (uint)bytes, 0u]);
                else
                    method.Invoke(nativeContext, [nativeResource, 0, pinned, bytes, 0]);
                return true;
            }
            catch
            {
                // try next overload
            }
        }

        return false;
    }

    internal static CommandList? GetImmediateCommandList(GraphicsDevice graphicsDevice)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        for (var type = graphicsDevice.GetType(); type != null; type = type.BaseType)
        {
            foreach (var name in new[]
                     {
                         "InternalMainCommandList", "internalMainCommandList",
                         "ImmediateCommandList", "immediateCommandList",
                         "MainCommandList", "mainCommandList"
                     })
            {
                if (type.GetProperty(name, flags)?.GetValue(graphicsDevice) is CommandList fromProp)
                    return fromProp;
                if (type.GetField(name, flags)?.GetValue(graphicsDevice) is CommandList fromField)
                    return fromField;
            }

            var getter = type.GetMethod(
                "GetImmediateCommandList",
                flags,
                binder: null,
                types: Type.EmptyTypes,
                modifiers: null);
            if (getter?.Invoke(graphicsDevice, null) is CommandList fromMethod)
                return fromMethod;
        }

        return null;
    }

    static object? GetNativeDeviceContext(GraphicsDevice device)
    {
        var interop = typeof(GraphicsDevice).Assembly.GetType("Stride.Graphics.SharpDXInterop");
        if (interop != null)
        {
            var method = interop.GetMethod(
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
        }

        var prop = device.GetType().GetProperty(
            "NativeDeviceContext",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return prop?.GetValue(device);
    }

    static object? GetNativeResource(GraphicsResource resource)
    {
        var interop = typeof(GraphicsDevice).Assembly.GetType("Stride.Graphics.SharpDXInterop");
        if (interop != null)
        {
            var method = interop.GetMethod(
                "GetNativeResource",
                BindingFlags.Public | BindingFlags.Static,
                binder: null,
                types: [typeof(GraphicsResource)],
                modifiers: null);
            if (method != null)
            {
                var value = method.Invoke(null, [resource]);
                if (value != null)
                    return value;
            }
        }

        try
        {
            return StrideNativeInterop.GetNativeResource(resource);
        }
        catch
        {
            return null;
        }
    }
}
