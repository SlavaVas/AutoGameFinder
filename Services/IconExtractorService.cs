using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Playnite.SDK;
using MediaColor = System.Windows.Media.Color;

namespace AutoGameFinder.Services
{
    public class TileVisualInfo
    {
        public ImageSource Icon { get; set; }
        public ImageSource BannerImage { get; set; }
        public MediaColor AccentColor { get; set; }
    }

    public class IconExtractorService
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private const int PreferredIconSize = 256;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint PrivateExtractIcons(
            string lpszFile,
            int nIconIndex,
            int cxIcon,
            int cyIcon,
            IntPtr[] phicon,
            uint[] piconid,
            uint nIcons,
            uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private static readonly string[] BannerFileCandidates =
        {
            "header.jpg", "header.png", "header.webp",
            "banner.jpg", "banner.png",
            "cover.jpg", "cover.png",
            "splash.jpg", "splash.png",
            "capsule.jpg", "capsule.png"
        };

        private static readonly MediaColor[] FallbackAccentPalette =
        {
            MediaColor.FromRgb(0x38, 0xBD, 0xF8), // Sky cyan
            MediaColor.FromRgb(0xF4, 0x72, 0xB6), // Neon pink
            MediaColor.FromRgb(0xF5, 0x9E, 0x0B), // Warm amber
            MediaColor.FromRgb(0x34, 0xD3, 0x99), // Emerald
            MediaColor.FromRgb(0xA7, 0x8B, 0xFA), // Violet
            MediaColor.FromRgb(0xFB, 0x71, 0x85)  // Coral red
        };

        private readonly ConcurrentDictionary<string, BitmapSource> iconCache =
            new ConcurrentDictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);

        private readonly ConcurrentDictionary<string, ImageSource> bannerCache =
            new ConcurrentDictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        private readonly ConcurrentDictionary<string, MediaColor> accentColorCache =
            new ConcurrentDictionary<string, MediaColor>(StringComparer.OrdinalIgnoreCase);

        private readonly SemaphoreSlim extractionThrottle = new SemaphoreSlim(4, 4);

        public TileVisualInfo GetTileVisualInfo(string exePath, string gameFolderPath, string fallbackKey)
        {
            var icon = GetIconImageSource(exePath);
            var banner = GetLocalBannerImageSource(gameFolderPath);
            var accent = GetAccentColor(exePath, fallbackKey);

            return new TileVisualInfo
            {
                Icon = icon,
                BannerImage = banner,
                AccentColor = accent
            };
        }

        public async Task<TileVisualInfo> GetTileVisualInfoAsync(
            string exePath,
            string gameFolderPath,
            string fallbackKey,
            CancellationToken cancellationToken = default)
        {
            var iconCached = string.IsNullOrWhiteSpace(exePath) || iconCache.ContainsKey(exePath);
            var bannerCached = string.IsNullOrWhiteSpace(gameFolderPath) || bannerCache.ContainsKey(gameFolderPath);

            if (iconCached && bannerCached)
            {
                return GetTileVisualInfo(exePath, gameFolderPath, fallbackKey);
            }

            await extractionThrottle.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                return await Task.Run(
                    () => GetTileVisualInfo(exePath, gameFolderPath, fallbackKey),
                    cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                extractionThrottle.Release();
            }
        }

        public ImageSource GetIconImageSource(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            {
                return null;
            }

            if (iconCache.TryGetValue(exePath, out var cached))
            {
                return cached;
            }

            try
            {
                var bitmapSource = ExtractHighResBitmapSource(exePath, out var accentColor);
                if (bitmapSource == null)
                {
                    return null;
                }

                accentColorCache[exePath] = accentColor;
                iconCache[exePath] = bitmapSource;
                return bitmapSource;
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, $"AutoGameFinder: Failed to extract UI icon from {exePath}");
                return null;
            }
        }

        public MediaColor GetAccentColor(string exePath, string fallbackKey)
        {
            if (!string.IsNullOrWhiteSpace(exePath) && accentColorCache.TryGetValue(exePath, out var cached))
            {
                return cached;
            }

            return GetFallbackColor(fallbackKey ?? exePath ?? string.Empty);
        }

        public string ExtractIconToTempPng(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            {
                return null;
            }

            try
            {
                BitmapSource source;
                if (!iconCache.TryGetValue(exePath, out source) || source == null)
                {
                    source = ExtractHighResBitmapSource(exePath, out var accentColor);
                    if (source != null)
                    {
                        accentColorCache[exePath] = accentColor;
                        iconCache[exePath] = source;
                    }
                }

                if (source == null)
                {
                    return null;
                }

                var tempFile = Path.Combine(Path.GetTempPath(), $"agf_icon_{Guid.NewGuid():N}.png");
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(source));
                using (var fs = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    encoder.Save(fs);
                }
                return tempFile;
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, $"AutoGameFinder: Failed to extract PNG icon from {exePath}");
                return null;
            }
        }

        public void ClearCache()
        {
            iconCache.Clear();
            bannerCache.Clear();
            accentColorCache.Clear();
        }

        private static BitmapSource ExtractHighResBitmapSource(string exePath, out MediaColor accentColor)
        {
            accentColor = GetFallbackColor(exePath);

            IntPtr hIcon = IntPtr.Zero;
            Icon fallbackIcon = null;
            try
            {
                var icons = new IntPtr[1];
                var ids = new uint[1];
                var extracted = PrivateExtractIcons(exePath, 0, PreferredIconSize, PreferredIconSize, icons, ids, 1, 0);
                if (extracted > 0 && icons[0] != IntPtr.Zero)
                {
                    hIcon = icons[0];
                }
                else
                {
                    fallbackIcon = Icon.ExtractAssociatedIcon(exePath);
                    if (fallbackIcon == null)
                    {
                        return null;
                    }
                }

                var handle = hIcon != IntPtr.Zero ? hIcon : fallbackIcon.Handle;
                var interop = Imaging.CreateBitmapSourceFromHIcon(
                    handle,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());

                BitmapSource bgra = interop.Format == PixelFormats.Bgra32
                    ? interop
                    : new FormatConvertedBitmap(interop, PixelFormats.Bgra32, null, 0);

                var width = bgra.PixelWidth;
                var height = bgra.PixelHeight;
                if (width <= 0 || height <= 0)
                {
                    return null;
                }

                var stride = width * 4;
                var pixels = new byte[stride * height];
                bgra.CopyPixels(pixels, stride, 0);

                accentColor = ExtractDominantAccentColor(pixels, width, height, stride, exePath);

                var frozen = BitmapSource.Create(
                    width,
                    height,
                    96,
                    96,
                    PixelFormats.Bgra32,
                    null,
                    pixels,
                    stride);
                frozen.Freeze();
                return frozen;
            }
            finally
            {
                if (hIcon != IntPtr.Zero)
                {
                    DestroyIcon(hIcon);
                }

                fallbackIcon?.Dispose();
            }
        }

        private ImageSource GetLocalBannerImageSource(string gameFolderPath)
        {
            if (string.IsNullOrWhiteSpace(gameFolderPath))
            {
                return null;
            }

            if (bannerCache.TryGetValue(gameFolderPath, out var cached))
            {
                return cached;
            }

            var loaded = TryLoadLocalBanner(gameFolderPath);
            bannerCache[gameFolderPath] = loaded;
            return loaded;
        }

        private static ImageSource TryLoadLocalBanner(string gameFolderPath)
        {
            if (string.IsNullOrWhiteSpace(gameFolderPath) || !Directory.Exists(gameFolderPath))
            {
                return null;
            }

            try
            {
                foreach (var name in BannerFileCandidates)
                {
                    var candidate = Path.Combine(gameFolderPath, name);
                    if (!File.Exists(candidate))
                    {
                        continue;
                    }

                    var bytes = File.ReadAllBytes(candidate);
                    using (var ms = new MemoryStream(bytes))
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.DecodePixelWidth = 192;
                        bmp.StreamSource = ms;
                        bmp.EndInit();
                        bmp.Freeze();
                        return bmp;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, $"AutoGameFinder: Failed to load local banner from {gameFolderPath}");
            }

            return null;
        }

        private static MediaColor ExtractDominantAccentColor(byte[] pixels, int width, int height, int stride, string fallbackKey)
        {
            if (pixels == null || width <= 0 || height <= 0)
            {
                return GetFallbackColor(fallbackKey);
            }

            double weightedR = 0;
            double weightedG = 0;
            double weightedB = 0;
            double totalWeight = 0;

            var stepX = Math.Max(1, width / 24);
            var stepY = Math.Max(1, height / 24);

            for (var y = 0; y < height; y += stepY)
            {
                var rowOffset = y * stride;
                for (var x = 0; x < width; x += stepX)
                {
                    var pxOffset = rowOffset + (x * 4);
                    var pxB = pixels[pxOffset];
                    var pxG = pixels[pxOffset + 1];
                    var pxR = pixels[pxOffset + 2];
                    var pxA = pixels[pxOffset + 3];

                    if (pxA < 140)
                    {
                        continue;
                    }

                    var max = Math.Max(pxR, Math.Max(pxG, pxB));
                    var min = Math.Min(pxR, Math.Min(pxG, pxB));
                    var delta = max - min;
                    var brightness = max / 255.0;
                    var saturation = max == 0 ? 0.0 : delta / (double)max;

                    // Skip near-black, near-white, or washed-out gray pixels
                    if (brightness < 0.22 || saturation < 0.24)
                    {
                        continue;
                    }

                    var weight = saturation * saturation * (0.4 + brightness * 0.6);
                    weightedR += pxR * weight;
                    weightedG += pxG * weight;
                    weightedB += pxB * weight;
                    totalWeight += weight;
                }
            }

            if (totalWeight < 0.5)
            {
                return GetFallbackColor(fallbackKey);
            }

            var r = (byte)Math.Min(255, Math.Max(0, (int)Math.Round(weightedR / totalWeight)));
            var g = (byte)Math.Min(255, Math.Max(0, (int)Math.Round(weightedG / totalWeight)));
            var b = (byte)Math.Min(255, Math.Max(0, (int)Math.Round(weightedB / totalWeight)));

            // Boost luminosity slightly so neon border is always visible on dark glass
            var boostMax = Math.Max(r, Math.Max(g, b));
            if (boostMax > 0 && boostMax < 210)
            {
                var factor = 220.0 / boostMax;
                r = (byte)Math.Min(255, (int)(r * factor));
                g = (byte)Math.Min(255, (int)(g * factor));
                b = (byte)Math.Min(255, (int)(b * factor));
            }

            return MediaColor.FromRgb(r, g, b);
        }

        private static MediaColor GetFallbackColor(string key)
        {
            var hash = (key ?? string.Empty).Aggregate(17, (acc, ch) => unchecked(acc * 31 + char.ToLowerInvariant(ch)));
            var index = Math.Abs(hash) % FallbackAccentPalette.Length;
            return FallbackAccentPalette[index];
        }
    }
}
