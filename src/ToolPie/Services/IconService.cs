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
            Log.Write("icon extract failed: " + ex.Message);
            return null;
        }
    }

    /// <summary>从系统 256px 图标列表里取文件图标，PNG 落到 outFile。成功返回 true。</summary>
    private static bool ExtractJumbo(string path, string outFile)
    {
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
            Log.Write("lnk resolve failed: " + ex.Message);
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