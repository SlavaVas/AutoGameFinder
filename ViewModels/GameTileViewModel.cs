using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using AutoGameFinder.Models;
using AutoGameFinder.Services;
using AutoGameFinder.Settings;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace AutoGameFinder.ViewModels
{
    public class GameTileViewModel : ObservableBase
    {
        private sealed class CachedTileBrushes
        {
            public Brush BorderBrush { get; set; }
            public Brush BannerBrush { get; set; }
        }

        private static readonly ConcurrentDictionary<Color, CachedTileBrushes> AccentBrushCache =
            new ConcurrentDictionary<Color, CachedTileBrushes>();

        private readonly DiscoveredGame discoveredGame;
        private readonly IconExtractorService iconExtractor;
        private readonly IReadOnlyList<Category> allCategories;
        private readonly HashSet<Guid> selectedCategoryIds;
        private readonly Action<GameTileViewModel> onAddRequested;
        private readonly Action<GameTileViewModel> onHideRequested;

        private string gameName;
        private ExecutableCandidate selectedCandidate;
        private ImageSource tileIcon;
        private ImageSource bannerImage;
        private Brush cardBorderBrush;
        private Brush bannerBackgroundBrush;
        private bool isAlreadyInLibrary;
        private bool isCategoryPopupOpen;
        private bool isBusy;
        private bool categoriesInitialized;
        private bool visualsLoaded;
        private string loadedExePath;
        private int visualLoadVersion;

        public DiscoveredGame Model => discoveredGame;
        public string GameFolderPath => discoveredGame.GameFolderPath;
        public string RootFolderPath => discoveredGame.RootFolderPath;
        public string RelativeFolderPath => discoveredGame.RelativeFolderPath;
        public DateTime DiscoveredDate => discoveredGame.DiscoveredDate;

        public string GameName
        {
            get => gameName;
            set => SetValue(ref gameName, value);
        }

        public ObservableCollection<ExecutableCandidate> Candidates { get; }

        public ExecutableCandidate SelectedCandidate
        {
            get => selectedCandidate;
            set
            {
                if (SetValue(ref selectedCandidate, value))
                {
                    OnPropertyChanged(nameof(CanAdd));
                    if (visualsLoaded)
                    {
                        LoadIconAsync(value?.FullPath);
                    }
                }
            }
        }

        public ImageSource TileIcon
        {
            get => tileIcon;
            private set => SetValue(ref tileIcon, value);
        }

        public ImageSource BannerImage
        {
            get => bannerImage;
            private set
            {
                if (SetValue(ref bannerImage, value))
                {
                    OnPropertyChanged(nameof(HasBannerImage));
                }
            }
        }

        public bool HasBannerImage => BannerImage != null;

        public Brush CardBorderBrush
        {
            get => cardBorderBrush;
            private set => SetValue(ref cardBorderBrush, value);
        }

        public Brush BannerBackgroundBrush
        {
            get => bannerBackgroundBrush;
            private set => SetValue(ref bannerBackgroundBrush, value);
        }

        public bool IsAlreadyInLibrary
        {
            get => isAlreadyInLibrary;
            set
            {
                if (SetValue(ref isAlreadyInLibrary, value))
                {
                    discoveredGame.IsAlreadyInLibrary = value;
                    OnPropertyChanged(nameof(CanAdd));
                }
            }
        }

        public bool IsBusy
        {
            get => isBusy;
            set
            {
                if (SetValue(ref isBusy, value))
                {
                    OnPropertyChanged(nameof(CanAdd));
                }
            }
        }

        public bool CanAdd => !IsAlreadyInLibrary && !IsBusy && SelectedCandidate != null;

        public bool IsCategoryPopupOpen
        {
            get => isCategoryPopupOpen;
            set
            {
                if (value)
                {
                    EnsureCategoriesInitialized();
                }

                SetValue(ref isCategoryPopupOpen, value);
            }
        }

        public ObservableCollection<SelectableCategoryItem> Categories { get; } =
            new ObservableCollection<SelectableCategoryItem>();

        public ObservableCollection<string> SelectedCategoryNames { get; } =
            new ObservableCollection<string>();

        public bool HasCategoriesInDb => allCategories != null && allCategories.Count > 0;
        public bool HasSelectedCategories => SelectedCategoryNames.Count > 0;

        public string RelativeDateLabel { get; }
        public string ExactDateTooltip { get; }

        public RelayCommand AddGameCommand { get; }
        public RelayCommand HideGameCommand { get; }
        public RelayCommand OpenFolderCommand { get; }

        public GameTileViewModel(
            DiscoveredGame discoveredGame,
            IReadOnlyList<Category> sortedCategories,
            HashSet<Guid> defaultCategorySet,
            IconExtractorService iconExtractor,
            Action<GameTileViewModel> onAddRequested,
            Action<GameTileViewModel> onHideRequested)
        {
            this.discoveredGame = discoveredGame ?? throw new ArgumentNullException(nameof(discoveredGame));
            this.iconExtractor = iconExtractor ?? throw new ArgumentNullException(nameof(iconExtractor));
            this.allCategories = sortedCategories ?? Array.Empty<Category>();
            this.onAddRequested = onAddRequested;
            this.onHideRequested = onHideRequested;

            gameName = discoveredGame.CleanedName;
            isAlreadyInLibrary = discoveredGame.IsAlreadyInLibrary;
            Candidates = new ObservableCollection<ExecutableCandidate>(discoveredGame.Candidates ?? new List<ExecutableCandidate>());
            selectedCandidate = Candidates.FirstOrDefault();

            selectedCategoryIds = new HashSet<Guid>();
            if (defaultCategorySet != null && defaultCategorySet.Count > 0 && allCategories.Count > 0)
            {
                for (var i = 0; i < allCategories.Count; i++)
                {
                    var cat = allCategories[i];
                    if (defaultCategorySet.Contains(cat.Id))
                    {
                        selectedCategoryIds.Add(cat.Id);
                        SelectedCategoryNames.Add(cat.Name);
                    }
                }
            }

            RelativeDateLabel = FormatRelativeDate(DiscoveredDate);
            ExactDateTooltip = DiscoveredDate == DateTime.MinValue
                ? string.Empty
                : DiscoveredDate.ToString("g");

            AddGameCommand = new RelayCommand(() => this.onAddRequested?.Invoke(this), () => CanAdd);
            HideGameCommand = new RelayCommand(() => this.onHideRequested?.Invoke(this));
            OpenFolderCommand = new RelayCommand(OpenFolder);

            ApplyAccentColor(this.iconExtractor.GetAccentColor(selectedCandidate?.FullPath, gameName));
        }

        public void EnsureVisualsLoaded()
        {
            var exePath = selectedCandidate?.FullPath;
            if (visualsLoaded && string.Equals(loadedExePath, exePath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            visualsLoaded = true;
            LoadIconAsync(exePath);
        }

        public List<Guid> GetSelectedCategoryIds()
        {
            return selectedCategoryIds.ToList();
        }

        private void EnsureCategoriesInitialized()
        {
            if (categoriesInitialized)
            {
                return;
            }

            categoriesInitialized = true;
            for (var i = 0; i < allCategories.Count; i++)
            {
                var cat = allCategories[i];
                var item = new SelectableCategoryItem
                {
                    Id = cat.Id,
                    Name = cat.Name,
                    IsSelected = selectedCategoryIds.Contains(cat.Id)
                };
                item.PropertyChanged += CategoryItemOnPropertyChanged;
                Categories.Add(item);
            }
        }

        private void CategoryItemOnPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SelectableCategoryItem.IsSelected) &&
                sender is SelectableCategoryItem item)
            {
                if (item.IsSelected)
                {
                    selectedCategoryIds.Add(item.Id);
                }
                else
                {
                    selectedCategoryIds.Remove(item.Id);
                }

                RefreshSelectedCategoryNames();
            }
        }

        private void RefreshSelectedCategoryNames()
        {
            SelectedCategoryNames.Clear();
            for (var i = 0; i < allCategories.Count; i++)
            {
                var cat = allCategories[i];
                if (selectedCategoryIds.Contains(cat.Id))
                {
                    SelectedCategoryNames.Add(cat.Name);
                }
            }
            OnPropertyChanged(nameof(HasSelectedCategories));
        }

        private void LoadIconAsync(string exePath)
        {
            loadedExePath = exePath;
            var requestVersion = Interlocked.Increment(ref visualLoadVersion);
            var folderPath = GameFolderPath;
            var fallbackKey = GameName;

            iconExtractor.GetTileVisualInfoAsync(exePath, folderPath, fallbackKey).ContinueWith(t =>
            {
                if (t.Status != TaskStatus.RanToCompletion || t.Result == null)
                {
                    return;
                }

                if (Volatile.Read(ref visualLoadVersion) != requestVersion)
                {
                    return;
                }

                var visual = t.Result;
                var dispatcher = Application.Current?.Dispatcher;
                Action apply = () =>
                {
                    if (Volatile.Read(ref visualLoadVersion) != requestVersion)
                    {
                        return;
                    }

                    TileIcon = visual.Icon;
                    BannerImage = visual.BannerImage;
                    ApplyAccentColor(visual.AccentColor);
                };

                if (dispatcher != null && !dispatcher.CheckAccess())
                {
                    dispatcher.BeginInvoke(apply, DispatcherPriority.Background);
                }
                else
                {
                    apply();
                }
            }, TaskScheduler.Default);
        }

        private void ApplyAccentColor(Color accent)
        {
            var brushes = AccentBrushCache.GetOrAdd(accent, CreateFrozenBrushes);
            CardBorderBrush = brushes.BorderBrush;
            BannerBackgroundBrush = brushes.BannerBrush;
        }

        private static CachedTileBrushes CreateFrozenBrushes(Color accent)
        {
            var borderBrush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0.55, 0.55)
            };
            borderBrush.GradientStops.Add(new GradientStop(Color.FromArgb(230, accent.R, accent.G, accent.B), 0.0));
            borderBrush.GradientStops.Add(new GradientStop(Color.FromArgb(120, accent.R, accent.G, accent.B), 0.35));
            borderBrush.GradientStops.Add(new GradientStop(Color.FromArgb(44, 255, 255, 255), 0.78));
            borderBrush.GradientStops.Add(new GradientStop(Color.FromArgb(30, 255, 255, 255), 1.0));
            borderBrush.Freeze();

            var bannerBrush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1)
            };
            bannerBrush.GradientStops.Add(new GradientStop(Color.FromArgb(72, accent.R, accent.G, accent.B), 0.0));
            bannerBrush.GradientStops.Add(new GradientStop(Color.FromArgb(42, accent.R, accent.G, accent.B), 0.55));
            bannerBrush.GradientStops.Add(new GradientStop(Color.FromArgb(55, 34, 38, 56), 1.0));
            bannerBrush.Freeze();

            return new CachedTileBrushes
            {
                BorderBrush = borderBrush,
                BannerBrush = bannerBrush
            };
        }

        private void OpenFolder()
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(GameFolderPath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = GameFolderPath,
                        UseShellExecute = true
                    });
                }
            }
            catch
            {
                // Ignore explorer launch errors
            }
        }

        private static string FormatRelativeDate(DateTime date)
        {
            if (date == DateTime.MinValue)
            {
                return string.Empty;
            }

            var today = DateTime.Today;
            var days = (today - date.Date).Days;

            if (days <= 0)
            {
                return ResourceProvider.GetString("LOCAutoGameFinder_DateToday");
            }
            if (days == 1)
            {
                return ResourceProvider.GetString("LOCAutoGameFinder_DateYesterday");
            }
            if (days < 30)
            {
                var fmt = ResourceProvider.GetString("LOCAutoGameFinder_DateDaysAgoFormat");
                return string.Format(fmt, days);
            }

            return date.ToString("d");
        }
    }
}
