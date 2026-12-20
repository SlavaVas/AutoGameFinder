using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AutoGameFinder.Models;
using Playnite.SDK.Models;

namespace AutoGameFinder.Services
{
    public class LibraryMatcherService
    {
        public void MarkExistingGames(IEnumerable<DiscoveredGame> discoveredGames, IEnumerable<Game> libraryGames)
        {
            if (discoveredGames == null || libraryGames == null)
            {
                return;
            }

            var dirLookup = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
            var exeLookup = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);

            foreach (var game in libraryGames)
            {
                if (game == null)
                {
                    continue;
                }

                var installDir = NormalizePath(game.InstallDirectory);
                if (!string.IsNullOrEmpty(installDir) && !dirLookup.ContainsKey(installDir))
                {
                    dirLookup[installDir] = game.Id;
                }

                if (game.GameActions != null)
                {
                    foreach (var action in game.GameActions)
                    {
                        if (action == null || action.Type != GameActionType.File || string.IsNullOrWhiteSpace(action.Path))
                        {
                            continue;
                        }

                        var resolved = ResolveActionPath(action.Path, installDir);
                        if (!string.IsNullOrEmpty(resolved) && !exeLookup.ContainsKey(resolved))
                        {
                            exeLookup[resolved] = game.Id;
                        }
                    }
                }
            }

            foreach (var item in discoveredGames)
            {
                item.IsAlreadyInLibrary = false;
                item.ExistingGameId = null;

                var normalizedFolder = NormalizePath(item.GameFolderPath);
                if (!string.IsNullOrEmpty(normalizedFolder) && dirLookup.TryGetValue(normalizedFolder, out var existingByDir))
                {
                    item.IsAlreadyInLibrary = true;
                    item.ExistingGameId = existingByDir;
                    continue;
                }

                if (item.Candidates != null)
                {
                    foreach (var candidate in item.Candidates)
                    {
                        var normalizedExe = NormalizePath(candidate.FullPath);
                        if (!string.IsNullOrEmpty(normalizedExe) && exeLookup.TryGetValue(normalizedExe, out var existingByExe))
                        {
                            item.IsAlreadyInLibrary = true;
                            item.ExistingGameId = existingByExe;
                            break;
                        }
                    }
                }
            }
        }

        internal static string ResolveActionPath(string actionPath, string installDir)
        {
            if (string.IsNullOrWhiteSpace(actionPath))
            {
                return string.Empty;
            }

            var expanded = actionPath.Trim().Trim('"');
            if (!string.IsNullOrEmpty(installDir))
            {
                expanded = ReplaceIgnoreCase(expanded, "{InstallDir}", installDir);
            }

            if (!Path.IsPathRooted(expanded) && !string.IsNullOrEmpty(installDir))
            {
                expanded = Path.Combine(installDir, expanded);
            }

            return NormalizePath(expanded);
        }

        private static string ReplaceIgnoreCase(string input, string oldValue, string newValue)
        {
            int idx = input.IndexOf(oldValue, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                return input;
            }

            return input.Substring(0, idx) + newValue + input.Substring(idx + oldValue.Length);
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }

            try
            {
                return Path.GetFullPath(path.Trim().Trim('"')).TrimEnd('\\', '/');
            }
            catch
            {
                return path.Trim().Trim('"').TrimEnd('\\', '/');
            }
        }
    }
}
