using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.UI.Xaml.Media.Imaging;
using static ToolPie.Native.Win32;

namespace ToolPie.Services;

/// <summary>
/// 提取应用/快捷方式图标并缓存为 PNG。
/// 用系统的 256px 图标列表（SHImageList）而不是 SHGFI_LARGEICON 的 32px，
/// 面板里图标拉大后才不会发糊；.lnk 先解析出目标程序的路径，
/// 拿目标程序自身的图标，避免快捷方式叠加图标带出左下角小箭头。
/// </summary>
public static class IconService
{
    public static string CacheDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ToolPie", "icons");

    public static string? GetCachedIconPath(string path)
    {
        try
        {
            Directory.CreateDirectory(CacheDir);
            // 缓存文件名带 "j" 前缀标识 256px 版，避开旧 32px 缓存
            var file = Path.Combine(CacheDir, "j" + Sha1(path)[..16] + ".png");
            if (File.Exists(file)) return file;

            var full = Path.GetFullPath(path.Replace('/', '\\'));

            // 快捷方式：先解析目标，用它自己的图标（不叠加系统小箭头）
            var iconSource = full;
            if (string.Equals(Path.GetExtension(full), ".lnk", StringComparison.OrdinalIgnoreCase))
            {
                var target = ResolveLnkTarget(full);
                if (target != null) iconSource = target;
            }

            var ok = ExtractJumbo(iconSource, file)
                     || (iconSource != full && ExtractJumbo(full, file));
            if (ok)
            {
                Log.Write($"icon cached: '{full}' -> {Path.GetFileName(file)}");
                return file;
            }

            return null;
        }
        catch (Exception ex)
        {
            Log.Error("icon extract failed: " + ex.Message);
            return null;
        }
    }

    /// <summary>提取 256px 图标：优先 IShellItemImageFactory（官方口径，资源管理器同款），
    /// 失败再回退系统图片列表 32px（不糊但清晰度有限，至少不会空白）。</summary>
    private static bool ExtractJumbo(string path, string outFile)
    {
        if (TryShellItemIcon(path, outFile)) return true;

        var info = new SHFILEINFO { szDisplayName = "", szTypeName = "" };
        var size = Marshal.SizeOf<SHFILEINFO>();

        // 先拿系统图片列表里的索引（不直接要 hIcon，32px 会糊）
        var res = SHGetFileInfo(path, 0, ref info, size, SHGFI_SYSICONINDEX | SHGFI_LARGEICON);
        if (res == IntPtr.Zero || info.iIcon < 0) return false;

        var riid = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"); // IID_IImageList
        if (SHGetImageList(SHIL_JUMBO, ref riid, out var list) != 0 || list == null) return false;

        list.GetIcon(info.iIcon, ILD_TRANSPARENT, out var hIcon);
        if (hIcon == IntPtr.Zero) return false;

        // hIcon 归图片列表所有，不能 DestroyIcon；Clone 一份自有的再落盘
        using (var icon = (System.Drawing.Icon)System.Drawing.Icon.FromHandle(hIcon).Clone())
        using (var bmp = icon.ToBitmap())
        {
            bmp.Save(outFile, System.Drawing.Imaging.ImageFormat.Png);
        }
        return true;
    }

    /// <summary>
    /// 用 IShellItemImageFactory 取 256×256 高清图标（资源管理器提取图标的官方路径）。
    /// 旧方案（SHGFI_LARGEICON 索引 + SHIL_JUMBO）的 32px 列表索引与 256px 列表经常对不上，
    /// 对 256 尺寸图标会拿到空白 hIcon——这个接口直接从 shell item 出 256px HBITMAP，索引天然正确。
    /// </summary>
    private static bool TryShellItemIcon(string path, string outFile)
    {
        try
        {
            var iid = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"); // IID_IShellItemImageFactory
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var factory) != 0 || factory == null)
                return false;

var hbm = IntPtr.Zero;
            var hr = factory.GetImage(new POINT { X = 256, Y = 256 }, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out hbm);
            Marshal.ReleaseComObject(factory);
            if (hr != 0 || hbm == IntPtr.Zero) return false;

            try
            {
                // FromHbitmap 会丢掉 HBITMAP 的 alpha → 透明区变纯黑（图标黑边的根因）。
                // 用 GetDIBits 读原始 32bpp BGRA（top-down），逐字节搬进 ARGB 位图，保住 alpha。
                using (var bmp = BitmapFromHbmAlpha(hbm))
                    bmp.Save(outFile, System.Drawing.Imaging.ImageFormat.Png);
                return true;
            }
            finally
            {
                DeleteObject(hbm);
            }
        }
        catch (Exception ex)
        {
            Log.Error("shell item icon failed: " + ex.Message);
            return false;
        }
    }

    /// <summary>从 HBITMAP 读取带 alpha 的 32bpp 像素，返回 System.Drawing.Bitmap。</summary>
    private static System.Drawing.Bitmap BitmapFromHbmAlpha(IntPtr hbm)
    {
        var bm = new BITMAP();
        if (GetObject(hbm, Marshal.SizeOf<BITMAP>(), out bm) == 0 || bm.bmWidth <= 0 || bm.bmHeight <= 0)
            return System.Drawing.Bitmap.FromHbitmap(hbm);

        var w = bm.bmWidth;
        var h = bm.bmHeight;
        var bi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h,   // 负数 = top-down，行序与 GDI+ LockBits 一致
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0, // BI_RGB
            },
        };
        var pixels = new byte[w * h * 4];
        var dc = GetDC(IntPtr.Zero);
        int read;
        try
        {
            read = GetDIBits(dc, hbm, 0, (uint)h, pixels, ref bi, 0);
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, dc);
        }
        if (read <= 0) return System.Drawing.Bitmap.FromHbitmap(hbm);

        var result = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var data = result.LockBits(
            new System.Drawing.Rectangle(0, 0, w, h),
            System.Drawing.Imaging.ImageLockMode.WriteOnly,
            System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            // DIB 32bpp 是 BGRA，与 Format32bppArgb 在内存中的字节序相同，直接拷贝
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        }
        finally
        {
            result.UnlockBits(data);
        }
        return result;
    }

    /// <summary>解析 .lnk 的目标路径（最多递归 3 层，防快捷方式套快捷方式）。</summary>
    private static string? ResolveLnkTarget(string lnkPath, int depth = 0)
    {
        if (depth > 3) return null;
        try
        {
            var link = (IShellLinkW)new ShellLink();
            ((IPersistFile)link).Load(lnkPath, 0);

            var sb = new StringBuilder(1024);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, SLGP_RAWPATH);
            Marshal.FinalReleaseComObject(link);

            var target = sb.ToString();
            if (string.IsNullOrWhiteSpace(target)) return null;

            if (string.Equals(Path.GetExtension(target), ".lnk", StringComparison.OrdinalIgnoreCase))
                return ResolveLnkTarget(target, depth + 1) ?? target;

            return target;
        }
        catch (Exception ex)
        {
            Log.Error("lnk resolve failed: " + ex.Message);
            return null;
        }
    }

    public static BitmapImage? GetBitmap(string path)
    {
        var file = GetCachedIconPath(path);
        if (file == null) return null;
        try
        {
            return new BitmapImage(new Uri(file));
        }
        catch
        {
            return null;
        }
    }

    private static string Sha1(string input)
    {
        var bytes = SHA1.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}