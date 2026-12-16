using System;
using System.Collections.Concurrent;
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
/// 写盘不再依赖 System.Drawing：把像素读出来用自带 Png 编码器落盘。
/// </summary>
public static class IconService
{
    public static string CacheDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ToolPie", "icons");

    /// <summary>缓存布局版本：图标提取源优先级变更（如 .lnk 改为优先自定义 IconLocation）时必须 +1，
    /// 让既有缓存文件的命名对不上 → 下次启动整批重提，避免旧图标残留（缓存键 = 源路径哈希，不含提取逻辑）。</summary>
    private const int CacheLayoutVersion = 4;

    /// <summary>path → 惰性解析的图标缓存文件（含失败缓存为 null，避免重复提取）。
    /// 用 Lazy(ExecutionAndPublication) 保证同一路径同时只有一次提取/写盘：预热与延迟加载
    /// 可能并发命中同一路径，裸 GetOrAdd 的工厂可并发执行 → 两个线程写同一 PNG 冲突。</summary>
    private static readonly ConcurrentDictionary<string, Lazy<string?>> CachePlans = new();

    /// <summary>缓存文件 → 已解码位图：cell 反复重建时避免每次重新解码磁盘 PNG。</summary>
    private static readonly ConcurrentDictionary<string, BitmapImage> ImageCache = new();

    public static string? GetCachedIconPath(string path)
        => CachePlans.GetOrAdd(path,
                p => new Lazy<string?>(() => ExtractAndCache(p), LazyThreadSafetyMode.ExecutionAndPublication))
            .Value;

    private static string? ExtractAndCache(string path)
    {
        try
        {
            Directory.CreateDirectory(CacheDir);
            if (CachedFile(path) != null) return CachedFile(path);
            // 缓存未命中：这次真正去提取，缓存文件名与 CachedFile 同一规则
            var file = CachePath(path);

            var full = Path.GetFullPath(path.Replace('/', '\\'));

            // 图标源候选按「桌面 Explorer 的展示优先级」排列：
            //   .lnk → 自定义 IconLocation（桌面显示的就是它）→ 目标程序（递归）→ .lnk 本体兜底；
            //   普通 exe 只有一个候选（自己）。逐个尝试，首个成功的写盘。
            var sources = IconSourcesFor(full);
            foreach (var src in sources)
            {
                if (ExtractJumbo(src, file))
                {
                    Log.Info($"icon cached: '{full}' -> {Path.GetFileName(file)} (src={src})");
                    return file;
                }
            }

            // 全部候选都失败过（可能是瞬时故障）：不写失败缓存，交给调用方走字母占位 + 延迟重试
            Log.Warn($"icon extract exhausted: '{full}' candidates={sources.Count}");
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

        // hIcon 归图片列表所有，不能 DestroyIcon
        return TrySaveIconPng(hIcon, outFile);
    }

    /// <summary>hIcon → 位图像素 → PNG。ICONINFO 拆出颜色位图后走 DIB 像素读取，
    /// 无 alpha 的（单色/老式图标）用 AND mask 合成透明区。</summary>
    private static bool TrySaveIconPng(IntPtr hIcon, string outFile)
    {
        if (!GetIconInfo(hIcon, out var ico)) return false;
        try
        {
            if (ico.hbmColor != IntPtr.Zero
                && TryReadHbmPixels(ico.hbmColor, out var w, out var h, out var bgra))
            {
                // 32bpp 带 alpha 的图标直接写
                if (HasRealAlpha(bgra))
                {
                    CropTransparency(ref bgra, ref w, ref h);
                    Png.Save(outFile, w, h, bgra);
                    return true;
                }
                // 全透明 = 颜色图无 alpha（单色图标），用 AND mask 决定 alpha
                if (ico.hbmMask != IntPtr.Zero && ApplyAndMask(bgra, w, h, ico.hbmMask))
                {
                    CropTransparency(ref bgra, ref w, ref h);
                    Png.Save(outFile, w, h, bgra);
                    return true;
                }
            }
            return false;
        }
        catch (Exception ex)
        {
            Log.Error("icon png save failed: " + ex.Message);
            return false;
        }
        finally
        {
            if (ico.hbmColor != IntPtr.Zero) DeleteObject(ico.hbmColor);
            if (ico.hbmMask != IntPtr.Zero) DeleteObject(ico.hbmMask);
        }
    }

    /// <summary>IShellItemImageFactory 提取 256×256 高清图标（资源管理器同款路径）。</summary>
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
                // FromHbitmap 会丢掉 HBITMAP 的 alpha → 透明区变纯黑。GetDIBits 读原始
                // 32bpp BGRA（top-down），保留 alpha 后交给 PNG 编码器落盘。
                if (!TryReadHbmPixels(hbm, out var w, out var h, out var bgra)) return false;
                CropTransparency(ref bgra, ref w, ref h);
                Png.Save(outFile, w, h, bgra);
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

    /// <summary>GetDIBits 以 32bpp top-down 读 HBITMAP 的原始 BGRA 像素。</summary>
    private static bool TryReadHbmPixels(IntPtr hbm, out int w, out int h, out byte[] bgra)
    {
        w = h = 0;
        bgra = Array.Empty<byte>();
        var bm = new BITMAP();
        if (GetObject(hbm, Marshal.SizeOf<BITMAP>(), out bm) == 0 || bm.bmWidth <= 0 || bm.bmHeight <= 0)
            return false;

        w = bm.bmWidth;
        h = bm.bmHeight;
        var bi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h,   // 负数 = top-down，与输出字节序一致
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
        if (read <= 0) return false;

        bgra = pixels;
        return true;
    }

    private static bool HasRealAlpha(byte[] bgra)
    {
        for (var i = 3; i < bgra.Length; i += 4)
            if (bgra[i] != 0) return true;
        return false;
    }

    /// <summary>用 AND mask（1bpp）把全透明的图像合成出 alpha：mask 位为 1 处透明，
    /// 其余保持原色（单色图标 mask 之外即前景，alpha 抬到不透明）。</summary>
    private static bool ApplyAndMask(byte[] bgra, int w, int h, IntPtr hbmMask)
    {
        var rowBytes = ((w + 31) / 32) * 4;
        var mask = new byte[rowBytes * h];
        var bi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h,
                biPlanes = 1,
                biBitCount = 1,
                biCompression = 0,
            },
        };
        var dc = GetDC(IntPtr.Zero);
        int read;
        try
        {
            read = GetDIBits(dc, hbmMask, 0, (uint)h, mask, ref bi, 0);
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, dc);
        }
        if (read <= 0) return false;

        for (var y = 0; y < h; y++)
        {
            var src = y * rowBytes;
            for (var x = 0; x < w; x++)
            {
                var on = (mask[src + x / 8] >> (7 - (x % 8))) & 1;
                var idx = (y * w + x) * 4 + 3;
                if (on == 1) bgra[idx] = 0;
                else if (bgra[idx] == 0) bgra[idx] = 255;
            }
        }
        return true;
    }

    /// <summary>图标源候选链（按桌面 Explorer 的展示优先级排列，逐个尝试，首个提取成功的写盘）：
    /// .lnk → 自定义 IconLocation（桌面显示的图标就是它）→ 目标程序（递归）→ .lnk 本体兜底；
    /// 普通 exe/其他文件只有自己一个候选。
    /// 注意：不用缓存去重（候选可能相同），提取成功与否由 ExtractJumbo 判。</summary>
    private static List<string> IconSourcesFor(string full)
    {
        if (!string.Equals(Path.GetExtension(full), ".lnk", StringComparison.OrdinalIgnoreCase))
            return new List<string> { full };

        var sources = new List<string>(3);

        // 1. 快捷方式自定义图标：资源管理器桌面图标直接显示它（如 `...\TCLS\client.exe,0`）
        var customIcon = ReadLnkIconLocation(full);
        if (customIcon != null) sources.Add(customIcon);

        // 2. 目标程序自身图标（递归解析，最多 3 层；.lnk 套 .lnk 时取最内层真实程序）
        var target = ResolveLnkTarget(full);
        if (target != null) sources.Add(target);

        // 3. .lnk 本体兜底（自定义图标与目标都提取失败时，UI 不至于空白）
        sources.Add(full);
        return sources;
    }

    /// <summary>裁剪透明留白：很多图标把内容画在 256×256 画布正中央，四周留透明/淡辉光（如 LOL
    /// client.exe 内容是 45×48，但画布四边布满 alpha≤96 的长尾辉光——阈值太低会把包围盒撑满画布
    /// 导致漏裁）。裁剪阈值取 ≥96（主体像素几乎都全不透明；抗锯齿/柔边是贴体的低 alpha 一层，
    /// 用后加的边距兜住），只裁真正不可见的透明/微光区域；已几乎贴满画布的直接跳过不损像素。
    /// 单色图标（无 alpha）不受影响（ApplyAndMask 后 alpha 已还原）。</summary>
    private static void CropTransparency(ref byte[] bgra, ref int w, ref int h)
    {
        const int alphaCut = 96;   // 视为此乘下不可见的低 alpha
        int minX = w, minY = h, maxX = -1, maxY = -1;
        for (var y = 0; y < h; y++)
        {
            var row = y * w * 4;
            for (var x = 0; x < w; x++)
            {
                if (bgra[row + x * 4 + 3] < alphaCut) continue;   // 透明/微光像素忽略
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        }
        if (maxX < 0 || minX > maxX || minY > maxY) return;   // 全透明：无内容可裁

        // 内容已几乎占满画布（≥95% 宽高）：不裁，避免误伤像素
        var cw = maxX - minX + 1;
        var ch = maxY - minY + 1;
        if ((double)cw / w >= 0.95 || (double)ch / h >= 0.95) return;

        // 四周各留一点边距，图标不顶住格子边缘（内容小则相对多留，兜住贴体柔边）
        var padX = Math.Max(3, (int)(cw * 0.05));
        var padY = Math.Max(3, (int)(ch * 0.05));
        var x0 = Math.Max(0, minX - padX);
        var y0 = Math.Max(0, minY - padY);
        var x1 = Math.Min(w - 1, maxX + padX);
        var y1 = Math.Min(h - 1, maxY + padY);

        var nw = x1 - x0 + 1;
        var nh = y1 - y0 + 1;
        if (nw >= w || nh >= h || nw <= 0 || nh <= 0) return;

        var cropped = new byte[nw * nh * 4];
        for (var y = 0; y < nh; y++)
            Buffer.BlockCopy(bgra, ((y0 + y) * w + x0) * 4, cropped, y * nw * 4, nw * 4);

        bgra = cropped;
        w = nw;
        h = nh;
        Log.Info($"icon cropped to {w}x{h}");
    }

    /// <summary>解析 .lnk 的目标程序路径（最多递归 3 层，防快捷方式套快捷方式）。
    /// 供图标提取与「本机已安装程序」枚举共用。</summary>
    internal static string? ResolveLnkTarget(string lnkPath, int depth = 0)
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

    /// <summary>读快捷方式的 IconLocation（如 `C:\path\app.exe,0`）。
    /// 返回 null 表示没写自定义图标。</summary>
    private static string? ReadLnkIconLocation(string lnkPath)
    {
        try
        {
            var link = (IShellLinkW)new ShellLink();
            ((IPersistFile)link).Load(lnkPath, 0);

            var sb = new StringBuilder(1024);
            link.GetIconLocation(sb, sb.Capacity, out _);
            Marshal.FinalReleaseComObject(link);

            var icon = sb.ToString();
            if (string.IsNullOrWhiteSpace(icon)) return null;

            // 逗号后跟图标索引（,0）→ 去掉只留路径；索引无所谓，提取时统一取最佳图标
            var idx = icon.LastIndexOf(',');
            if (idx > 0) icon = icon[..idx];
            return string.IsNullOrWhiteSpace(icon) ? null : icon;
        }
        catch (Exception ex)
        {
            Log.Error("lnk icon location failed: " + ex.Message);
            return null;
        }
    }

    /// <summary>仅当图标 PNG 已缓存在盘上时返回解码位图——绝不触发现场提取（UI 线程快路径）。
    /// 缓存缺失返回 null，由面板先显示字母占位符、再走后台补齐（Prewarm/延迟加载）。</summary>
    public static BitmapImage? GetCachedBitmap(string path)
    {
        var file = CachedFile(path);
        return file == null ? null : DecodeBitmap(file);
    }

    /// <summary>后台线程预热一组路径的图标提取/写盘，不阻塞 UI。
    /// 幂等 + 并发安全（PathCache 防重复提取）；单条失败不影响其余。</summary>
    public static void Prewarm(IEnumerable<string> paths)
    {
        _ = Task.Run(() =>
        {
            foreach (var p in paths)
            {
                try { GetCachedIconPath(p); }
                catch { /* 单条失败已内部记录，继续其余 */ }
            }
        });
    }

    private static string CachePath(string path)
        => Path.Combine(CacheDir, "j" + CacheLayoutVersion + "-" + Sha1(path)[..16] + ".png");

    private static string? CachedFile(string path)
    {
        var file = CachePath(path);
        if (!File.Exists(file)) return null;
        // 结构校验：并发/中断写入可能留下「存在但损坏」的半截文件——BitmapImage 对坏文件是静默加载失败，
        // 快路径会拿到一个永远渲染不出来的图（此前极难排查，表现为某格一直空白无兜底）。
        // 发现坏文件直接删掉，让后续调用重新提取（本次返回 null → 走占位 + 后台补齐）。
        if (!IsValidPng(file))
        {
            Log.Warn("icon cache invalid, will re-extract: " + Path.GetFileName(file));
            try { File.Delete(file); } catch { /* 删除失败留给下次 */ }
            return null;
        }
        return file;
    }

    /// <summary>仅判 PNG 骨架：8 字节签名 + 末块类型为 IEND。足够拦截「截断/写坏」的半截文件。</summary>
    private static bool IsValidPng(string file)
    {
        try
        {
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length < 32) return false;
            var magic = new byte[8];
            fs.ReadExactly(magic);
            if (magic[0] != 0x89 || magic[1] != 0x50 || magic[2] != 0x4E || magic[3] != 0x47) return false;
            // 末块 = [长度4][类型4][数据][CRC4]，IEND 数据为空 → 文件尾部 8 字节是 "IEND" + CRC
            fs.Seek(-8, SeekOrigin.End);
            var tail = new byte[8];
            fs.ReadExactly(tail);
            return tail[0] == 0x49 && tail[1] == 0x45 && tail[2] == 0x4E && tail[3] == 0x44;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>无效化某个路径的图标缓存（删除坏/旧文件 + 清解析计划），用于解码失败后强制重新提取。</summary>
    public static void InvalidateCache(string path)
    {
        CachePlans.TryRemove(path, out _);
        var file = CachePath(path);
        ImageCache.TryRemove(file, out _);
        if (File.Exists(file))
        {
            try { File.Delete(file); } catch { /* 删除失败留给下次提取覆盖 */ }
        }
    }

    private static BitmapImage? DecodeBitmap(string file)
    {
        if (ImageCache.TryGetValue(file, out var cached)) return cached;
        try
        {
            var img = new BitmapImage(new Uri(file));
            ImageCache[file] = img;   // 同一缓存文件只解码一次，多格共享
            return img;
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