using System.Reflection;
using System.Runtime.InteropServices;
using Stride.Graphics;

namespace VL.NBody.CUDA;

static class StrideBufferUpload
{
    public static void UpdateSubresource(GraphicsDevice device, GraphicsResource buffer, float[] data, int count, int bytes)
    {
        var nativeContext = GetNativeDeviceContext(device)
            ?? throw new NotSupportedException("Could not resolve D3D11 device context from Stride GraphicsDevice.");

        var nativeResource = GetNativeResource(buffer)
            ?? throw new NotSupportedException("Could not resolve native D3D11 resource from Stride buffer.");

        var gch = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var pinned = gch.AddrOfPinnedObject();
            var contextType = nativeContext.GetType();
            var resourceType = nativeResource.GetType();

            if (TryUpdateSubresourceWithIntPtr(contextType, nativeContext, nativeResource, resourceType, pinned, bytes))
                return;

            var dataPointer = CreateDataPointer(contextType.Assembly, pinned, bytes);
            if (TryUpdateSubresourceWithDataPointer(contextType, nativeContext, nativeResource, resourceType, dataPointer, bytes))
                return;

            throw new NotSupportedException("UpdateSubresource overload not found on D3D11 device context.");
        }
        finally
        {
            gch.Free();
        }
    }

    public static void UpdateSubresource(GraphicsDevice device, GraphicsResource buffer, Vector3[] data, int count, int bytes)
    {
        var nativeContext = GetNativeDeviceContext(device)
            ?? throw new NotSupportedException("Could not resolve D3D11 device context from Stride GraphicsDevice.");

        var nativeResource = GetNativeResource(buffer)
            ?? throw new NotSupportedException("Could not resolve native D3D11 resource from Stride buffer.");

        var gch = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var pinned = gch.AddrOfPinnedObject();
            var contextType = nativeContext.GetType();
            var resourceType = nativeResource.GetType();

            if (TryUpdateSubresourceWithIntPtr(contextType, nativeContext, nativeResource, resourceType, pinned, bytes))
                return;

            var dataPointer = CreateDataPointer(contextType.Assembly, pinned, bytes);
            if (TryUpdateSubresourceWithDataPointer(contextType, nativeContext, nativeResource, resourceType, dataPointer, bytes))
                return;

            throw new NotSupportedException("UpdateSubresource overload not found on D3D11 device context.");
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
                || p[3].ParameterType != typeof(int)
                || p[4].ParameterType != typeof(int))
            {
                continue;
            }

            try
            {
                method.Invoke(nativeContext, [nativeResource, 0, pinned, bytes, 0]);
                return true;
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw ex.InnerException;
            }
        }

        return false;
    }

    static bool TryUpdateSubresourceWithDataPointer(
        Type contextType,
        object nativeContext,
        object nativeResource,
        Type resourceType,
        object dataPointer,
        int bytes)
    {
        foreach (var method in contextType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            if (method.Name != "UpdateSubresource")
                continue;

            var p = method.GetParameters();
            if (p.Length < 3)
                continue;

            try
            {
                if (TryInvokeUpdateSubresource(method, nativeContext, nativeResource, resourceType, dataPointer, bytes))
                    return true;
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw ex.InnerException;
            }
        }

        return false;
    }

    static bool TryInvokeUpdateSubresource(
        MethodInfo method,
        object nativeContext,
        object nativeResource,
        Type resourceType,
        object dataPointer,
        int bytes)
    {
        var p = method.GetParameters();

        // UpdateSubresource(Resource, int, DataPointer, int, int)
        if (p.Length == 5
            && p[0].ParameterType.IsAssignableFrom(resourceType)
            && p[1].ParameterType == typeof(int)
            && p[2].ParameterType == dataPointer.GetType()
            && p[3].ParameterType == typeof(int)
            && p[4].ParameterType == typeof(int))
        {
            method.Invoke(nativeContext, [nativeResource, 0, dataPointer, bytes, 0]);
            return true;
        }

        // UpdateSubresource(DataPointer, Resource, int)
        if (p.Length == 3
            && p[0].ParameterType == dataPointer.GetType()
            && p[1].ParameterType.IsAssignableFrom(resourceType)
            && p[2].ParameterType == typeof(int))
        {
            method.Invoke(nativeContext, [dataPointer, nativeResource, 0]);
            return true;
        }

        // UpdateSubresource(Resource, int, IntPtr, int, int) — older bindings
        if (p.Length == 5
            && p[0].ParameterType.IsAssignableFrom(resourceType)
            && p[1].ParameterType == typeof(int)
            && p[2].ParameterType == typeof(IntPtr)
            && p[3].ParameterType == typeof(int)
            && p[4].ParameterType == typeof(int))
        {
            var ptr = (IntPtr)dataPointer.GetType().GetProperty("Pointer")!.GetValue(dataPointer)!;
            method.Invoke(nativeContext, [nativeResource, 0, ptr, bytes, 0]);
            return true;
        }

        return false;
    }

    static object CreateDataPointer(Assembly sharpDxAssembly, IntPtr pointer, int size)
    {
        var dataPointerType = sharpDxAssembly.GetType("SharpDX.DataPointer")
                              ?? Type.GetType("SharpDX.DataPointer, SharpDX")
                              ?? throw new NotSupportedException("SharpDX.DataPointer type not found.");

        foreach (var ctor in dataPointerType.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
        {
            var p = ctor.GetParameters();
            if (p.Length == 2 && p[0].ParameterType == typeof(IntPtr))
            {
                if (p[1].ParameterType == typeof(int))
                    return ctor.Invoke([pointer, size]);
                if (p[1].ParameterType == typeof(long))
                    return ctor.Invoke([pointer, (long)size]);
            }

            if (p.Length == 1 && p[0].ParameterType == typeof(IntPtr))
                return ctor.Invoke([pointer]);
        }

        throw new MissingMethodException($"No suitable constructor on {dataPointerType.FullName}.");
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
