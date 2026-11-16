using System;
using System.Windows;
using DriverUpdate.App.ViewModels;

namespace DriverUpdate.App.Views
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            App.Log("MainWindow construtor iniciado.");
            InitializeComponent();
            App.Log("MainWindow InitializeComponent concluído.");

            Loaded += async (s, e) =>
            {
                App.Log("MainWindow Loaded disparado.");
                if (DataContext is MainViewModel vm)
                {
                    App.Log("Disparando ScanDriversAsync...");
                    await vm.ScanDriversAsync();
                    App.Log($"ScanDriversAsync concluído. Drivers encontrados: {vm.Drivers.Count}");
                }
            };
        }
    }
}
