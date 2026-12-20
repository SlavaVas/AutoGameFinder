using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using AutoGameFinder.Models;

namespace AutoGameFinder.Settings
{
    public class AutoGameFinderSettings : ObservableBase
    {
        public static readonly List<string> DefaultExcludedFolderNames = new List<string>
        {
            "_Downloads",
            "Downloads",
            "Temp",
            "Tmp",
            "Mods",
            "Backups",
            "Backup",
            "$RECYCLE.BIN",
            "System Volume Information",
            "_CommonRedist",
            "Redist",
            "Installers"
        };

        private ObservableCollection<ScanFolderConfig> scanFolders = new ObservableCollection<ScanFolderConfig>();
        private int maxScanDepth = 4;
        private List<string> excludedFolderNames = new List<string>(DefaultExcludedFolderNames);
        private List<Guid> defaultCategoryIds = new List<Guid>();
        private bool autoFetchMetadata = true;
        private bool extractExeIcon = true;
        private bool autoCleanGameNames = true;
        private List<string> customExeBlacklist = new List<string>();
        private List<string> customExeWhitelist = new List<string>();
        private List<string> ignoredFolderPaths = new List<string>();

        public ObservableCollection<ScanFolderConfig> ScanFolders
        {
            get => scanFolders;
            set => SetValue(ref scanFolders, value ?? new ObservableCollection<ScanFolderConfig>());
        }

        public int MaxScanDepth
        {
            get => maxScanDepth;
            set => SetValue(ref maxScanDepth, Math.Max(1, Math.Min(10, value)));
        }

        public List<string> ExcludedFolderNames
        {
            get => excludedFolderNames;
            set => SetValue(ref excludedFolderNames, value ?? new List<string>());
        }

        public List<Guid> DefaultCategoryIds
        {
            get => defaultCategoryIds;
            set => SetValue(ref defaultCategoryIds, value ?? new List<Guid>());
        }

        public bool AutoFetchMetadata
        {
            get => autoFetchMetadata;
            set => SetValue(ref autoFetchMetadata, value);
        }

        public bool ExtractExeIcon
        {
            get => extractExeIcon;
            set => SetValue(ref extractExeIcon, value);
        }

        public bool AutoCleanGameNames
        {
            get => autoCleanGameNames;
            set => SetValue(ref autoCleanGameNames, value);
        }

        public List<string> CustomExeBlacklist
        {
            get => customExeBlacklist;
            set => SetValue(ref customExeBlacklist, value ?? new List<string>());
        }

        public List<string> CustomExeWhitelist
        {
            get => customExeWhitelist;
            set => SetValue(ref customExeWhitelist, value ?? new List<string>());
        }

        public List<string> IgnoredFolderPaths
        {
            get => ignoredFolderPaths;
            set => SetValue(ref ignoredFolderPaths, value ?? new List<string>());
        }
    }
}
