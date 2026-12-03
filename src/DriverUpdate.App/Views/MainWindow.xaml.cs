using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DriverUpdate.App.ViewModels;

namespace DriverUpdate.App.Views
{
    public partial class MainWindow : Window
    {
#if !NET35
        private bool _isSyncingExpanders;
#endif

        public MainWindow()
        {
            App.Log("MainWindow construtor iniciado.");
            InitializeComponent();
            App.Log("MainWindow InitializeComponent concluído.");

#if !NET35
            // A sincronizacao de Expanders e o menu de contexto dependem do DataGrid,
            // que nao existe no WPF 3.5 (alvo net35 usa ListView). Ver MainWindow.Net35.xaml.
            if (DataContext is MainViewModel vm)
            {
                vm.CategoryExpansionChanged += OnCategoryExpansionChanged;
                vm.AllCategoriesExpansionChanged += OnAllCategoriesExpansionChanged;
            }
#endif

            Loaded += async (s, e) =>
            {
                App.Log("MainWindow Loaded disparado.");
                if (DataContext is MainViewModel loadedVm)
                {
                    App.Log("Disparando ScanDriversAsync...");
                    await loadedVm.ScanDriversAsync();
                    App.Log($"ScanDriversAsync concluído. Drivers encontrados: {loadedVm.Drivers.Count}");
                }
            };
        }

#if !NET35
        private void OnCategoryExpansionChanged(string categoryName, bool isExpanded)
        {
            _isSyncingExpanders = true;
            try
            {
                foreach (var expander in FindVisualChildren<Expander>(DriversDataGrid))
                {
                    if (string.Equals(expander.Tag as string, categoryName, StringComparison.OrdinalIgnoreCase))
                    {
                        expander.IsExpanded = isExpanded;
                    }
                }
            }
            finally
            {
                _isSyncingExpanders = false;
            }
        }

        private void OnAllCategoriesExpansionChanged(bool isExpanded)
        {
            _isSyncingExpanders = true;
            try
            {
                foreach (var expander in FindVisualChildren<Expander>(DriversDataGrid))
                {
                    expander.IsExpanded = isExpanded;
                }
            }
            finally
            {
                _isSyncingExpanders = false;
            }
        }

        private void CategoryExpander_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is Expander expander &&
                expander.Tag is string categoryName &&
                DataContext is MainViewModel vm &&
                vm.CategoryExpandedStates.TryGetValue(categoryName, out bool isExpanded))
            {
                _isSyncingExpanders = true;
                try
                {
                    expander.IsExpanded = isExpanded;
                }
                finally
                {
                    _isSyncingExpanders = false;
                }
            }
        }

        private void CategoryExpander_Expanded(object sender, RoutedEventArgs e)
        {
            if (_isSyncingExpanders) return;
            if (sender is Expander expander && expander.Tag is string categoryName && DataContext is MainViewModel vm)
            {
                vm.SetCategoryExpandedState(categoryName, true);
            }
        }

        private void CategoryExpander_Collapsed(object sender, RoutedEventArgs e)
        {
            if (_isSyncingExpanders) return;
            if (sender is Expander expander && expander.Tag is string categoryName && DataContext is MainViewModel vm)
            {
                vm.SetCategoryExpandedState(categoryName, false);
            }
        }

        private void DataGridRow_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is DataGridRow row)
            {
                row.IsSelected = true;
                row.Focus();
            }
        }
#endif

        private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null) yield break;

            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T typedChild)
                {
                    yield return typedChild;
                }

                foreach (var descendant in FindVisualChildren<T>(child))
                {
                    yield return descendant;
                }
            }
        }
    }
}
