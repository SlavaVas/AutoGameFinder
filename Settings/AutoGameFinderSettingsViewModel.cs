using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using AutoGameFinder.Models;
using Playnite.SDK;
using Playnite.SDK.Data;

namespace AutoGameFinder.Settings
{
    public class SelectableCategoryItem : ObservableBase
    {
        private bool isSelected;

        public Guid Id { get; set; }
        public string Name { get; set; }

        public bool IsSelected
        {
            get => isSelected;
            set => SetValue(ref isSelected, value);
        }
    }

    public class AutoGameFinderSettingsViewModel : ObservableBase, ISettings
    {
        private readonly AutoGameFinderPlugin plugin;
        private AutoGameFinderSettings editingClone;
        private AutoGameFinderSettings settings;

        private string excludedFoldersText = string.Empty;
        private string customBlacklistText = string.Empty;
        private string customWhitelistText = string.Empty;

        public AutoGameFinderSettings Settings
        {
            get => settings;
            set => SetValue(ref settings, value);
        }

        public ObservableCollection<SelectableCategoryItem> AvailableCategories { get; } =
            new ObservableCollection<SelectableCategoryItem>();

        public ObservableCollection<string> IgnoredFolders { get; } =
            new ObservableCollection<string>();

        public string ExcludedFoldersText
        {
            get => excludedFoldersText;
            set => SetValue(ref excludedFoldersText, value);
        }

        public string CustomBlacklistText
        {
            get => customBlacklistText;
            set => SetValue(ref customBlacklistText, value);
        }

        public string CustomWhitelistText
        {
            get => customWhitelistText;
            set => SetValue(ref customWhitelistText, value);
        }

        public bool HasIgnoredFolders => IgnoredFolders.Count > 0;

        public RelayCommand AddFolderCommand { get; }
        public RelayCommand<ScanFolderConfig> RemoveFolderCommand { get; }
        public RelayCommand ResetExeRulesCommand { get; }
        public RelayCommand<string> RestoreIgnoredFolderCommand { get; }
        public RelayCommand ClearIgnoreListCommand { get; }

        public AutoGameFinderSettingsViewModel(AutoGameFinderPlugin plugin)
        {
            this.plugin = plugin;

            var savedSettings = plugin.LoadPluginSettings<AutoGameFinderSettings>();
            Settings = savedSettings ?? new AutoGameFinderSettings();
            EnsureDefaults();

            AddFolderCommand = new RelayCommand(AddFolder);
            RemoveFolderCommand = new RelayCommand<ScanFolderConfig>(RemoveFolder);
            ResetExeRulesCommand = new RelayCommand(ResetExeRules);
            RestoreIgnoredFolderCommand = new RelayCommand<string>(RestoreIgnoredFolder);
            ClearIgnoreListCommand = new RelayCommand(ClearIgnoreList);

            IgnoredFolders.CollectionChanged += (s, e) => OnPropertyChanged(nameof(HasIgnoredFolders));
        }

        private void EnsureDefaults()
        {
            if (Settings.ScanFolders == null)
            {
                Settings.ScanFolders = new ObservableCollection<ScanFolderConfig>();
            }
            if (Settings.ExcludedFolderNames == null)
            {
                Settings.ExcludedFolderNames = new List<string>(AutoGameFinderSettings.DefaultExcludedFolderNames);
            }
            if (Settings.DefaultCategoryIds == null)
            {
                Settings.DefaultCategoryIds = new List<Guid>();
            }
            if (Settings.CustomExeBlacklist == null)
            {
                Settings.CustomExeBlacklist = new List<string>();
            }
            if (Settings.CustomExeWhitelist == null)
            {
                Settings.CustomExeWhitelist = new List<string>();
            }
            if (Settings.IgnoredFolderPaths == null)
            {
                Settings.IgnoredFolderPaths = new List<string>();
            }
        }

        public void BeginEdit()
        {
            editingClone = Serialization.GetClone(Settings);
            SyncViewFromSettings();
        }

        public void CancelEdit()
        {
            Settings = editingClone;
            EnsureDefaults();
            SyncViewFromSettings();
        }

        public void EndEdit()
        {
            SyncSettingsFromView();
            plugin.SavePluginSettings(Settings);
            plugin.OnSettingsSaved();
        }

        public bool VerifySettings(out List<string> errors)
        {
            errors = new List<string>();
            return true;
        }

        public void AddIgnoredFolder(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath))
            {
                return;
            }

            var normalized = NormalizePath(folderPath);
            if (!Settings.IgnoredFolderPaths.Any(p => string.Equals(NormalizePath(p), normalized, StringComparison.OrdinalIgnoreCase)))
            {
                Settings.IgnoredFolderPaths.Add(folderPath);
                plugin.SavePluginSettings(Settings);
                SyncIgnoredFolders();
            }
        }

        private void SyncViewFromSettings()
        {
            ExcludedFoldersText = string.Join(Environment.NewLine, Settings.ExcludedFolderNames ?? new List<string>());
            CustomBlacklistText = string.Join(Environment.NewLine, Settings.CustomExeBlacklist ?? new List<string>());
            CustomWhitelistText = string.Join(Environment.NewLine, Settings.CustomExeWhitelist ?? new List<string>());

            AvailableCategories.Clear();
            var selectedSet = new HashSet<Guid>(Settings.DefaultCategoryIds ?? new List<Guid>());
            var dbCategories = plugin.PlayniteApi?.Database?.Categories;
            if (dbCategories != null)
            {
                foreach (var category in dbCategories.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    AvailableCategories.Add(new SelectableCategoryItem
                    {
                        Id = category.Id,
                        Name = category.Name,
                        IsSelected = selectedSet.Contains(category.Id)
                    });
                }
            }

            SyncIgnoredFolders();
        }

        private void SyncIgnoredFolders()
        {
            IgnoredFolders.Clear();
            if (Settings.IgnoredFolderPaths != null)
            {
                foreach (var path in Settings.IgnoredFolderPaths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                {
                    IgnoredFolders.Add(path);
                }
            }
            OnPropertyChanged(nameof(HasIgnoredFolders));
        }

        private void SyncSettingsFromView()
        {
            Settings.ExcludedFolderNames = ParseLines(ExcludedFoldersText);
            Settings.CustomExeBlacklist = ParseLines(CustomBlacklistText);
            Settings.CustomExeWhitelist = ParseLines(CustomWhitelistText);
            Settings.DefaultCategoryIds = AvailableCategories
                .Where(c => c.IsSelected)
                .Select(c => c.Id)
                .ToList();
            Settings.IgnoredFolderPaths = IgnoredFolders.ToList();
        }

        private void AddFolder()
        {
            var selected = plugin.PlayniteApi.Dialogs.SelectFolder();
            if (string.IsNullOrWhiteSpace(selected))
            {
                return;
            }

            var normalized = NormalizePath(selected);
            if (!Settings.ScanFolders.Any(f => string.Equals(NormalizePath(f.Path), normalized, StringComparison.OrdinalIgnoreCase)))
            {
                Settings.ScanFolders.Add(new ScanFolderConfig
                {
                    Path = selected,
                    IsEnabled = true
                });
            }
        }

        private void RemoveFolder(ScanFolderConfig folder)
        {
            if (folder != null)
            {
                Settings.ScanFolders.Remove(folder);
            }
        }

        private void ResetExeRules()
        {
            CustomBlacklistText = string.Empty;
            CustomWhitelistText = string.Empty;
            ExcludedFoldersText = string.Join(Environment.NewLine, AutoGameFinderSettings.DefaultExcludedFolderNames);
        }

        private void RestoreIgnoredFolder(string folderPath)
        {
            if (!string.IsNullOrWhiteSpace(folderPath))
            {
                IgnoredFolders.Remove(folderPath);
            }
        }

        private void ClearIgnoreList()
        {
            IgnoredFolders.Clear();
        }

        private static List<string> ParseLines(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return new List<string>();
            }

            return text
                .Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .Where(line => !string.IsNullOrEmpty(line))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static string NormalizePath(string path)
        {
            return (path ?? string.Empty).Trim().TrimEnd('\\', '/');
        }
    }
}
