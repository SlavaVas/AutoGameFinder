using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using AutoGameFinder.ViewModels;

namespace AutoGameFinder.Views
{
    public partial class ScannerView : UserControl
    {
        private const int ActionBarModeFull = 0;
        private const int ActionBarModeCompactSecondary = 1;
        private const int ActionBarModeAllIconsSingleRow = 2;
        private const int ActionBarModeStackedWithAddText = 3;
        private const int ActionBarModeStackedAllIcons = 4;

        private const double ButtonGap = 8.0;
        private const double IconSize = 14.0;
        private const double StackedSecondaryIconSize = 13.0;
        private const double PrimaryButtonHeight = 34.0;
        private const double StackedSecondaryButtonHeight = 28.0;
        private const double IconOnlyButtonWidth = 34.0;
        private const double WidthSafetyMargin = 4.0;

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

            if (sender is FrameworkElement element && element.FindName("ActionBarGrid") is Grid actionBar)
            {
                UpdateActionBarLayout(actionBar);
            }
        }

        private void ActionBar_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is Grid actionBar)
            {
                UpdateActionBarLayout(actionBar);
            }
        }

        private void ActionBar_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (sender is Grid actionBar)
            {
                UpdateActionBarLayout(actionBar);
            }
        }

        private void AddedBadge_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (sender is FrameworkElement badge && badge.Parent is Grid actionBar)
            {
                UpdateActionBarLayout(actionBar);
            }
        }

        private static void UpdateActionBarLayout(Grid actionBar)
        {
            double availableWidth = actionBar.ActualWidth;
            if (availableWidth <= 0)
            {
                return;
            }

            var addButton = actionBar.FindName("AddButton") as Button;
            var addIcon = actionBar.FindName("AddButtonIcon") as Path;
            var addText = actionBar.FindName("AddButtonText") as TextBlock;
            var addedBadge = actionBar.FindName("AddedBadge") as Border;
            var addedBadgeText = actionBar.FindName("AddedBadgeText") as TextBlock;
            var hideButton = actionBar.FindName("HideButton") as Button;
            var hideIcon = actionBar.FindName("HideButtonIcon") as Path;
            var hideText = actionBar.FindName("HideButtonText") as TextBlock;
            var openButton = actionBar.FindName("OpenFolderButton") as Button;
            var openIcon = actionBar.FindName("OpenFolderButtonIcon") as Path;
            var openText = actionBar.FindName("OpenFolderButtonText") as TextBlock;

            if (addButton == null || addIcon == null || addText == null ||
                hideButton == null || hideIcon == null || hideText == null ||
                openButton == null || openIcon == null || openText == null)
            {
                return;
            }

            bool showBadge = addedBadge != null && addedBadge.Visibility == Visibility.Visible;
            double primaryFullWidth = showBadge
                ? 2.0 + 20.0 + MeasureTextWidth(addedBadgeText) + WidthSafetyMargin
                : 2.0 + 24.0 + IconSize + 7.0 + MeasureTextWidth(addText) + WidthSafetyMargin;

            double hideFullWidth = 2.0 + 22.0 + IconSize + 6.0 + MeasureTextWidth(hideText) + WidthSafetyMargin;
            double openFullWidth = 2.0 + 22.0 + IconSize + 6.0 + MeasureTextWidth(openText) + WidthSafetyMargin;

            double fullModeRequiredWidth = primaryFullWidth + ButtonGap + hideFullWidth + ButtonGap + openFullWidth;
            double compactSecondaryRequiredWidth = primaryFullWidth + ButtonGap + IconOnlyButtonWidth + ButtonGap + IconOnlyButtonWidth;
            double allIconsSingleRowRequiredWidth = IconOnlyButtonWidth + ButtonGap + IconOnlyButtonWidth + ButtonGap + IconOnlyButtonWidth;

            int newMode;
            if (availableWidth >= fullModeRequiredWidth)
            {
                newMode = ActionBarModeFull;
            }
            else if (availableWidth >= compactSecondaryRequiredWidth)
            {
                newMode = ActionBarModeCompactSecondary;
            }
            else if (availableWidth >= allIconsSingleRowRequiredWidth)
            {
                newMode = ActionBarModeAllIconsSingleRow;
            }
            else if (availableWidth >= primaryFullWidth)
            {
                newMode = ActionBarModeStackedWithAddText;
            }
            else
            {
                newMode = ActionBarModeStackedAllIcons;
            }

            if (actionBar.Tag is int currentMode && currentMode == newMode)
            {
                return;
            }

            actionBar.Tag = newMode;

            bool isStacked = newMode == ActionBarModeStackedWithAddText || newMode == ActionBarModeStackedAllIcons;
            bool showSecondaryText = newMode == ActionBarModeFull;
            bool showAddText = newMode == ActionBarModeFull ||
                               newMode == ActionBarModeCompactSecondary ||
                               newMode == ActionBarModeStackedWithAddText;

            if (actionBar.ColumnDefinitions.Count >= 3)
            {
                actionBar.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
                actionBar.ColumnDefinitions[1].Width = isStacked ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
                actionBar.ColumnDefinitions[2].Width = isStacked ? new GridLength(0) : GridLength.Auto;
            }

            Grid.SetRow(addButton, 0);
            Grid.SetColumn(addButton, 0);
            Grid.SetColumnSpan(addButton, isStacked ? 2 : 1);

            if (addedBadge != null)
            {
                Grid.SetRow(addedBadge, 0);
                Grid.SetColumn(addedBadge, 0);
                Grid.SetColumnSpan(addedBadge, isStacked ? 2 : 1);
            }

            addText.Visibility = showAddText ? Visibility.Visible : Visibility.Collapsed;
            addIcon.Margin = showAddText ? new Thickness(0, 0, 7, 0) : new Thickness(0);
            addButton.Padding = showAddText ? new Thickness(12, 0, 12, 0) : new Thickness(0);

            if (isStacked)
            {
                Grid.SetRow(hideButton, 1);
                Grid.SetColumn(hideButton, 0);
                hideButton.Margin = new Thickness(0, 6, 3, 0);
                hideButton.Width = double.NaN;
                hideButton.Height = StackedSecondaryButtonHeight;
                hideButton.Padding = new Thickness(0);
                hideIcon.Width = StackedSecondaryIconSize;
                hideIcon.Height = StackedSecondaryIconSize;
                hideIcon.Margin = new Thickness(0);
                hideText.Visibility = Visibility.Collapsed;

                Grid.SetRow(openButton, 1);
                Grid.SetColumn(openButton, 1);
                openButton.Margin = new Thickness(3, 6, 0, 0);
                openButton.Width = double.NaN;
                openButton.Height = StackedSecondaryButtonHeight;
                openButton.Padding = new Thickness(0);
                openIcon.Width = StackedSecondaryIconSize;
                openIcon.Height = StackedSecondaryIconSize;
                openIcon.Margin = new Thickness(0);
                openText.Visibility = Visibility.Collapsed;
            }
            else
            {
                Grid.SetRow(hideButton, 0);
                Grid.SetColumn(hideButton, 1);
                hideButton.Margin = new Thickness(ButtonGap, 0, 0, 0);
                hideButton.Height = PrimaryButtonHeight;
                hideText.Visibility = showSecondaryText ? Visibility.Visible : Visibility.Collapsed;
                hideIcon.Width = IconSize;
                hideIcon.Height = IconSize;
                hideIcon.Margin = showSecondaryText ? new Thickness(0, 0, 6, 0) : new Thickness(0);
                hideButton.Padding = showSecondaryText ? new Thickness(11, 0, 11, 0) : new Thickness(0);
                hideButton.Width = showSecondaryText ? double.NaN : IconOnlyButtonWidth;

                Grid.SetRow(openButton, 0);
                Grid.SetColumn(openButton, 2);
                openButton.Margin = new Thickness(ButtonGap, 0, 0, 0);
                openButton.Height = PrimaryButtonHeight;
                openText.Visibility = showSecondaryText ? Visibility.Visible : Visibility.Collapsed;
                openIcon.Width = IconSize;
                openIcon.Height = IconSize;
                openIcon.Margin = showSecondaryText ? new Thickness(0, 0, 6, 0) : new Thickness(0);
                openButton.Padding = showSecondaryText ? new Thickness(11, 0, 11, 0) : new Thickness(0);
                openButton.Width = showSecondaryText ? double.NaN : IconOnlyButtonWidth;
            }
        }

        private static double MeasureTextWidth(TextBlock textBlock)
        {
            if (textBlock == null || string.IsNullOrEmpty(textBlock.Text))
            {
                return 0;
            }

            var typeface = new Typeface(
                textBlock.FontFamily,
                textBlock.FontStyle,
                textBlock.FontWeight,
                textBlock.FontStretch);

            var dpi = VisualTreeHelper.GetDpi(textBlock);
            var formatted = new FormattedText(
                textBlock.Text,
                CultureInfo.CurrentUICulture,
                textBlock.FlowDirection,
                typeface,
                textBlock.FontSize,
                Brushes.Black,
                dpi.PixelsPerDip);

            return Math.Ceiling(formatted.WidthIncludingTrailingWhitespace);
        }
    }
}
