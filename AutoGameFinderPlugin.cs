using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using AutoGameFinder.Services;
using AutoGameFinder.Settings;
using AutoGameFinder.ViewModels;
using AutoGameFinder.Views;
using Playnite.SDK;
using Playnite.SDK.Plugins;

namespace AutoGameFinder
{
    public class AutoGameFinderPlugin : GenericPlugin
    {
        private static readonly ILogger Logger = LogManager.GetLogger();

        public override Guid Id { get; } = Guid.Parse("b9e7a4c2-6f18-4d3a-9c52-8e14b7f03a21");

        public AutoGameFinderSettingsViewModel SettingsViewModel { get; }

        private readonly ExecutableScorerService scorerService;
        private readonly FolderScannerService scannerService;
        private readonly LibraryMatcherService matcherService;
        private readonly IconExtractorService iconExtractor;
        private readonly MetadataFetcherService metadataFetcher;
        private readonly GameImportService importService;

        private ScannerViewModel scannerViewModel;
        private ScannerView sidebarScannerView;

        public AutoGameFinderPlugin(IPlayniteAPI api) : base(api)
        {
            Properties = new GenericPluginProperties
            {
                HasSettings = true
            };

            SettingsViewModel = new AutoGameFinderSettingsViewModel(this);
            scorerService = new ExecutableScorerService();
            scannerService = new FolderScannerService(scorerService);
            matcherService = new LibraryMatcherService();
            iconExtractor = new IconExtractorService();
            metadataFetcher = new MetadataFetcherService(api);
            importService = new GameImportService(api, iconExtractor, metadataFetcher);
        }

        public override IEnumerable<SidebarItem> GetSidebarItems()
        {
            yield return new SidebarItem
            {
                Title = ResourceProvider.GetString("LOCAutoGameFinder_QuickAddMenu"),
                Type = SiderbarItemType.View,
                Icon = GetResourcePath("FastAdd.png") ?? GetResourcePath("icon.png"),
                IconPadding = new Thickness(3),
                Visible = true,
                Opened = () =>
                {
                    EnsureScannerViewModel();
                    if (sidebarScannerView == null)
                    {
                        sidebarScannerView = new ScannerView
                        {
                            DataContext = scannerViewModel
                        };
                    }

                    scannerViewModel.EnsureInitialScan();
                    return sidebarScannerView;
                }
            };
        }

        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            yield return new MainMenuItem
            {
                Description = ResourceProvider.GetString("LOCAutoGameFinder_QuickAddMenu"),
                MenuSection = "@",
                Icon = GetResourcePath("FastAdd.png") ?? GetResourcePath("icon.png"),
                Action = _ => OpenQuickAddWindow()
            };
        }

        public override ISettings GetSettings(bool firstRunSettings)
        {
            return SettingsViewModel;
        }

        public override UserControl GetSettingsView(bool firstRunSettings)
        {
            return new SettingsView();
        }

        public void OnSettingsSaved()
        {
            scannerViewModel?.OnSettingsUpdated();
        }

        private void EnsureScannerViewModel()
        {
            if (scannerViewModel == null)
            {
                scannerViewModel = new ScannerViewModel(
                    this,
                    scannerService,
                    matcherService,
                    iconExtractor,
                    importService);
            }
        }

        private void OpenQuickAddWindow()
        {
            try
            {
                EnsureScannerViewModel();

                var window = PlayniteApi.Dialogs.CreateWindow(new WindowCreationOptions
                {
                    ShowMinimizeButton = false,
                    ShowMaximizeButton = true,
                    ShowCloseButton = true
                });

                window.Title = ResourceProvider.GetString("LOCAutoGameFinder_QuickAddWindowTitle");
                window.Width = 1360;
                window.Height = 760;
                window.MinWidth = 960;
                window.MinHeight = 520;
                window.Owner = PlayniteApi.Dialogs.GetCurrentAppWindow();
                window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                window.ShowInTaskbar = false;
                window.Content = new ScannerView
                {
                    DataContext = scannerViewModel
                };

                scannerViewModel.EnsureInitialScan();
                window.ShowDialog();
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "AutoGameFinder: Failed to open Quick Add window.");
            }
        }

        private static string GetResourcePath(string fileName)
        {
            var pluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            var fullPath = Path.Combine(pluginDir ?? string.Empty, "Resources", fileName);
            return File.Exists(fullPath) ? fullPath : null;
        }
    }
}
