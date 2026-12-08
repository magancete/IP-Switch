using Wpf.Ui.Controls;

namespace IPSwitch.Services
{
    /// <summary>
    /// Confirmation dialogs with the WPF-UI Fluent style.
    /// </summary>
    /// <remarks>
    /// Every window that shows dialogs must contain a <see cref="ContentDialogHost"/>.
    /// </remarks>
    public static class DialogService
    {
        /// <summary>Shows a confirmation dialog with a primary button and a "Cancel" button.</summary>
        /// <param name="host">Dialog host of the window showing it.</param>
        /// <param name="title">Dialog title.</param>
        /// <param name="message">Body text.</param>
        /// <param name="primaryButton">Text of the confirmation button.</param>
        /// <returns><see langword="true"/> if the user pressed the primary button.</returns>
        public static async Task<bool> ConfirmAsync(ContentDialogHost host, string title, string message, string primaryButton)
        {
            var dialog = new ContentDialog(host)
            {
                Title = title,
                Content = message,
                PrimaryButtonText = primaryButton,
                CloseButtonText = Loc.Get("Common_Cancel"),
                DefaultButton = ContentDialogButton.Close
            };

            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }

        /// <summary>
        /// Asks for a VLAN ID (0–4094; empty or 0 = no VLAN). "Apply" stays disabled while the value is invalid.
        /// </summary>
        /// <param name="host">Dialog host of the window showing it.</param>
        /// <param name="adapter">Adapter name, shown in the title.</param>
        /// <param name="current">Current VLAN ID, used as the initial value.</param>
        /// <returns>The VLAN ID, or <see langword="null"/> if cancelled.</returns>
        public static async Task<int?> AskVlanAsync(ContentDialogHost host, string adapter, int current)
        {
            var box = new TextBox
            {
                Text = current == 0 ? string.Empty : current.ToString(),
                PlaceholderText = Loc.Get("Vlan_Placeholder"),
                MinWidth = 260
            };
            var hint = new System.Windows.Controls.TextBlock
            {
                Text = Loc.Get("Vlan_DialogHint"),
                TextWrapping = System.Windows.TextWrapping.Wrap,
                Margin = new System.Windows.Thickness(0, 0, 0, 12),
                MaxWidth = 360
            };

            var dialog = new ContentDialog(host)
            {
                Title = Loc.Format("Vlan_DialogTitle", adapter),
                Content = new System.Windows.Controls.StackPanel { Children = { hint, box } },
                PrimaryButtonText = Loc.Get("Vlan_Apply"),
                CloseButtonText = Loc.Get("Common_Cancel"),
                DefaultButton = ContentDialogButton.Primary
            };
            box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = VlanService.TryParse(box.Text, out _);
            box.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };

            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;
            return VlanService.TryParse(box.Text, out int? id) ? id ?? 0 : null;
        }

        /// <summary>Shows an information dialog with a single "OK" button.</summary>
        /// <param name="host">Dialog host of the window showing it.</param>
        /// <param name="title">Dialog title.</param>
        /// <param name="message">Body text.</param>
        /// <returns>A task that completes when the dialog is closed.</returns>
        public static async Task ShowMessageAsync(ContentDialogHost host, string title, string message)
        {
            var dialog = new ContentDialog(host)
            {
                Title = title,
                Content = message,
                CloseButtonText = Loc.Get("Common_Ok"),
                DefaultButton = ContentDialogButton.Close
            };

            await dialog.ShowAsync();
        }
    }
}
