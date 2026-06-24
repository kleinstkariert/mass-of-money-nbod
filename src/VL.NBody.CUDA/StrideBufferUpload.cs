using System.Reflection;
using System.Runtime.InteropServices;
using Stride.Graphics;

namespace VL.NBody.CUDA;

static class StrideBufferUpload
{
    public static void UpdateSubresource(GraphicsDevice device, GraphicsResource buffer, Vector3[] data, int count, int bytes)
    {
        var nativeContext = GetNativeDeviceContext(device)
            ?? throw new NotSupportedException("Could not resolve D3D11 device context from Stride GraphicsDevice.");

        var nativeBuffer = StrideNativeInterop.GetD3D11ResourcePointer(buffer);

        var gch = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var contextType = nativeContext.GetType();
            var bufferType = contextType.Assembly.GetType("SharpDX.Direct3D11.Buffer")
                             ?? Type.GetType("SharpDX.Direct3D11.Buffer, SharpDX.Direct3D11");

            if (bufferType == null)
                throw new NotSupportedException("SharpDX.Direct3D11.Buffer type not found.");

            object? d3dBuffer = nativeBuffer;
            if (nativeBuffer.GetType() != bufferType)
            {
                var fromPtr = bufferType.GetMethod("FromPointer", BindingFlags.Public | BindingFlags.Static);
                d3dBuffer = fromPtr?.Invoke(null, [nativeBuffer]);
            }

            foreach (var method in contextType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (method.Name != "UpdateSubresource")
                    continue;

                var p = method.GetParameters();
                if (p.Length < 6 || p[0].ParameterType != bufferType)
                    continue;

                method.Invoke(nativeContext, [d3dBuffer, 0, null, gch.AddrOfPinnedObject(), bytes, 0]);
                return;
            }

            throw new NotSupportedException("UpdateSubresource overload not found on D3D11 device context.");
        }
        finally
        {
            gch.Free();
        }
    }

    static object? GetNativeDeviceContext(GraphicsDevice device)
    {
        foreach (var marshalTypeName in new[]
                 {
                     "Stride.Graphics.SharpDXInterop, Stride.Graphics",
                     "Stride.Graphics.GraphicsMarshal, Stride.Graphics"
                 })
        {
            var marshalType = Type.GetType(marshalTypeName);
            if (marshalType == null)
                continue;

            foreach (var methodName in new[] { "GetNativeDeviceContext", "GetNativeImmediateContext" })
            {
                var method = marshalType.GetMethod(
                    methodName,
                    BindingFlags.Public | BindingFlags.Static,
                    binder: null,
                    types: [typeof(GraphicsDevice)],
                    modifiers: null);
                if (method == null)
                    continue;

                var value = method.Invoke(null, [device]);
                if (value != null)
                    return value;
            }
        }

        return InvokeParameterless(device, "ImmediateContext");
    }

    static object? InvokeParameterless(object target, string methodName)
    {
        var method = target.GetType().GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
        return method?.Invoke(target, null);
    }
}
