using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;

namespace FluxionJS_AVEditor
{
    public partial class SettingsWindow : Window
    {
        public SettingsWindow()
        {
            InitializeComponent();
            // Initialize theme combobox to current app theme
            var current = Application.Current?.RequestedThemeVariant ?? ThemeVariant.Dark;
            if (current == ThemeVariant.Light)
                ThemeComboBox.SelectedIndex = 1;
            else
                ThemeComboBox.SelectedIndex = 0;
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            if (Owner is MainWindow mw)
            {
                EngineFolderPathTextBlock.Text = mw.EngineFolderPathText;
            }
        }

        private void ThemeComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (sender is not ComboBox combo) return;
            Application.Current!.RequestedThemeVariant =
                combo.SelectedIndex == 0 ? ThemeVariant.Dark : ThemeVariant.Light;
        }

        private void OpenEngineFolderButton_Click(object? sender, RoutedEventArgs e)
        {
            if (Owner is MainWindow mw)
            {
                mw.OpenEngineFolder();
                EngineFolderPathTextBlock.Text = mw.EngineFolderPathText;
            }
        }
        private void EngineInfoButton_Click(object? sender, RoutedEventArgs e)
        {
            if (Owner is MainWindow mw)
            {
                mw.ShowEngineInfo();
            }
        }
        private void StartEngineButton_Click(object? sender, RoutedEventArgs e)
        {
            if (Owner is MainWindow mw)
            {
                mw.StartEngine();
            }
        }

        private void CloseButton_Click(object? sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
