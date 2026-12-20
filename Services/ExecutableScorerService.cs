using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AutoGameFinder.Models;

namespace AutoGameFinder.Services
{
    public class ExecutableScorerService
    {
        private static readonly HashSet<string> BlacklistedFolderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "_CommonRedist",
            "Redist",
            "Redistributables",
            "DirectX",
            "DotNet",
            "VCRedist",
            "Support",
            "Installers",
            "__Installer",
            "Prerequisites",
            "EasyAntiCheat",
            "EasyAntiCheat_EOS",
            "BattlEye",
            "ModTools",
            "SDK",
            "Docs",
            "Manual",
            "Manuals",
            "Bonus",
            "Soundtrack",
            "OST",
            "Artbook",
            "Extras",
            "Goodies",
            "DevTools"
        };

        private static readonly Regex BlacklistedFolderPattern = new Regex(
            @"^(?:crashreport.*|redist.*|vcredist.*|directx.*|dotnet.*|__installer)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly string[] HardBlacklistedExePatterns =
        {
            // Installers & uninstallers
            "unins*.exe",
            "uninstall*.exe",
            "setup*.exe",
            "install*.exe",
            "isxdl*.exe",
            "msiexec*.exe",
            "quicksfv*.exe",
            "sfv*.exe",
            "md5*.exe",
            "verify*.exe",
            // Redistributables & runtimes
            "vcredist*.exe",
            "vc_redist*.exe",
            "dxsetup*.exe",
            "dxwebsetup*.exe",
            "dotnet*.exe",
            "ndp*.exe",
            "oalinst*.exe",
            "physx*.exe",
            "ue4prereq*.exe",
            "ueprereq*.exe",
            "redist*.exe",
            "xnafx*.exe",
            "openal*.exe",
            // Crash handlers, updaters, helpers, anti-cheat
            "unitycrashhandler*.exe",
            "crashreport*.exe",
            "crashhandler*.exe",
            "crashsender*.exe",
            "crashdump*.exe",
            "bugreport*.exe",
            "sendreport*.exe",
            "updater*.exe",
            "autoupdate*.exe",
            "patcher*.exe",
            "cefprocess*.exe",
            "cefsharp*.exe",
            "subprocess*.exe",
            "helper*.exe",
            "qtwebengineprocess.exe",
            "zfgamebrowser.exe",
            "eac_*.exe",
            "easyanticheat*.exe",
            "beservice*.exe",
            "bedaisy*.exe",
            "battleye*.exe",
            "createdump.exe",
            "7z*.exe",
            "unrar*.exe"
        };

        private static readonly Dictionary<string, int> PenaltyKeywords = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { "launcher", -20 },
            { "config", -45 },
            { "configure", -45 },
            { "settings", -45 },
            { "setup", -50 },
            { "benchmark", -45 },
            { "server", -50 },
            { "dedicated", -50 },
            { "editor", -45 },
            { "tool", -40 },
            { "modmanager", -40 },
            { "modloader", -35 },
            { "console", -35 },
            { "debug", -35 },
            { "test", -40 },
            { "diagnostic", -45 },
            { "register", -45 },
            { "activation", -45 },
            { "manual", -45 },
            { "readme", -45 }
        };

        private static readonly Regex HardBlacklistedExeRegex = BuildWildcardUnionRegex(HardBlacklistedExePatterns);

        public bool IsBlacklistedSubfolder(string folderName)
        {
            if (string.IsNullOrWhiteSpace(folderName))
            {
                return false;
            }

            return BlacklistedFolderNames.Contains(folderName) || BlacklistedFolderPattern.IsMatch(folderName);
        }

        public List<ExecutableCandidate> ScoreCandidates(
            string gameFolderPath,
            IEnumerable<string> exeFilePaths,
            IReadOnlyCollection<string> customBlacklist = null,
            IReadOnlyCollection<string> customWhitelist = null,
            bool inspectPeMetadata = true,
            bool checkIcon = true)
        {
            var customBlacklistRegex = customBlacklist != null && customBlacklist.Count > 0
                ? BuildWildcardUnionRegex(customBlacklist)
                : null;
            var customWhitelistRegex = customWhitelist != null && customWhitelist.Count > 0
                ? BuildWildcardUnionRegex(customWhitelist)
                : null;

            var folderName = Path.GetFileName(gameFolderPath.TrimEnd('\\', '/')) ?? string.Empty;
            var cleanedFolderName = GameNameCleaner.Clean(folderName);

            var rawPaths = exeFilePaths?.ToList() ?? new List<string>();
            var filteredPaths = new List<string>();

            // Stage 1: Hard Blacklist
            foreach (var exePath in rawPaths)
            {
                if (IsPathInBlacklistedSubfolder(gameFolderPath, exePath))
                {
                    continue;
                }

                var fileName = Path.GetFileName(exePath);
                if (string.IsNullOrEmpty(fileName))
                {
                    continue;
                }

                bool isWhitelisted = customWhitelistRegex != null && customWhitelistRegex.IsMatch(fileName);
                if (!isWhitelisted)
                {
                    if (HardBlacklistedExeRegex.IsMatch(fileName))
                    {
                        continue;
                    }

                    if (customBlacklistRegex != null && customBlacklistRegex.IsMatch(fileName))
                    {
                        continue;
                    }
                }

                filteredPaths.Add(exePath);
            }

            if (filteredPaths.Count == 0)
            {
                return new List<ExecutableCandidate>();
            }

            // Pre-compute architecture siblings & max file size for relative scoring
            bool has64BitCandidate = filteredPaths.Any(p => Is64BitName(Path.GetFileNameWithoutExtension(p)));
            long maxFileSize = 0;
            var fileInfos = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);

            foreach (var path in filteredPaths)
            {
                try
                {
                    var fi = new FileInfo(path);
                    fileInfos[path] = fi;
                    if (fi.Exists && fi.Length > maxFileSize)
                    {
                        maxFileSize = fi.Length;
                    }
                }
                catch
                {
                    // Ignore inaccessible file metadata
                }
            }

            var results = new List<ExecutableCandidate>();

            foreach (var exePath in filteredPaths)
            {
                var fileName = Path.GetFileName(exePath);
                var fileNameNoExt = Path.GetFileNameWithoutExtension(exePath) ?? string.Empty;
                var relativePath = GetRelativePath(gameFolderPath, exePath);
                var reasons = new List<string>();
                int score = 0;

                bool isWhitelisted = customWhitelistRegex != null && customWhitelistRegex.IsMatch(fileName);
                if (isWhitelisted)
                {
                    score += 70;
                    reasons.Add("+70 whitelist");
                }

                // Stage 2: PE Metadata analysis
                string companyName = string.Empty;
                string productName = string.Empty;
                string fileDescription = string.Empty;

                if (inspectPeMetadata && File.Exists(exePath))
                {
                    try
                    {
                        var vi = FileVersionInfo.GetVersionInfo(exePath);
                        companyName = (vi.CompanyName ?? string.Empty).Trim();
                        productName = (vi.ProductName ?? string.Empty).Trim();
                        fileDescription = (vi.FileDescription ?? string.Empty).Trim();

                        if (!isWhitelisted && IsBlacklistedPeMetadata(fileName, companyName, productName, fileDescription))
                        {
                            continue;
                        }

                        var metaBonus = ScorePeMetadataMatch(folderName, cleanedFolderName, productName, fileDescription);
                        if (metaBonus > 0)
                        {
                            score += metaBonus;
                            reasons.Add($"+{metaBonus} PE match");
                        }
                    }
                    catch
                    {
                        // Ignore unreadable PE headers
                    }
                }

                // Stage 3a: Name match against game folder
                var nameScore = ScoreNameMatch(fileNameNoExt, folderName, cleanedFolderName);
                if (nameScore > 0)
                {
                    score += nameScore;
                    reasons.Add($"+{nameScore} name");
                }

                // Stage 3b: Engine patterns
                var engineScore = ScoreEnginePattern(gameFolderPath, exePath, relativePath, fileNameNoExt);
                if (engineScore > 0)
                {
                    score += engineScore;
                    reasons.Add($"+{engineScore} engine");
                }

                // Stage 3c: Directory depth
                var depth = GetRelativeDepth(relativePath);
                bool isUnrealShipping = IsUnrealShippingPath(relativePath);
                if (depth == 0)
                {
                    score += 25;
                    reasons.Add("+25 root");
                }
                else if (depth == 1 && IsCommonBinSubfolder(relativePath))
                {
                    score += 10;
                    reasons.Add("+10 bin");
                }
                else if (depth >= 3 && !isUnrealShipping)
                {
                    score -= 10;
                    reasons.Add("-10 deep");
                }

                // Stage 3d: Architecture preference
                if (Is64BitName(fileNameNoExt))
                {
                    score += 10;
                    reasons.Add("+10 x64");
                }
                else if (has64BitCandidate && Is32BitName(fileNameNoExt))
                {
                    score -= 10;
                    reasons.Add("-10 x86");
                }

                // Stage 3e: File size
                long fileSize = 0;
                DateTime creationTime = DateTime.MinValue;
                if (fileInfos.TryGetValue(exePath, out var info) && info.Exists)
                {
                    fileSize = info.Length;
                    creationTime = info.CreationTime;

                    if (fileSize >= 500 * 1024)
                    {
                        score += 15;
                        reasons.Add("+15 size");
                    }
                    else if (fileSize < 100 * 1024 && maxFileSize >= 500 * 1024)
                    {
                        score -= 15;
                        reasons.Add("-15 tiny");
                    }
                }

                // Stage 3f: Icon presence
                bool hasIcon = false;
                if (checkIcon && File.Exists(exePath))
                {
                    hasIcon = HasEmbeddedIcon(exePath);
                    if (hasIcon)
                    {
                        score += 10;
                        reasons.Add("+10 icon");
                    }
                }

                // Stage 3g: Auxiliary utility penalties
                var penalty = ScoreAuxiliaryPenalties(fileNameNoExt);
                if (penalty < 0)
                {
                    score += penalty;
                    reasons.Add($"{penalty} utility");
                }

                results.Add(new ExecutableCandidate
                {
                    FullPath = exePath,
                    RelativePath = relativePath,
                    FileName = fileName,
                    Score = score,
                    FileSizeBytes = fileSize,
                    CreationTime = creationTime,
                    CompanyName = companyName,
                    ProductName = productName,
                    FileDescription = fileDescription,
                    HasIcon = hasIcon,
                    ScoreSummary = string.Join(", ", reasons)
                });
            }

            return results
                .OrderByDescending(c => c.Score)
                .ThenBy(c => GetRelativeDepth(c.RelativePath))
                .ThenByDescending(c => c.FileSizeBytes)
                .ThenBy(c => c.FileName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private bool IsPathInBlacklistedSubfolder(string gameFolderPath, string exePath)
        {
            var relative = GetRelativePath(gameFolderPath, exePath);
            var segments = relative.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            // Exclude filename itself (last segment)
            for (int i = 0; i < segments.Length - 1; i++)
            {
                if (IsBlacklistedSubfolder(segments[i]))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsBlacklistedPeMetadata(string fileName, string company, string product, string description)
        {
            var combined = $"{company} {product} {description}".ToLowerInvariant();
            var lowerCompany = company.ToLowerInvariant();
            var lowerFile = fileName.ToLowerInvariant();

            if (combined.Contains("inno setup") ||
                combined.Contains("nullsoft") ||
                combined.Contains("installshield") ||
                combined.Contains("7-zip") ||
                combined.Contains("winrar") ||
                combined.Contains("easy anti-cheat") ||
                combined.Contains("easyanticheat") ||
                combined.Contains("battleye"))
            {
                return true;
            }

            if (lowerCompany.Contains("microsoft") &&
                (combined.Contains("visual c++") ||
                 combined.Contains("directx") ||
                 combined.Contains(".net") ||
                 combined.Contains("redistributable") ||
                 combined.Contains("edge") ||
                 combined.Contains("webview")))
            {
                return true;
            }

            if (lowerCompany.Contains("epic games") &&
                (combined.Contains("crashreport") || combined.Contains("crash report") || combined.Contains("prereq") || lowerFile.Contains("crash")))
            {
                return true;
            }

            if (lowerCompany.Contains("unity technologies") &&
                (combined.Contains("crash") || lowerFile.Contains("crash")))
            {
                return true;
            }

            return false;
        }

        private static int ScorePeMetadataMatch(string folderName, string cleanedFolderName, string productName, string fileDescription)
        {
            var targetNorm = NormalizeAlphaNum(cleanedFolderName);
            if (targetNorm.Length < 3)
            {
                targetNorm = NormalizeAlphaNum(folderName);
            }
            if (targetNorm.Length < 3)
            {
                return 0;
            }

            var prodNorm = NormalizeAlphaNum(productName);
            var descNorm = NormalizeAlphaNum(fileDescription);

            if (!string.IsNullOrEmpty(prodNorm) && (prodNorm == targetNorm || prodNorm.Contains(targetNorm) || targetNorm.Contains(prodNorm)))
            {
                return 25;
            }

            if (!string.IsNullOrEmpty(descNorm) && (descNorm == targetNorm || descNorm.Contains(targetNorm) || targetNorm.Contains(descNorm)))
            {
                return 20;
            }

            return 0;
        }

        internal static int ScoreNameMatch(string exeNameNoExt, string folderName, string cleanedFolderName)
        {
            if (string.IsNullOrWhiteSpace(exeNameNoExt))
            {
                return 0;
            }

            // Strip common suffixes like -Win64-Shipping, _x64, 64 for name comparison
            var strippedExe = StripTechnicalSuffixes(exeNameNoExt);
            var exeNorm = NormalizeAlphaNum(strippedExe);
            var folderNorm = NormalizeAlphaNum(folderName);
            var cleanedNorm = NormalizeAlphaNum(cleanedFolderName);

            if (string.IsNullOrEmpty(exeNorm))
            {
                return 0;
            }

            // Exact normalized match
            if (exeNorm == cleanedNorm || exeNorm == folderNorm)
            {
                return 80;
            }

            // Acronym match (e.g. CP2077 in Cyberpunk 2077, BG3 in Baldur's Gate 3)
            var acronym = BuildAcronym(cleanedFolderName);
            if (acronym.Length >= 2 && string.Equals(exeNorm, acronym, StringComparison.OrdinalIgnoreCase))
            {
                return 65;
            }

            // Substring match when meaningful length
            if (exeNorm.Length >= 4 && cleanedNorm.Length >= 4)
            {
                if (cleanedNorm.Contains(exeNorm) || exeNorm.Contains(cleanedNorm))
                {
                    return 55;
                }
            }

            // Word overlap
            var exeWords = ExtractSignificantWords(strippedExe);
            var folderWords = ExtractSignificantWords(cleanedFolderName);
            if (exeWords.Count > 0 && folderWords.Count > 0)
            {
                int matches = exeWords.Count(w => folderWords.Contains(w));
                if (matches > 0)
                {
                    double ratio = (double)matches / Math.Max(exeWords.Count, folderWords.Count);
                    if (ratio >= 0.5)
                    {
                        return 50;
                    }
                    return 40;
                }
            }

            return 0;
        }

        private static int ScoreEnginePattern(string gameFolderPath, string exePath, string relativePath, string fileNameNoExt)
        {
            var exeDir = Path.GetDirectoryName(exePath) ?? gameFolderPath;

            // Unreal Engine: *-Win64-Shipping.exe inside Binaries/Win64
            if (IsUnrealShippingPath(relativePath))
            {
                if (fileNameNoExt.EndsWith("-Win64-Shipping", StringComparison.OrdinalIgnoreCase))
                {
                    return 60;
                }
                return 45;
            }

            // Unity: <Name>.exe next to <Name>_Data folder
            var unityDataDir = Path.Combine(exeDir, fileNameNoExt + "_Data");
            if (Directory.Exists(unityDataDir))
            {
                return 60;
            }

            // Godot: <Name>.exe next to <Name>.pck
            var godotPck = Path.Combine(exeDir, fileNameNoExt + ".pck");
            if (File.Exists(godotPck))
            {
                return 55;
            }

            // RPG Maker / Ren'Py
            if (Directory.Exists(Path.Combine(exeDir, "www")) ||
                Directory.Exists(Path.Combine(exeDir, "renpy")) ||
                (string.Equals(fileNameNoExt, "Game", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(exeDir, "data"))))
            {
                return 50;
            }

            return 0;
        }

        private static int ScoreAuxiliaryPenalties(string fileNameNoExt)
        {
            var lower = fileNameNoExt.ToLowerInvariant();
            int worstPenalty = 0;

            foreach (var kvp in PenaltyKeywords)
            {
                if (lower.Contains(kvp.Key))
                {
                    if (kvp.Value < worstPenalty)
                    {
                        worstPenalty = kvp.Value;
                    }
                }
            }

            return worstPenalty;
        }

        private static bool HasEmbeddedIcon(string exePath)
        {
            try
            {
                using (var icon = Icon.ExtractAssociatedIcon(exePath))
                {
                    return icon != null;
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool IsUnrealShippingPath(string relativePath)
        {
            var normalized = relativePath.Replace('/', '\\');
            return normalized.IndexOf(@"Binaries\Win64\", StringComparison.OrdinalIgnoreCase) >= 0 &&
                   normalized.EndsWith("-Shipping.exe", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsCommonBinSubfolder(string relativePath)
        {
            var firstSegment = relativePath.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
            return firstSegment.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                   firstSegment.Equals("x64", StringComparison.OrdinalIgnoreCase) ||
                   firstSegment.Equals("win64", StringComparison.OrdinalIgnoreCase) ||
                   firstSegment.Equals("game", StringComparison.OrdinalIgnoreCase) ||
                   firstSegment.Equals("binaries", StringComparison.OrdinalIgnoreCase);
        }

        private static bool Is64BitName(string name)
        {
            var lower = (name ?? string.Empty).ToLowerInvariant();
            return lower.Contains("x64") || lower.Contains("win64") || lower.EndsWith("64") || lower.Contains("_64") || lower.Contains("-64");
        }

        private static bool Is32BitName(string name)
        {
            var lower = (name ?? string.Empty).ToLowerInvariant();
            return lower.Contains("x86") || lower.Contains("win32") || lower.EndsWith("32") || lower.Contains("_32") || lower.Contains("-32");
        }

        private static string StripTechnicalSuffixes(string exeNameNoExt)
        {
            return Regex.Replace(
                exeNameNoExt,
                @"(?i)(?:[-_.]?(?:win64|win32|x64|x86|shipping|dx11|dx12|vulkan|gl|steam|gog|retail))+$",
                string.Empty);
        }

        private static string NormalizeAlphaNum(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(value.Length);
            foreach (var ch in value)
            {
                if (char.IsLetterOrDigit(ch))
                {
                    sb.Append(char.ToLowerInvariant(ch));
                }
            }
            return sb.ToString();
        }

        private static string BuildAcronym(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return string.Empty;
            }

            var tokens = Regex.Split(name, @"[^A-Za-zА-Яа-я0-9]+")
                .Where(t => !string.IsNullOrEmpty(t))
                .ToList();

            var sb = new StringBuilder();
            foreach (var token in tokens)
            {
                if (token.All(char.IsDigit))
                {
                    sb.Append(token);
                }
                else
                {
                    sb.Append(char.ToLowerInvariant(token[0]));
                }
            }
            return sb.ToString();
        }

        private static HashSet<string> ExtractSignificantWords(string text)
        {
            var stopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "the", "of", "and", "in", "to", "a", "an", "for", "on", "game", "edition", "remastered", "definitive"
            };

            var words = Regex.Matches(text ?? string.Empty, @"[A-Za-zА-Яа-я0-9]{2,}")
                .Cast<Match>()
                .Select(m => m.Value.ToLowerInvariant())
                .Where(w => !stopWords.Contains(w));

            return new HashSet<string>(words, StringComparer.OrdinalIgnoreCase);
        }

        private static int GetRelativeDepth(string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath))
            {
                return 0;
            }

            var segments = relativePath.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            return Math.Max(0, segments.Length - 1);
        }

        public static string GetRelativePath(string rootPath, string fullPath)
        {
            var normalizedRoot = rootPath.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            if (fullPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                return fullPath.Substring(normalizedRoot.Length);
            }
            return Path.GetFileName(fullPath) ?? fullPath;
        }

        public static Regex BuildWildcardUnionRegex(IEnumerable<string> patterns)
        {
            var parts = new List<string>();
            foreach (var raw in patterns)
            {
                var p = (raw ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(p))
                {
                    continue;
                }

                var escaped = Regex.Escape(p)
                    .Replace(@"\*", ".*")
                    .Replace(@"\?", ".");
                parts.Add($"^{escaped}$");
            }

            if (parts.Count == 0)
            {
                return new Regex("a^", RegexOptions.Compiled);
            }

            return new Regex(string.Join("|", parts), RegexOptions.IgnoreCase | RegexOptions.Compiled);
        }
    }
}
