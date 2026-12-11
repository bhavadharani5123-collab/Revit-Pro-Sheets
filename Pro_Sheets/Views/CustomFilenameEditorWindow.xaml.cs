using System.Windows;
using System.Windows.Input;
using Pro_Sheets.Models;
using Pro_Sheets.ViewModels;

namespace Pro_Sheets.Views
{
    public partial class CustomFilenameEditorWindow : Window
    {
        public CustomFilenameEditorViewModel ViewModel { get; }

        public CustomFilenameTemplate ResultTemplate { get; private set; }

        public CustomFilenameEditorWindow(CustomFilenameEditorViewModel vm)
        {
            InitializeComponent();
            ViewModel = vm;
            DataContext = vm;
            ResultTemplate = vm.BuildTemplate();
        }

        private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                DragMove();
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            ResultTemplate = ViewModel.BuildTemplate();
            DialogResult = true;
            Close();
        }

        private void AvailableParameters_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            ViewModel.AddParameter();
        }

        private void SelectedParameters_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            ViewModel.RemoveParameter();
        }

        private void CustomField_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ViewModel.AddCustomFieldCommand.Execute(null);
                e.Handled = true;
            }
        }

        private void CustomSeparator_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ViewModel.AddCustomSeparatorCommand.Execute(null);
                e.Handled = true;
            }
        }
    }
}
