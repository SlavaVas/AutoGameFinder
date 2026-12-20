using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using AutoGameFinder.Models;
using AutoGameFinder.Services;
using AutoGameFinder.Settings;
using Playnite.SDK;

namespace AutoGameFinder.ViewModels
{
    public enum SortOptionKey
    {
        Newest,
        Name,
        Folder
    }

    public class SortOptionItem
    {
        public SortOptionKey Key { get; set; }
        public string Label { get; set; }
    }

    public class RootFolderFilterItem
    {
        public string Path { get; set; }
        public string Label { get; set; }
    }

    public class ScannerViewModel : ObservableBase
    {
        private static readonly ILogger Logger = LogManager.GetLogger();

        private const int ColumnsPerRow = 4;

        private readonly AutoGameFinderPlugin plugin;
        private readonly FolderScannerService scannerService;
        private readonly LibraryMatcherService matcherService;
        private readonly IconExtractorService iconExtractor;
        private readonly GameImportService importService;

        private readonly List<GameTileViewModel> allTiles = new List<GameTileViewModel>();
        private readonly DispatcherTimer searchDebounceTimer;
        private CancellationTokenSource scanCts;
        private bool hasScannedOnce;

        private string searchText = string.Empty;
        private SortOptionItem selectedSortOption;
        private RootFolderFilterItem selectedRootFilter;
        private bool showAlreadyAdded;
        private bool isScanning;
        private string statusMessage = string.Empty;
        private int visibleTileCount;

        public BulkObservableCollection<IReadOnlyList<GameTileViewModel>> VisibleRows { get; } =
            new BulkObservableCollection<IReadOnlyList<GameTileViewModel>>();

        public ObservableCollection<SortOptionItem> SortOptions { get; } =
            new ObservableCollection<SortOptionItem>();

        public ObservableCollection<RootFolderFilterItem> RootFolderFilters { get; } =
            new ObservableCollection<RootFolderFilterItem>();

        public string SearchText
        {
            get => searchText;
            set
            {
                if (SetValue(ref searchText, value ?? string.Empty))
                {
                    if (string.IsNullOrEmpty(searchText))
                    {
                        searchDebounceTimer?.Stop();
                        ApplyFiltersAndSorting();
                    }
                    else if (searchDebounceTimer != null)
                    {
                        searchDebounceTimer.Stop();
                        searchDebounceTimer.Start();
                    }
                    else
                    {
                        ApplyFiltersAndSorting();
                    }
                }
            }
        }

        public SortOptionItem SelectedSortOption
        {
            get => selectedSortOption;
            set
            {
                if (SetValue(ref selectedSortOption, value))
                {
                    ApplyFiltersAndSorting();
                }
            }
        }

        public RootFolderFilterItem SelectedRootFilter
        {
            get => selectedRootFilter;
            set
            {
                if (SetValue(ref selectedRootFilter, value))
                {
                    ApplyFiltersAndSorting();
                }
            }
        }

        public bool ShowAlreadyAdded
        {
            get => showAlreadyAdded;
            set
            {
                if (SetValue(ref showAlreadyAdded, value))
                {
                    ApplyFiltersAndSorting();
                }
            }
        }

        public bool IsScanning
        {
            get => isScanning;
            private set
            {
                if (SetValue(ref isScanning, value))
                {
                    OnPropertyChanged(nameof(ShowNoGamesFound));
                }
            }
        }

        public string StatusMessage
        {
            get => statusMessage;
            private set => SetValue(ref statusMessage, value);
        }

        public bool HasConfiguredFolders =>
            plugin.SettingsViewModel.Settings.ScanFolders?.Any(f => f != null && f.IsEnabled && !string.IsNullOrWhiteSpace(f.Path)) == true;

        public bool ShowNoFoldersConfigured => !HasConfiguredFolders && !IsScanning;

        public bool ShowNoGamesFound => HasConfiguredFolders && !IsScanning && visibleTileCount == 0;

        public string FoundCountText
        {
            get
            {
                var fmt = ResourceProvider.GetString("LOCAutoGameFinder_FoundCountFormat");
                return string.Format(string.IsNullOrEmpty(fmt) ? "Found: {0}" : fmt, visibleTileCount);
            }
        }

        public RelayCommand ScanCommand { get; }
        public RelayCommand CancelScanCommand { get; }
        public RelayCommand OpenSettingsCommand { get; }

        public ScannerViewModel(
            AutoGameFinderPlugin plugin,
            FolderScannerService scannerService,
            LibraryMatcherService matcherService,
            IconExtractorService iconExtractor,
            GameImportService importService)
        {
            this.plugin = plugin;
            this.scannerService = scannerService;
            this.matcherService = matcherService;
            this.iconExtractor = iconExtractor;
            this.importService = importService;

            SortOptions.Add(new SortOptionItem { Key = SortOptionKey.Newest, Label = ResourceProvider.GetString("LOCAutoGameFinder_SortNewest") });
            SortOptions.Add(new SortOptionItem { Key = SortOptionKey.Name, Label = ResourceProvider.GetString("LOCAutoGameFinder_SortName") });
            SortOptions.Add(new SortOptionItem { Key = SortOptionKey.Folder, Label = ResourceProvider.GetString("LOCAutoGameFinder_SortFolder") });
            selectedSortOption = SortOptions[0];

            RefreshRootFolderFilters();

            ScanCommand = new RelayCommand(StartScan, () => !IsScanning);
            CancelScanCommand = new RelayCommand(CancelScan, () => IsScanning);
            OpenSettingsCommand = new RelayCommand(() => this.plugin.OpenSettingsView());

            if (Application.Current?.Dispatcher != null)
            {
                searchDebounceTimer = new DispatcherTimer(DispatcherPriority.Input, Application.Current.Dispatcher)
                {
                    Interval = TimeSpan.FromMilliseconds(180)
                };
                searchDebounceTimer.Tick += (s, e) =>
                {
                    searchDebounceTimer.Stop();
                    ApplyFiltersAndSorting();
                };
            }
        }

        public void EnsureInitialScan()
        {
            RefreshRootFolderFilters();
            OnPropertyChanged(nameof(HasConfiguredFolders));
            OnPropertyChanged(nameof(ShowNoFoldersConfigured));

            if (!hasScannedOnce && HasConfiguredFolders && !IsScanning)
            {
                hasScannedOnce = true;
                StartScan();
            }
        }

        public void OnSettingsUpdated()
        {
            RefreshRootFolderFilters();
            OnPropertyChanged(nameof(HasConfiguredFolders));
            OnPropertyChanged(nameof(ShowNoFoldersConfigured));

            if (HasConfiguredFolders)
            {
                StartScan();
            }
            else
            {
                allTiles.Clear();
                ApplyFiltersAndSorting();
            }
        }

        public void StartScan()
        {
            CancelScan();

            RefreshRootFolderFilters();
            OnPropertyChanged(nameof(HasConfiguredFolders));
            OnPropertyChanged(nameof(ShowNoFoldersConfigured));

            if (!HasConfiguredFolders)
            {
                allTiles.Clear();
                ApplyFiltersAndSorting();
                return;
            }

            hasScannedOnce = true;
            scanCts = new CancellationTokenSource();
            var token = scanCts.Token;

            IsScanning = true;
            StatusMessage = ResourceProvider.GetString("LOCAutoGameFinder_ScanningStatus");

            var settingsSnapshot = plugin.SettingsViewModel.Settings;
            var libraryGames = plugin.PlayniteApi.Database.Games.ToList();
            var sortedCategories = plugin.PlayniteApi.Database.Categories
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            var defaultCategorySet = new HashSet<Guid>(settingsSnapshot.DefaultCategoryIds ?? new List<Guid>());

            Task.Run(() =>
            {
                var discovered = scannerService.Scan(settingsSnapshot, token);
                token.ThrowIfCancellationRequested();
                matcherService.MarkExistingGames(discovered, libraryGames);
                return discovered;
            }, token).ContinueWith(t =>
            {
                RunOnUiThread(() =>
                {
                    IsScanning = false;
                    StatusMessage = string.Empty;

                    if (t.IsCanceled)
                    {
                        return;
                    }

                    if (t.IsFaulted)
                    {
                        Logger.Error(t.Exception, "AutoGameFinder: Scan failed.");
                        return;
                    }

                    allTiles.Clear();
                    foreach (var game in t.Result)
                    {
                        allTiles.Add(new GameTileViewModel(
                            game,
                            sortedCategories,
                            defaultCategorySet,
                            iconExtractor,
                            HandleAddGame,
                            HandleHideGame));
                    }

                    ApplyFiltersAndSorting();
                });
            });
        }

        public void CancelScan()
        {
            try
            {
                scanCts?.Cancel();
                scanCts?.Dispose();
            }
            catch
            {
                // Ignore cancellation disposal errors
            }
            finally
            {
                scanCts = null;
            }
        }

        private void HandleAddGame(GameTileViewModel tile)
        {
            if (tile == null || tile.SelectedCandidate == null || tile.IsAlreadyInLibrary)
            {
                return;
            }

            tile.IsBusy = true;
            try
            {
                var settings = plugin.SettingsViewModel.Settings;
                var addedGame = importService.ImportGame(
                    tile.GameName,
                    tile.GameFolderPath,
                    tile.SelectedCandidate,
                    tile.GetSelectedCategoryIds(),
                    settings);

                tile.IsAlreadyInLibrary = true;
                tile.Model.ExistingGameId = addedGame.Id;

                var msgFmt = ResourceProvider.GetString("LOCAutoGameFinder_GameAddedNotification");
                StatusMessage = string.Format(msgFmt, addedGame.Name);

                ApplyFiltersAndSorting();
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"AutoGameFinder: Failed to add game '{tile.GameName}'");
                var errFmt = ResourceProvider.GetString("LOCAutoGameFinder_GameAddError");
                plugin.PlayniteApi.Dialogs.ShowErrorMessage(
                    string.Format(errFmt, tile.GameName, ex.Message),
                    "AutoGameFinder");
            }
            finally
            {
                tile.IsBusy = false;
            }
        }

        private void HandleHideGame(GameTileViewModel tile)
        {
            if (tile == null)
            {
                return;
            }

            plugin.SettingsViewModel.AddIgnoredFolder(tile.GameFolderPath);
            allTiles.Remove(tile);
            ApplyFiltersAndSorting();
        }

        private void RefreshRootFolderFilters()
        {
            var previousPath = selectedRootFilter?.Path;
            RootFolderFilters.Clear();

            var allOption = new RootFolderFilterItem
            {
                Path = null,
                Label = ResourceProvider.GetString("LOCAutoGameFinder_AllFolders")
            };
            RootFolderFilters.Add(allOption);

            var folders = plugin.SettingsViewModel.Settings.ScanFolders;
            if (folders != null)
            {
                foreach (var folder in folders.Where(f => f != null && f.IsEnabled && !string.IsNullOrWhiteSpace(f.Path)))
                {
                    RootFolderFilters.Add(new RootFolderFilterItem
                    {
                        Path = folder.Path.Trim().TrimEnd('\\', '/'),
                        Label = folder.DisplayName
                    });
                }
            }

            selectedRootFilter = RootFolderFilters.FirstOrDefault(f =>
                string.Equals(f.Path, previousPath, StringComparison.OrdinalIgnoreCase)) ?? allOption;
            OnPropertyChanged(nameof(SelectedRootFilter));
        }

        private void ApplyFiltersAndSorting()
        {
            IEnumerable<GameTileViewModel> query = allTiles;

            if (!ShowAlreadyAdded)
            {
                query = query.Where(t => !t.IsAlreadyInLibrary);
            }

            if (SelectedRootFilter != null && !string.IsNullOrEmpty(SelectedRootFilter.Path))
            {
                var filterRoot = SelectedRootFilter.Path;
                query = query.Where(t => string.Equals(
                    (t.RootFolderPath ?? string.Empty).TrimEnd('\\', '/'),
                    filterRoot,
                    StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(SearchText))
            {
                var term = SearchText.Trim();
                query = query.Where(t =>
                    (t.GameName != null && t.GameName.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (t.RelativeFolderPath != null && t.RelativeFolderPath.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (t.SelectedCandidate?.FileName != null && t.SelectedCandidate.FileName.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0));
            }

            var sortKey = SelectedSortOption?.Key ?? SortOptionKey.Newest;
            switch (sortKey)
            {
                case SortOptionKey.Name:
                    query = query.OrderBy(t => t.GameName, StringComparer.CurrentCultureIgnoreCase);
                    break;
                case SortOptionKey.Folder:
                    query = query
                        .OrderBy(t => t.RelativeFolderPath, StringComparer.CurrentCultureIgnoreCase)
                        .ThenBy(t => t.GameName, StringComparer.CurrentCultureIgnoreCase);
                    break;
                case SortOptionKey.Newest:
                default:
                    query = query
                        .OrderByDescending(t => t.DiscoveredDate)
                        .ThenBy(t => t.GameName, StringComparer.CurrentCultureIgnoreCase);
                    break;
            }

            var filtered = query.ToList();
            visibleTileCount = filtered.Count;

            var rows = new List<IReadOnlyList<GameTileViewModel>>((filtered.Count + ColumnsPerRow - 1) / ColumnsPerRow);
            for (var i = 0; i < filtered.Count; i += ColumnsPerRow)
            {
                var count = Math.Min(ColumnsPerRow, filtered.Count - i);
                var row = new GameTileViewModel[count];
                for (var j = 0; j < count; j++)
                {
                    row[j] = filtered[i + j];
                }
                rows.Add(row);
            }

            VisibleRows.ReplaceAll(rows);

            OnPropertyChanged(nameof(FoundCountText));
            OnPropertyChanged(nameof(ShowNoGamesFound));
            OnPropertyChanged(nameof(ShowNoFoldersConfigured));
        }

        private static void RunOnUiThread(Action action)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke(action);
            }
            else
            {
                action();
            }
        }
    }
}
