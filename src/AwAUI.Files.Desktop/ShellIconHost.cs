using System;
using System.IO;
using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Files.Core.Services;
using AwAUI.Graphics;
using AwAUI.Imaging;

namespace AwAUI.Files.Desktop;

/// <summary>
/// Windows 资源管理器的原生文件/文件夹图标提供器。
/// 用 SHGetFileInfo 拿 HICON，GDI GetDIBits 取 32bpp 像素，AwAUI.Bitmap + PngCodec 编成 PNG 字节，
/// 注入到 Core 的 ShellIconProvider 供 UI 显示；所有失败静默返回 null（UI 回退 SVG）。
///
/// 图标字节按 (路径, 尺寸, 目录标记) 缓存，避免每次刷新重复 GDI 调用——列表虚拟化下这点很关键。
/// 仅 Windows 使用；注入发生在 Desktop 启动路径，非 Windows 平台由调用方跳过。
/// </summary>
internal sealed class ShellIconHost
{
    const uint SHGFI_ICON = 0x000000100;
    const uint SHGFI_LARGEICON = 0x000000000;
    const uint SHGFI_SMALLICON = 0x000000001;
    const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
    const uint SHGFI_OVERLAYINDEX = 0x000000040;
    const uint SHGFI_SYSICONINDEX = 0x000004000;
    const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;

    const int BI_RGB = 0;
    const uint DIB_RGB_COLORS = 0;

    readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]?> _cache = new(StringComparer.OrdinalIgnoreCase);
    // 图标缓存上限：无上限时浏览大量目录会无限累积 PNG 字节（真机内存压测发现的泄漏点）。
    // 超限整体清空而非 LRU——图标可随时从 Shell 重新提取，重建成本远低于逐条 LRU 的锁开销。
    const int MaxCacheEntries = 512;

    public void Install() => ShellIconProvider.Install(Icon, Overlay);

    byte[]? Cached(string key, Func<string, byte[]?> extract)
    {
        if (_cache.Count >= MaxCacheEntries) _cache.Clear();
        return _cache.GetOrAdd(key, extract);
    }

    byte[]? Icon(string path, int size, bool isDirectory)
    {
        string key = "i|" + size + "|" + (isDirectory ? "d" : "f") + "|" + path;
        return Cached(key, _ => Extract(path, size, isDirectory, overlay: false));
    }

    byte[]? Overlay(string path, int size, bool isDirectory)
    {
        string key = "o|" + size + "|" + (isDirectory ? "d" : "f") + "|" + path;
        return Cached(key, _ => Extract(path, size, isDirectory, overlay: true));
    }

    byte[]? Extract(string path, int size, bool isDirectory, bool overlay)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            SHFILEINFOW info = default;
            uint flags = SHGFI_ICON | (size <= 20 ? SHGFI_SMALLICON : SHGFI_LARGEICON);
            if (overlay) flags |= SHGFI_OVERLAYINDEX | SHGFI_SYSICONINDEX;
            // 不存在/虚拟路径（如搜索结果里的历史项）用文件属性推断，避免 SHGetFileInfo 失败。
            if (!File.Exists(path) && !Directory.Exists(path)) flags |= SHGFI_USEFILEATTRIBUTES;
            uint attr = isDirectory ? FILE_ATTRIBUTE_DIRECTORY : 0;
            IntPtr result = SHGetFileInfoW(path, attr, ref info, (uint)Marshal.SizeOf<SHFILEINFOW>(), flags);
            if (result == IntPtr.Zero) return null;

            if (overlay)
            {
                if (info.hIcon != IntPtr.Zero) DestroyIcon(info.hIcon);
                int overlayIndex = (info.iIcon >> 24) & 0xFF;
                if (overlayIndex == 0) return null; // 无 SVN/Git/共享角标
                return OverlayFromSystemImageList(overlayIndex, size);
            }

            if (info.hIcon == IntPtr.Zero) return null;
            try { return HIconToPng(info.hIcon); }
            finally { DestroyIcon(info.hIcon); }
        }
        catch { return null; }
    }

    /// <summary>HICON → 32bpp BGRA 像素 → AwAUI.Bitmap → PNG 字节。GDI DIB 自底向上，需翻转行序。</summary>
    static byte[]? HIconToPng(IntPtr hIcon)
    {
        ICONINFO iconInfo = default;
        if (!GetIconInfo(hIcon, out iconInfo)) return null;
        IntPtr hbm = iconInfo.hbmColor;
        if (hbm == IntPtr.Zero) hbm = iconInfo.hbmMask; // 单色图标兜底
        try
        {
            BITMAP bm = default;
            if (GetObject(hbm, Marshal.SizeOf<BITMAP>(), ref bm) <= 0) return null;
            int w = bm.bmWidth;
            int h = Math.Abs(bm.bmHeight);
            if (w <= 0 || h <= 0 || w > 512 || h > 512) return null;

            var bi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h, // 负号 = 顶向下，省去手动翻转
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BI_RGB,
            };
            int stride = w * 4;
            byte[] pixels = new byte[stride * h];
            IntPtr dc = GetDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) return null;
            try
            {
                int copied = GetDIBits(dc, hbm, 0, (uint)h, pixels, ref bi, DIB_RGB_COLORS);
                if (copied == 0) return null;
            }
            finally { ReleaseDC(IntPtr.Zero, dc); }

            var bitmap = Bitmap.FromRgbaUnpremultiplied(pixels, new PixelSize(w, h), PixelFormat.Bgra8888);
            return PngCodec.Encode(bitmap);
        }
        finally
        {
            if (iconInfo.hbmColor != IntPtr.Zero) DeleteObject(iconInfo.hbmColor);
            if (iconInfo.hbmMask != IntPtr.Zero) DeleteObject(iconInfo.hbmMask);
        }
    }

    /// <summary>从系统 image list 取 overlay 图标并编码 PNG。</summary>
    static byte[]? OverlayFromSystemImageList(int overlayIndex, int size)
    {
        // SHGFI_OVERLAYINDEX 给出的是 1-based overlay index；IImageList.GetOverlayImage 需 COM 互操作。
        // 这里用更稳的 SHGetImageList + GetOverlayImage 路径，失败返回 null（角标缺失可接受，主图标不受影响）。
        try
        {
            int listIndex = size <= 16 ? 1 : size <= 32 ? 0 : 2;
            Guid iid = IID_IImageList;
            IntPtr imageList = SHGetImageList(listIndex, ref iid, out _);
            if (imageList == IntPtr.Zero) return null;
            try
            {
                var list = (IImageList)Marshal.GetObjectForIUnknown(imageList);
                if (list.GetOverlayImage(overlayIndex, out int image) < 0) return null;
                if (list.GetIcon(image, 1, out IntPtr hIcon) < 0 || hIcon == IntPtr.Zero) return null;
                try { return HIconToPng(hIcon); }
                finally { DestroyIcon(hIcon); }
            }
            finally { Marshal.Release(imageList); }
        }
        catch { return null; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFOW
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    static readonly Guid IID_IImageList = new("46EB5926-582E-4017-9FDF-E8998DAA0940");

    [ComImport, Guid("46EB5926-582E-4017-9FDF-E8998DAA0940"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IImageList
    {
        int Add(IntPtr hbmImage, IntPtr hbmMask, out int pi);
        int ReplaceIcon(int i, IntPtr hicon, out int pi);
        int SetOverlayImage(int iImage, int iOverlay);
        int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);
        int AddMasked(IntPtr hbmImage, int crMask, out int pi);
        int Draw(ref IMAGELISTDRAWPARAMS pimldp);
        int Remove(int i);
        int GetIcon(int i, int flags, out IntPtr picon);
        int GetImageInfo(int i, ref IMAGEINFO pImageInfo);
        int Copy(int iDst, IImageList punkSrc, int iSrc, int uFlags);
        int Merge(int i1, IImageList punk2, int i2, int dx, int dy, ref Guid riid, out IntPtr ppv);
        int Clone(ref Guid riid, out IntPtr ppv);
        int GetImageRect(int i, ref RECT prc);
        int GetIconSize(out int cx, out int cy);
        int SetIconSize(int cx, int cy);
        int GetImageCount(out int pi);
        int SetImageCount(uint uNewCount);
        int SetBkColor(int clrBk, out int pclr);
        int GetBkColor(out int pclr);
        int BeginDrag(int iTrack, int dxHotspot, int dyHotspot);
        int EndDrag();
        int DragEnter(IntPtr hwndLock, int x, int y);
        int DragLeave(IntPtr hwndLock);
        int DragMove(int x, int y);
        int SetDragCursorImage(int iDrag, int dxHotspot, int dyHotspot);
        int DragShowNolock(bool fShow);
        int GetDragImage(ref POINT ppt, ref POINT pptHotspot, ref Guid riid, out IntPtr ppv);
        int GetItemFlags(int i, out int dwFlags);
        int GetOverlayImage(int iOverlay, out int piIndex);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct IMAGELISTDRAWPARAMS { public int cbSize; public IntPtr himl; public int i; public IntPtr hdcDst; public int x; public int y; public int cx; public int cy; public int xBitmap; public int yBitmap; public int rgbBk; public int rgbFg; public int fStyle; public int dwRop; public int fState; public int Frame; public int crEffect; }
    [StructLayout(LayoutKind.Sequential)] struct IMAGEINFO { public IntPtr hbmImage; public IntPtr hbmMask; public int Unused1; public int Unused2; public RECT rcAlpha; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetFileInfoW")]
    static extern IntPtr SHGetFileInfoW(string pszPath, uint dwFileAttributes, ref SHFILEINFOW psfi, uint cbFileInfo, uint uFlags);

    [DllImport("shell32.dll", EntryPoint = "SHGetImageList")]
    static extern IntPtr SHGetImageList(int iImageList, ref Guid riid, out IntPtr ppvObj);

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);
    [DllImport("gdi32.dll")] static extern int GetObject(IntPtr hgdiobj, int cbBuffer, ref BITMAP lpvObject);
    [DllImport("gdi32.dll", SetLastError = true)] static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines, byte[] lpvBits, ref BITMAPINFOHEADER lpbmi, uint uUsage);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
}
