using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using AutoGameFinder.Models;
using AutoGameFinder.Settings;
using Playnite.SDK;

namespace AutoGameFinder.Services
{
    public class FolderScannerService
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private readonly ExecutableScorerService scorer;

        private static readonly HashSet<string> StandardEngineSubfolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Binaries",
            "bin",
            "x64",
            "Win64",
            "game",
            "Engine",
            "www",
            "renpy"
        };

        public FolderScannerService(ExecutableScorerService scorer)
        {
            this.scorer = scorer ?? throw new ArgumentNullException(nameof(scorer));
        }

        public List<DiscoveredGame> Scan(AutoGameFinderSettings settings, CancellationToken cancellationToken)
        {
            var discovered = new List<DiscoveredGame>();
            if (settings?.ScanFolders == null)
            {
                return discovered;
            }

            var excludedNames = new HashSet<string>(
                settings.ExcludedFolderNames ?? new List<string>(),
                StringComparer.OrdinalIgnoreCase);

            var ignoredPaths = new HashSet<string>(
                (settings.IgnoredFolderPaths ?? new List<string>()).Select(NormalizePath),
                StringComparer.OrdinalIgnoreCase);

            var maxDepth = Math.Max(1, settings.MaxScanDepth);
            var visitedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var rootConfig in settings.ScanFolders.Where(f => f != null && f.IsEnabled && !string.IsNullOrWhiteSpace(f.Path)))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var rootPath = NormalizePath(rootConfig.Path);
                if (!Directory.Exists(rootPath))
                {
                    Logger.Warn($"AutoGameFinder: Scan root does not exist: {rootPath}");
                    continue;
                }

                ScanContainerChildren(
                    rootPath,
                    rootPath,
                    currentDepth: 1,
                    maxDepth: maxDepth,
                    excludedNames: excludedNames,
                    ignoredPaths: ignoredPaths,
                    visitedFolders: visitedFolders,
                    settings: settings,
                    results: discovered,
                    cancellationToken: cancellationToken);
            }

            return discovered
                .OrderByDescending(g => g.DiscoveredDate)
                .ThenBy(g => g.CleanedName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        private void ScanContainerChildren(
            string rootPath,
            string containerPath,
            int currentDepth,
            int maxDepth,
            HashSet<string> excludedNames,
            HashSet<string> ignoredPaths,
            HashSet<string> visitedFolders,
            AutoGameFinderSettings settings,
            List<DiscoveredGame> results,
            CancellationToken cancellationToken)
        {
            if (currentDepth > maxDepth)
            {
                return;
            }

            IEnumerable<string> subdirs;
            try
            {
                subdirs = Directory.EnumerateDirectories(containerPath);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is PathTooLongException || ex is IOException)
            {
                Logger.Warn(ex, $"AutoGameFinder: Cannot enumerate directory {containerPath}");
                return;
            }

            foreach (var dir in subdirs)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var normalizedDir = NormalizePath(dir);
                if (!visitedFolders.Add(normalizedDir))
                {
                    continue;
                }

                var folderName = Path.GetFileName(normalizedDir);
                if (string.IsNullOrEmpty(folderName) ||
                    folderName.StartsWith(".", StringComparison.Ordinal) ||
                    excludedNames.Contains(folderName) ||
                    scorer.IsBlacklistedSubfolder(folderName))
                {
                    continue;
                }

                if (ignoredPaths.Contains(normalizedDir))
                {
                    continue;
                }

                if (IsLikelyGameRoot(normalizedDir, settings))
                {
                    var game = BuildDiscoveredGame(rootPath, normalizedDir, settings, cancellationToken);
                    if (game != null && game.Candidates.Count > 0)
                    {
                        results.Add(game);
                        // Do not subdivide a recognized game root into separate games
                        continue;
                    }
                }

                // Otherwise treat as a container/group folder and recurse
                ScanContainerChildren(
                    rootPath,
                    normalizedDir,
                    currentDepth + 1,
                    maxDepth,
                    excludedNames,
                    ignoredPaths,
                    visitedFolders,
                    settings,
                    results,
                    cancellationToken);
            }
        }

        private bool IsLikelyGameRoot(string directoryPath, AutoGameFinderSettings settings)
        {
            try
            {
                // 1. Direct non-blacklisted .exe in this folder
                var directExes = Directory.EnumerateFiles(directoryPath, "*.exe", SearchOption.TopDirectoryOnly).ToList();
                if (directExes.Count > 0)
                {
                    var scored = scorer.ScoreCandidates(
                        directoryPath,
                        directExes,
                        settings.CustomExeBlacklist,
                        settings.CustomExeWhitelist,
                        inspectPeMetadata: false,
                        checkIcon: false);

                    if (scored.Count > 0)
                    {
                        return true;
                    }
                }

                // 2. Engine markers in top-level subdirectories or files
                var topDirs = Directory.EnumerateDirectories(directoryPath).ToList();
                foreach (var sub in topDirs)
                {
                    var subName = Path.GetFileName(sub) ?? string.Empty;

                    // Unity *_Data folder
                    if (subName.EndsWith("_Data", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    // Unreal Engine (Engine/ or Binaries/Win64)
                    if (subName.Equals("Engine", StringComparison.OrdinalIgnoreCase) &&
                        Directory.Exists(Path.Combine(sub, "Binaries")))
                    {
                        return true;
                    }

                    if (subName.Equals("Binaries", StringComparison.OrdinalIgnoreCase) &&
                        (Directory.Exists(Path.Combine(sub, "Win64")) || Directory.Exists(Path.Combine(sub, "Win32"))))
                    {
                        return true;
                    }

                    // RPG Maker / Ren'Py
                    if (subName.Equals("renpy", StringComparison.OrdinalIgnoreCase) ||
                        (subName.Equals("www", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(sub, "index.html"))))
                    {
                        return true;
                    }

                    // Standard bin/x64/game subfolder directly containing valid .exe
                    if (StandardEngineSubfolders.Contains(subName))
                    {
                        var subExes = SafeEnumerateExes(sub, maxSubDepth: 2);
                        if (subExes.Count > 0)
                        {
                            var scored = scorer.ScoreCandidates(
                                directoryPath,
                                subExes,
                                settings.CustomExeBlacklist,
                                settings.CustomExeWhitelist,
                                inspectPeMetadata: false,
                                checkIcon: false);
                            if (scored.Count > 0)
                            {
                                return true;
                            }
                        }
                    }
                }

                // 3. Godot .pck file
                if (Directory.EnumerateFiles(directoryPath, "*.pck", SearchOption.TopDirectoryOnly).Any())
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is PathTooLongException || ex is IOException)
            {
                Logger.Warn(ex, $"AutoGameFinder: Error checking game root {directoryPath}");
            }

            return false;
        }

        private DiscoveredGame BuildDiscoveredGame(
            string rootPath,
            string gameFolderPath,
            AutoGameFinderSettings settings,
            CancellationToken cancellationToken)
        {
            var allExes = CollectExecutablesInGameFolder(gameFolderPath, maxSubDepth: 4, cancellationToken);
            if (allExes.Count == 0)
            {
                return null;
            }

            var candidates = scorer.ScoreCandidates(
                gameFolderPath,
                allExes,
                settings.CustomExeBlacklist,
                settings.CustomExeWhitelist,
                inspectPeMetadata: true,
                checkIcon: true);

            if (candidates.Count == 0)
            {
                return null;
            }

            var folderName = Path.GetFileName(gameFolderPath) ?? gameFolderPath;
            var cleanedName = settings.AutoCleanGameNames
                ? GameNameCleaner.Clean(folderName)
                : folderName;

            var discoveredDate = DetermineDiscoveredDate(gameFolderPath, candidates.FirstOrDefault());

            return new DiscoveredGame
            {
                GameFolderPath = gameFolderPath,
                RootFolderPath = rootPath,
                RelativeFolderPath = ExecutableScorerService.GetRelativePath(rootPath, gameFolderPath),
                FolderName = folderName,
                CleanedName = cleanedName,
                DiscoveredDate = discoveredDate,
                Candidates = candidates
            };
        }

        private List<string> CollectExecutablesInGameFolder(string gameFolderPath, int maxSubDepth, CancellationToken cancellationToken)
        {
            var results = new List<string>();
            CollectExesRecursive(gameFolderPath, 0, maxSubDepth, results, cancellationToken);
            return results;
        }

        private void CollectExesRecursive(string currentDir, int depth, int maxDepth, List<string> results, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                foreach (var exe in Directory.EnumerateFiles(currentDir, "*.exe", SearchOption.TopDirectoryOnly))
                {
                    results.Add(exe);
                }

                if (depth >= maxDepth)
                {
                    return;
                }

                foreach (var subDir in Directory.EnumerateDirectories(currentDir))
                {
                    var name = Path.GetFileName(subDir);
                    if (string.IsNullOrEmpty(name) || scorer.IsBlacklistedSubfolder(name))
                    {
                        continue;
                    }

                    CollectExesRecursive(subDir, depth + 1, maxDepth, results, cancellationToken);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is PathTooLongException || ex is IOException)
            {
                Logger.Warn(ex, $"AutoGameFinder: Cannot enumerate files in {currentDir}");
            }
        }

        private List<string> SafeEnumerateExes(string dir, int maxSubDepth)
        {
            var list = new List<string>();
            CollectExesRecursive(dir, 0, maxSubDepth, list, CancellationToken.None);
            return list;
        }

        private static DateTime DetermineDiscoveredDate(string gameFolderPath, ExecutableCandidate bestCandidate)
        {
            DateTime folderCreated = DateTime.MinValue;
            try
            {
                folderCreated = Directory.GetCreationTime(gameFolderPath);
            }
            catch
            {
                // Ignore
            }

            var exeCreated = bestCandidate?.CreationTime ?? DateTime.MinValue;
            return exeCreated > folderCreated ? exeCreated : folderCreated;
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }

            try
            {
                return Path.GetFullPath(path.Trim()).TrimEnd('\\', '/');
            }
            catch
            {
                return path.Trim().TrimEnd('\\', '/');
            }
        }
    }
}
