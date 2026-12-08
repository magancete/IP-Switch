using IPSwitch.Services;
using IPSwitch.Windows;
using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;

namespace IPSwitch.Pages
{
    /// <summary>
    /// IPv4 routing table (<see cref="RouteService"/>): shows the routes and lets the user add and delete static ones.
    /// </summary>
    /// <remarks>
    /// Routes that Windows maintains by itself (on-link, loopback, multicast, broadcast) are hidden unless requested.
    /// The table is read on a background thread every time the page is shown.
    /// </remarks>
    public partial class RoutesPage : Page
    {
        private List<RouteEntry> _routes = new();

        private static MainWindow? Main => Application.Current.MainWindow as MainWindow;

        /// <summary>Creates the page.</summary>
        public RoutesPage()
        {
            InitializeComponent();
            ApplyColumnHeaders();

            Loaded += async (_, _) =>
            {
                Loc.LanguageChanged += OnLanguageChanged;
                ApplyColumnHeaders();
                await RefreshAsync();
            };
            Unloaded += (_, _) => Loc.LanguageChanged -= OnLanguageChanged;
        }

        private async void OnLanguageChanged(object? sender, EventArgs e)
        {
            ApplyColumnHeaders();
            await RefreshAsync();
        }

        private void ApplyColumnHeaders()
        {
            ColDestination.Header = Loc.Get("Routes_ColDestination");
            ColGateway.Header = Loc.Get("Routes_ColGateway");
            ColInterface.Header = Loc.Get("Col_Interface");
            ColMetric.Header = Loc.Get("Routes_ColMetric");
            ColPersistent.Header = Loc.Get("Routes_ColPersistent");
        }

        private async Task RefreshAsync()
        {
            string onLink = Loc.Get("Routes_OnLink");
            _routes = await Task.Run(RouteService.GetRoutes);
            foreach (var route in _routes)
                route.GatewayText = route.Gateway == "0.0.0.0" || route.Gateway.Length == 0 ? onLink : route.Gateway;
            ShowRoutes();
        }

        private void ShowRoutes()
        {
            bool showSystem = ShowSystemBox.IsChecked == true;
            var visible = _routes.Where(r => showSystem || !r.IsSystem).ToList();
            RoutesGrid.ItemsSource = visible;
            RoutesGrid.Visibility = visible.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Visibility = visible.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnShowSystemClick(object sender, RoutedEventArgs e) => ShowRoutes();

        private async void OnRefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();

        private async void OnDeleteClick(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not RouteEntry route || Main == null) return;

            bool confirmed = await Main.ConfirmAsync(Loc.Get("Common_Delete"),
                Loc.Format("Routes_DeleteConfirm", route.Destination, route.GatewayText, route.Interface), Loc.Get("Common_Delete"));
            if (!confirmed) return;

            var result = await RouteService.DeleteAsync(route);
            Notify(result, Loc.Format("Routes_Deleted", route.Destination));
            await RefreshAsync();
        }

        private async void OnAddClick(object sender, RoutedEventArgs e)
        {
            if (Main == null) return;

            var adapters = await Task.Run(NetworkService.GetNetworkInterfaces);
            var destination = new Wpf.Ui.Controls.TextBox { PlaceholderText = "10.0.0.0/8", Margin = new Thickness(0, 4, 0, 12) };
            var gateway = new Wpf.Ui.Controls.TextBox { PlaceholderText = "192.168.1.1", Margin = new Thickness(0, 4, 0, 12) };
            var adapter = new ComboBox { ItemsSource = adapters, SelectedIndex = adapters.Count > 0 ? 0 : -1, Margin = new Thickness(0, 4, 0, 12) };
            var metric = new Wpf.Ui.Controls.TextBox { Text = "1", Margin = new Thickness(0, 4, 0, 12) };
            var persistent = new CheckBox { Content = Loc.Get("Routes_Persistent"), IsChecked = true };

            var panel = new StackPanel { MinWidth = 320 };
            void Add(string text, UIElement control)
            {
                panel.Children.Add(new System.Windows.Controls.TextBlock { Text = text });
                panel.Children.Add(control);
            }
            Add(Loc.Get("Routes_Destination"), destination);
            Add(Loc.Get("Routes_Gateway"), gateway);
            Add(Loc.Get("Col_Interface"), adapter);
            Add(Loc.Get("Routes_ColMetric"), metric);
            panel.Children.Add(persistent);

            var error = new System.Windows.Controls.TextBlock
            {
                Text = Loc.Get("Routes_Invalid"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 0),
                Foreground = (System.Windows.Media.Brush)FindResource("SystemFillColorCriticalBrush"),
                Visibility = Visibility.Collapsed
            };
            panel.Children.Add(error);

            var dialog = new ContentDialog(Main.RootContentDialog)
            {
                Title = Loc.Get("Routes_Add"),
                Content = panel,
                PrimaryButtonText = Loc.Get("Routes_Add"),
                CloseButtonText = Loc.Get("Common_Cancel"),
                DefaultButton = ContentDialogButton.Primary
            };

            string prefix = string.Empty;
            int metricValue = 1;
            bool IsValid() =>
                RouteService.TryNormalizePrefix(destination.Text, out prefix) &&
                IpUtils.IsValidIPv4(gateway.Text.Trim()) &&
                adapter.SelectedItem is string &&
                int.TryParse(metric.Text.Trim(), out metricValue) && metricValue is >= 1 and <= 9999;

            // A disabled primary button is hidden by the dialog template, so the dialog validates when accepting
            // instead: it stays open and explains what is wrong
            dialog.Closing += (_, args) =>
            {
                if (args.Result != ContentDialogResult.Primary || IsValid()) return;
                args.Cancel = true;
                error.Visibility = Visibility.Visible;
            };
            destination.Loaded += (_, _) => destination.Focus();

            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            var result = await RouteService.AddAsync(prefix, gateway.Text.Trim(), (string)adapter.SelectedItem, metricValue,
                persistent.IsChecked == true);
            Notify(result, Loc.Format("Routes_Added", prefix));
            await RefreshAsync();
        }

        private static void Notify(CommandResult result, string successMessage) =>
            Main?.ShowNotification(
                Loc.Get(result.Success ? "Notify_Success" : "Notify_Error"),
                result.Success ? successMessage : result.Message,
                result.Success ? ControlAppearance.Success : ControlAppearance.Danger);
    }
}
