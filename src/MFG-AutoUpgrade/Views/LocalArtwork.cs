using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MFG.AutoUpgrade.UI
{
    /// <summary>Loads local cover images and executable icons off the UI thread with a small bounded cache.</summary>
    public static class LocalArtwork
    {
        static readonly object Gate = new object();
        static readonly Dictionary<string, ImageSource> Cache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        static readonly Queue<string> Order = new Queue<string>();

        public static void Load(string path, int pixels, bool icon, Action<ImageSource> complete)
        {
            if (string.IsNullOrEmpty(path) || complete == null) return;
            if (pixels < 24) pixels = 24;
            if (pixels > 512) pixels = 512;
            string key = null;
            try
            {
                if (File.Exists(path)) key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks + "|" + pixels + "|" + icon;
            }
            catch { key = null; }
            if (key == null) return;

            ImageSource cached;
            lock (Gate)
            {
                if (Cache.TryGetValue(key, out cached) && cached != null)
                {
                    complete(cached);
                    return;
                }
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                CoInitializeEx(IntPtr.Zero, 0);
                ImageSource image = null;
                try { image = icon ? ReadIcon(path, pixels) : ReadImage(path, pixels); }
                catch { image = null; }
                finally { CoUninitialize(); }
                if (image == null) return;

                lock (Gate)
                {
                    Cache[key] = image;
                    Order.Enqueue(key);
                    while (Order.Count > 192) Cache.Remove(Order.Dequeue());
                }
                var app = Application.Current;
                if (app == null) return;
                try
                {
                    app.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try { complete(image); } catch { }
                    }));
                }
                catch { }
            });
        }

        static ImageSource ReadImage(string path, int pixels)
        {
            if (!File.Exists(path)) return null;
            var info = new FileInfo(path);
            if (info.Length > 32 * 1024 * 1024) return null;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = pixels;
            bitmap.UriSource = new Uri(Path.GetFullPath(path));
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Size { public int Width, Height; }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(Size size, uint flags, out IntPtr bitmap); }

        [DllImport("ole32.dll")] static extern int CoInitializeEx(IntPtr reserved, uint flags);
        [DllImport("ole32.dll")] static extern void CoUninitialize();
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);

        static ImageSource ReadIcon(string path, int pixels)
        {
            IShellItemImageFactory factory = null;
            IntPtr handle = IntPtr.Zero;
            try
            {
                var iid = typeof(IShellItemImageFactory).GUID;
                if (SHCreateItemFromParsingName(Path.GetFullPath(path), IntPtr.Zero, ref iid, out factory) != 0 || factory == null) return null;
                var size = Math.Min(256, Math.Max(96, pixels));
                if (factory.GetImage(new Size { Width = size, Height = size }, 0x5, out handle) != 0 || handle == IntPtr.Zero) return null;
                var bitmap = Imaging.CreateBitmapSourceFromHBitmap(handle, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bitmap.Freeze();
                return bitmap;
            }
            finally
            {
                if (handle != IntPtr.Zero) DeleteObject(handle);
                if (factory != null) Marshal.ReleaseComObject(factory);
            }
        }
    }
}
