using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace AutoGameFinder.Services
{
    public class MetadataFetcherService
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly HttpClient HttpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(20)
        };

        private readonly IPlayniteAPI playniteApi;
        private readonly SemaphoreSlim concurrencyGate = new SemaphoreSlim(2, 2);

        public MetadataFetcherService(IPlayniteAPI playniteApi)
        {
            this.playniteApi = playniteApi ?? throw new ArgumentNullException(nameof(playniteApi));
        }

        public void FetchMetadataInBackground(Guid gameId)
        {
            Task.Run(async () =>
            {
                await concurrencyGate.WaitAsync().ConfigureAwait(false);
                try
                {
                    await FetchMetadataAsync(gameId).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, $"AutoGameFinder: Background metadata fetch failed for game {gameId}");
                }
                finally
                {
                    concurrencyGate.Release();
                }
            });
        }

        private async Task FetchMetadataAsync(Guid gameId)
        {
            var game = playniteApi.Database.Games.Get(gameId);
            if (game == null)
            {
                return;
            }

            var metadataPlugins = playniteApi.Addons?.Plugins?
                .OfType<MetadataPlugin>()
                .ToList();

            if (metadataPlugins == null || metadataPlugins.Count == 0)
            {
                return;
            }

            string coverFilePath = null;
            string backgroundFilePath = null;
            string iconFilePath = null;
            string description = null;
            ReleaseDate? releaseDate = null;
            var genres = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var developers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var publishers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var plugin in metadataPlugins)
            {
                OnDemandMetadataProvider provider = null;
                try
                {
                    provider = plugin.GetMetadataProvider(new MetadataRequestOptions(game, true));
                    if (provider == null || provider.AvailableFields == null || provider.AvailableFields.Count == 0)
                    {
                        continue;
                    }

                    var fields = provider.AvailableFields;
                    var getArgs = new GetMetadataFieldArgs();

                    if (string.IsNullOrEmpty(coverFilePath) && fields.Contains(MetadataField.CoverImage))
                    {
                        var file = provider.GetCoverImage(getArgs);
                        coverFilePath = await ResolveMetadataFileAsync(file).ConfigureAwait(false);
                    }

                    if (string.IsNullOrEmpty(backgroundFilePath) && fields.Contains(MetadataField.BackgroundImage))
                    {
                        var file = provider.GetBackgroundImage(getArgs);
                        backgroundFilePath = await ResolveMetadataFileAsync(file).ConfigureAwait(false);
                    }

                    if (string.IsNullOrEmpty(iconFilePath) && fields.Contains(MetadataField.Icon))
                    {
                        var file = provider.GetIcon(getArgs);
                        iconFilePath = await ResolveMetadataFileAsync(file).ConfigureAwait(false);
                    }

                    if (string.IsNullOrWhiteSpace(description) && fields.Contains(MetadataField.Description))
                    {
                        description = provider.GetDescription(getArgs);
                    }

                    if (!releaseDate.HasValue && fields.Contains(MetadataField.ReleaseDate))
                    {
                        releaseDate = provider.GetReleaseDate(getArgs);
                    }

                    if (genres.Count == 0 && fields.Contains(MetadataField.Genres))
                    {
                        CollectNames(provider.GetGenres(getArgs), genres);
                    }

                    if (developers.Count == 0 && fields.Contains(MetadataField.Developers))
                    {
                        CollectNames(provider.GetDevelopers(getArgs), developers);
                    }

                    if (publishers.Count == 0 && fields.Contains(MetadataField.Publishers))
                    {
                        CollectNames(provider.GetPublishers(getArgs), publishers);
                    }

                    if (tags.Count == 0 && fields.Contains(MetadataField.Tags))
                    {
                        CollectNames(provider.GetTags(getArgs), tags);
                    }

                    bool hasCoreData = !string.IsNullOrEmpty(coverFilePath) &&
                                       !string.IsNullOrWhiteSpace(description) &&
                                       genres.Count > 0;
                    if (hasCoreData)
                    {
                        break;
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn(ex, $"AutoGameFinder: Metadata provider {plugin.Name} failed for '{game.Name}'");
                }
                finally
                {
                    try
                    {
                        provider?.Dispose();
                    }
                    catch
                    {
                        // Ignore provider disposal errors
                    }
                }
            }

            try
            {
                ApplyMetadataToDatabase(
                    gameId,
                    coverFilePath,
                    backgroundFilePath,
                    iconFilePath,
                    description,
                    releaseDate,
                    genres,
                    developers,
                    publishers,
                    tags);
            }
            finally
            {
                SafeDeleteTempFile(coverFilePath);
                SafeDeleteTempFile(backgroundFilePath);
                SafeDeleteTempFile(iconFilePath);
            }
        }

        private void ApplyMetadataToDatabase(
            Guid gameId,
            string coverTempPath,
            string backgroundTempPath,
            string iconTempPath,
            string description,
            ReleaseDate? releaseDate,
            HashSet<string> genres,
            HashSet<string> developers,
            HashSet<string> publishers,
            HashSet<string> tags)
        {
            using (playniteApi.Database.BufferedUpdate())
            {
                var dbGame = playniteApi.Database.Games.Get(gameId);
                if (dbGame == null)
                {
                    return;
                }

                bool changed = false;

                if (!string.IsNullOrEmpty(coverTempPath) && File.Exists(coverTempPath))
                {
                    var dbCover = playniteApi.Database.AddFile(coverTempPath, dbGame.Id);
                    if (!string.IsNullOrEmpty(dbCover))
                    {
                        dbGame.CoverImage = dbCover;
                        changed = true;
                    }
                }

                if (!string.IsNullOrEmpty(backgroundTempPath) && File.Exists(backgroundTempPath))
                {
                    var dbBg = playniteApi.Database.AddFile(backgroundTempPath, dbGame.Id);
                    if (!string.IsNullOrEmpty(dbBg))
                    {
                        dbGame.BackgroundImage = dbBg;
                        changed = true;
                    }
                }

                if (!string.IsNullOrEmpty(iconTempPath) && File.Exists(iconTempPath) && string.IsNullOrEmpty(dbGame.Icon))
                {
                    var dbIcon = playniteApi.Database.AddFile(iconTempPath, dbGame.Id);
                    if (!string.IsNullOrEmpty(dbIcon))
                    {
                        dbGame.Icon = dbIcon;
                        changed = true;
                    }
                }

                if (!string.IsNullOrWhiteSpace(description) && string.IsNullOrWhiteSpace(dbGame.Description))
                {
                    dbGame.Description = description;
                    changed = true;
                }

                if (releaseDate.HasValue && !dbGame.ReleaseDate.HasValue)
                {
                    dbGame.ReleaseDate = releaseDate;
                    changed = true;
                }

                if (genres.Count > 0)
                {
                    dbGame.GenreIds = EnsureNamedItems(genres, playniteApi.Database.Genres, name => new Genre(name));
                    changed = true;
                }

                if (developers.Count > 0)
                {
                    dbGame.DeveloperIds = EnsureNamedItems(developers, playniteApi.Database.Companies, name => new Company(name));
                    changed = true;
                }

                if (publishers.Count > 0)
                {
                    dbGame.PublisherIds = EnsureNamedItems(publishers, playniteApi.Database.Companies, name => new Company(name));
                    changed = true;
                }

                if (tags.Count > 0)
                {
                    dbGame.TagIds = EnsureNamedItems(tags, playniteApi.Database.Tags, name => new Tag(name));
                    changed = true;
                }

                if (changed)
                {
                    playniteApi.Database.Games.Update(dbGame);
                }
            }
        }

        private static List<Guid> EnsureNamedItems<T>(
            IEnumerable<string> names,
            IItemCollection<T> collection,
            Func<string, T> factory) where T : DatabaseObject
        {
            var ids = new List<Guid>();
            foreach (var raw in names)
            {
                var name = (raw ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                var existing = collection.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    ids.Add(existing.Id);
                }
                else
                {
                    var created = factory(name);
                    collection.Add(created);
                    ids.Add(created.Id);
                }
            }
            return ids;
        }

        private static void CollectNames(IEnumerable<MetadataProperty> properties, HashSet<string> target)
        {
            if (properties == null)
            {
                return;
            }

            foreach (var prop in properties)
            {
                if (prop is MetadataNameProperty nameProp && !string.IsNullOrWhiteSpace(nameProp.Name))
                {
                    target.Add(nameProp.Name.Trim());
                }
            }
        }

        private static async Task<string> ResolveMetadataFileAsync(MetadataFile file)
        {
            if (file == null)
            {
                return null;
            }

            try
            {
                if (file.HasContent && file.Content != null && file.Content.Length > 0)
                {
                    var ext = Path.GetExtension(file.FileName);
                    if (string.IsNullOrEmpty(ext))
                    {
                        ext = ".png";
                    }

                    var tempPath = Path.Combine(Path.GetTempPath(), $"agf_meta_{Guid.NewGuid():N}{ext}");
                    File.WriteAllBytes(tempPath, file.Content);
                    return tempPath;
                }

                if (!string.IsNullOrWhiteSpace(file.Path))
                {
                    if (Uri.TryCreate(file.Path, UriKind.Absolute, out var uri) &&
                        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                    {
                        var bytes = await HttpClient.GetByteArrayAsync(uri).ConfigureAwait(false);
                        if (bytes == null || bytes.Length == 0)
                        {
                            return null;
                        }

                        var ext = Path.GetExtension(uri.AbsolutePath);
                        if (string.IsNullOrEmpty(ext) || ext.Length > 5)
                        {
                            ext = ".jpg";
                        }

                        var tempPath = Path.Combine(Path.GetTempPath(), $"agf_meta_{Guid.NewGuid():N}{ext}");
                        File.WriteAllBytes(tempPath, bytes);
                        return tempPath;
                    }

                    if (File.Exists(file.Path))
                    {
                        var ext = Path.GetExtension(file.Path);
                        var tempPath = Path.Combine(Path.GetTempPath(), $"agf_meta_{Guid.NewGuid():N}{ext}");
                        File.Copy(file.Path, tempPath, overwrite: true);
                        return tempPath;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "AutoGameFinder: Failed to resolve MetadataFile.");
            }

            return null;
        }

        private static void SafeDeleteTempFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // Ignore cleanup errors
            }
        }
    }
}
