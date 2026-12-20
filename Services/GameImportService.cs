using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using AutoGameFinder.Models;
using AutoGameFinder.Settings;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace AutoGameFinder.Services
{
    public class GameImportService
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private readonly IPlayniteAPI playniteApi;
        private readonly IconExtractorService iconExtractor;
        private readonly MetadataFetcherService metadataFetcher;

        public GameImportService(
            IPlayniteAPI playniteApi,
            IconExtractorService iconExtractor,
            MetadataFetcherService metadataFetcher)
        {
            this.playniteApi = playniteApi ?? throw new ArgumentNullException(nameof(playniteApi));
            this.iconExtractor = iconExtractor ?? throw new ArgumentNullException(nameof(iconExtractor));
            this.metadataFetcher = metadataFetcher ?? throw new ArgumentNullException(nameof(metadataFetcher));
        }

        public Game ImportGame(
            string gameName,
            string gameFolderPath,
            ExecutableCandidate selectedExecutable,
            IEnumerable<Guid> selectedCategoryIds,
            AutoGameFinderSettings settings)
        {
            if (string.IsNullOrWhiteSpace(gameName))
            {
                throw new ArgumentException("Game name cannot be empty.", nameof(gameName));
            }
            if (string.IsNullOrWhiteSpace(gameFolderPath))
            {
                throw new ArgumentException("Game folder path cannot be empty.", nameof(gameFolderPath));
            }
            if (selectedExecutable == null)
            {
                throw new ArgumentNullException(nameof(selectedExecutable));
            }

            var relativeExePath = string.IsNullOrWhiteSpace(selectedExecutable.RelativePath)
                ? ExecutableScorerService.GetRelativePath(gameFolderPath, selectedExecutable.FullPath)
                : selectedExecutable.RelativePath;

            var playAction = new GameAction
            {
                Name = gameName.Trim(),
                Type = GameActionType.File,
                Path = @"{InstallDir}\" + relativeExePath.TrimStart('\\', '/'),
                WorkingDir = "{InstallDir}",
                IsPlayAction = true
            };

            var categoryIds = selectedCategoryIds?
                .Where(id => id != Guid.Empty)
                .Distinct()
                .ToList();

            var game = new Game(gameName.Trim())
            {
                InstallDirectory = gameFolderPath,
                IsInstalled = true,
                Added = DateTime.Now,
                GameActions = new ObservableCollection<GameAction> { playAction },
                CategoryIds = categoryIds != null && categoryIds.Count > 0 ? categoryIds : null
            };

            playniteApi.Database.Games.Add(game);

            // Extract and attach exe icon if enabled
            if (settings == null || settings.ExtractExeIcon)
            {
                var tempPng = iconExtractor.ExtractIconToTempPng(selectedExecutable.FullPath);
                if (!string.IsNullOrEmpty(tempPng))
                {
                    try
                    {
                        var dbIcon = playniteApi.Database.AddFile(tempPng, game.Id);
                        if (!string.IsNullOrEmpty(dbIcon))
                        {
                            game.Icon = dbIcon;
                            playniteApi.Database.Games.Update(game);
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn(ex, $"AutoGameFinder: Failed to save icon for '{game.Name}'");
                    }
                    finally
                    {
                        try
                        {
                            if (File.Exists(tempPng))
                            {
                                File.Delete(tempPng);
                            }
                        }
                        catch
                        {
                            // Ignore cleanup errors
                        }
                    }
                }
            }

            // Background metadata download if enabled
            if (settings == null || settings.AutoFetchMetadata)
            {
                metadataFetcher.FetchMetadataInBackground(game.Id);
            }

            return game;
        }
    }
}
