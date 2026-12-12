using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Skia;
using SkiaSharp;

namespace FastImageViewer.CrossTests
{
    // Offscreen macOS benchmark only. A RenderTargetBitmap is always a software
    // target, even on a machine with a GPU. Submit(true) waits for the GPU too.
    internal sealed class MetalBenchmarkFrame : IDisposable
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const string ObjC = "/usr/lib/libobjc.A.dylib";
        [DllImport("/System/Library/Frameworks/Metal.framework/Metal")]
        private static extern IntPtr MTLCreateSystemDefaultDevice();
        [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
        [DllImport(ObjC)] private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector);
        [DllImport(ObjC)] private static extern void objc_release(IntPtr value);

        private readonly IntPtr device, queue;
        private readonly GRMtlBackendContext backend;
        private readonly GRContext gpu;
        private readonly SKSurface surface;
        private readonly DrawingContext context;
        private readonly Action<DrawingContext, Visual> render;
        private bool disposed;

        public MetalBenchmarkFrame(PixelSize size)
        {
            try
            {
                device = MTLCreateSystemDefaultDevice();
                queue = objc_msgSend(device, sel_registerName("newCommandQueue"));
                if (queue == IntPtr.Zero) throw new InvalidOperationException("No Metal command queue.");
                backend = new GRMtlBackendContext { DeviceHandle = device, QueueHandle = queue };
                gpu = GRContext.CreateMetal(backend) ?? throw new InvalidOperationException("Could not create a Metal context.");
                var target = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                surface = SKSurface.Create(gpu, false, target) ?? throw new InvalidOperationException("No Metal surface.");
                context = CreateDrawingContext(surface, gpu);
                var renderer = typeof(DrawingContext).Assembly.GetType("Avalonia.Rendering.ImmediateRenderer", true);
                render = renderer.GetMethod("Render", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public,
                    null, new[] { typeof(DrawingContext), typeof(Visual) }, null)
                    .CreateDelegate<Action<DrawingContext, Visual>>();
                Console.WriteLine($"GPU {gpu.Backend}, Skia cache {gpu.GetResourceCacheLimit() / 1024 / 1024} MiB, synchronizing each frame");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        // Avalonia 12's public canvas wrapper doesn't supply the GRContext to
        // custom draw operations. Bind it once, outside the timed section.
        private static DrawingContext CreateDrawingContext(SKSurface surface, GRContext gpu)
        {
            var impl = typeof(ISkiaSharpApiLease).Assembly.GetType("Avalonia.Skia.DrawingContextImpl", true);
            var info = impl.GetNestedType("CreateInfo", BindingFlags.Public | BindingFlags.NonPublic);
            object options = Activator.CreateInstance(info);
            void Set(string name, object value) => info.GetField(name, Instance).SetValue(options, value);
            Set("Canvas", surface.Canvas);
            Set("Surface", surface);
            Set("Dpi", new Vector(96, 96));
            Set("ScaleDrawingToDpi", true);
            Set("GrContext", gpu);
            object drawing = Activator.CreateInstance(impl, Instance, null, new object[] { options, Array.Empty<IDisposable>() }, null);
            var platform = typeof(DrawingContext).Assembly.GetType("Avalonia.Media.PlatformDrawingContext", true);
            return (DrawingContext)Activator.CreateInstance(platform, Instance, null, new[] { drawing, true }, null);
        }

        public void Render(Visual visual)
        {
            surface.Canvas.Clear(SKColors.Transparent);
            render(context, visual);
            gpu.Flush();
            gpu.Submit(true);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            context?.Dispose();
            surface?.Dispose();
            gpu?.Dispose();
            backend?.Dispose();
            if (queue != IntPtr.Zero) objc_release(queue);
            if (device != IntPtr.Zero) objc_release(device);
        }
    }
}
