using System.Windows;
using System.Windows.Controls;
using AutoGameFinder.ViewModels;

namespace AutoGameFinder.Views
{
    public partial class ScannerView : UserControl
    {
        public ScannerView()
        {
            InitializeComponent();
        }

        private void TileBorder_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement element && element.DataContext is GameTileViewModel tile)
            {
                tile.EnsureVisualsLoaded();
            }
        }

        private void TileBorder_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is GameTileViewModel tile)
            {
                tile.EnsureVisualsLoaded();
            }
        }
    }
}
