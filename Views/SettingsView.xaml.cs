using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using DesktopAssistant.Core;

namespace DesktopAssistant.Views
{
    public partial class SettingsView : UserControl
    {
        public SettingsView()
        {
            InitializeComponent();
        }

        private void OnOpenFolder(object sender, RoutedEventArgs e)
        {
            var path = (DataContext as AppState)?.DataFolder;
            if (string.IsNullOrEmpty(path)) return;

            try
            {
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"")
                {
                    UseShellExecute = true
                });
            }
            catch
            {
                // 打不开资源管理器时忽略
            }
        }
    }
}
