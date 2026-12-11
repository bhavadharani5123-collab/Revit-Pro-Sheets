using System.Windows;
using System.Windows.Input;

namespace Pro_Sheets.Views
{
    public partial class AdvancedOptionsWindow : Window
    {
        public AdvancedOptionsWindow()
        {
            InitializeComponent();
        }

        private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
                DragMove();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
