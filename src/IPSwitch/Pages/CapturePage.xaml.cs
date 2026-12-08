using IPSwitch.Services;
using IPSwitch.Windows;
using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Wpf.Ui.Controls;

namespace IPSwitch.Pages
{
    /// <summary>
    /// Packet capture (<see cref="PacketCapture"/>, <see cref="PacketParser"/>): live list of the IPv4 packets of a local
    /// address, quick filter, detail of the selected packet, and opening and saving <c>.pcap</c> files.
    /// </summary>
    /// <remarks>
    /// The capture keeps running while the user visits other pages (to capture a ping from Tools, for instance) and
    /// stops by itself at <see cref="MaxPackets"/>. Packets are received on a background thread and added to the
    /// list in batches by a timer, so a busy network does not block the window.
    /// </remarks>
    public partial class CapturePage : Page
    {
        /// <summary>Packets kept in memory; the capture stops when it gets there.</summary>
        public const int MaxPackets = 50000;

        private const int MaxPerTick = 2000;

        private readonly ObservableCollection<CapturedPacket> _packets = new();
        private readonly ICollectionView _view;
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
        private List<string> _sources = new();
        private PacketCapture? _capture;
        private int _linkType = PacketParser.LinkRawIp;
        private string _status = string.Empty;

        private static MainWindow? Main => Application.Current.MainWindow as MainWindow;

        /// <summary>Creates the page.</summary>
        public CapturePage()
        {
            InitializeComponent();
            _view = CollectionViewSource.GetDefaultView(_packets);
            _view.Filter = item => PacketParser.Matches((CapturedPacket)item, FilterBox.Text);
            PacketsGrid.ItemsSource = _view;
            _timer.Tick += (_, _) => Drain();

            Loaded += async (_, _) =>
            {
                Loc.LanguageChanged += OnLanguageChanged;
                ApplyTexts();
                await LoadSourcesAsync();
            };
            Unloaded += (_, _) => Loc.LanguageChanged -= OnLanguageChanged;
        }

        private bool IsCapturing => _capture != null;

        private void OnLanguageChanged(object? sender, EventArgs e) => ApplyTexts();

        private void ApplyTexts()
        {
            ColNumber.Header = Loc.Get("Capture_ColNumber");
            ColTime.Header = Loc.Get("Capture_ColTime");
            ColSource.Header = Loc.Get("Capture_ColSource");
            ColDestination.Header = Loc.Get("Capture_ColDestination");
            ColProtocol.Header = Loc.Get("Capture_ColProtocol");
            ColLength.Header = Loc.Get("Capture_ColLength");
            ColInfo.Header = Loc.Get("Capture_ColInfo");
            UpdateButton();
            UpdateStatus();
        }

        /// <summary>Lists the local IPv4 addresses a capture can listen on (they change when a profile is applied).</summary>
        private async Task LoadSourcesAsync()
        {
            if (IsCapturing) return;

            var sources = await Task.Run(() => NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(a => (Address: a.Address.ToString(), Adapter: n.Name)))
                .ToList());
            if (IsCapturing) return;

            string? selected = SourceBox.SelectedIndex >= 0 && SourceBox.SelectedIndex < _sources.Count ? _sources[SourceBox.SelectedIndex] : null;
            _sources = sources.Select(s => s.Address).ToList();
            SourceBox.Items.Clear();
            foreach (var (address, adapter) in sources) SourceBox.Items.Add($"{address}  ·  {adapter}");
            SourceBox.SelectedIndex = Math.Max(0, selected == null ? 0 : _sources.IndexOf(selected));
            UpdateStatus();
        }

        private void OnStartClick(object sender, RoutedEventArgs e)
        {
            if (IsCapturing)
            {
                StopCapture(string.Empty);
                return;
            }

            if (SourceBox.SelectedIndex < 0 || SourceBox.SelectedIndex >= _sources.Count)
            {
                SetStatus(Loc.Get("Capture_NoAddress"));
                return;
            }

            // Live packets start at the IP header: they cannot be mixed with the Ethernet frames of an opened file
            if (_linkType != PacketParser.LinkRawIp || _packets.Count >= MaxPackets) ClearPackets();

            string address = _sources[SourceBox.SelectedIndex];
            try
            {
                _capture = PacketCapture.Start(IPAddress.Parse(address));
            }
            catch (SocketException ex)
            {
                SetStatus(ex.SocketErrorCode == SocketError.AccessDenied
                    ? Loc.Get("Capture_NeedsAdmin")
                    : Loc.Format("Capture_Failed", ex.Message));
                return;
            }

            _linkType = PacketParser.LinkRawIp;
            _timer.Start();
            SourceBox.IsEnabled = false;
            UpdateButton();
            SetStatus(Loc.Format("Capture_Running", address));
        }

        private void StopCapture(string status)
        {
            _capture?.Dispose();
            Drain();
            _capture = null;
            _timer.Stop();
            SourceBox.IsEnabled = true;
            UpdateButton();
            SetStatus(status);
        }

        /// <summary>Moves the packets received since the last tick into the list.</summary>
        private void Drain()
        {
            var capture = _capture;
            if (capture == null) return;

            CapturedPacket? last = null;
            for (int i = 0; i < MaxPerTick && _packets.Count < MaxPackets && capture.Packets.TryDequeue(out var item); i++)
            {
                last = PacketParser.Parse(item.Data, PacketParser.LinkRawIp, item.Time);
                last.Number = _packets.Count + 1;
                _packets.Add(last);
            }

            if (_packets.Count >= MaxPackets)
            {
                _capture = null;
                capture.Dispose();
                _timer.Stop();
                SourceBox.IsEnabled = true;
                UpdateButton();
                SetStatus(Loc.Format("Capture_Limit", MaxPackets));
                return;
            }

            // Follow the capture until the user selects a packet to look at it
            if (last != null && PacketsGrid.SelectedItem == null && _view.Contains(last)) PacketsGrid.ScrollIntoView(last);
            if (last != null) UpdateStatus();
        }

        private void OnClearClick(object sender, RoutedEventArgs e) => ClearPackets();

        private void ClearPackets()
        {
            _packets.Clear();
            if (!IsCapturing) _status = string.Empty;
            DetailBox.Visibility = Visibility.Collapsed;
            UpdateStatus();
        }

        private void OnFilterChanged(object sender, TextChangedEventArgs e)
        {
            _view.Refresh();
            UpdateStatus();
        }

        private void OnPacketSelected(object sender, SelectionChangedEventArgs e)
        {
            if (PacketsGrid.SelectedItem is CapturedPacket packet)
            {
                DetailBox.Text = PacketParser.Describe(packet);
                DetailBox.ScrollToHome();
                DetailBox.Visibility = Visibility.Visible;
            }
            else
            {
                DetailBox.Visibility = Visibility.Collapsed;
            }
        }

        private void OnOpenClick(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = Loc.Get("Capture_FileFilter") };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true) OpenFile(dialog.FileName);
        }

        /// <summary>Shows the packets of a capture file instead of the current ones.</summary>
        /// <param name="path">Path of a classic <c>.pcap</c> file.</param>
        public void OpenFile(string path)
        {
            if (IsCapturing) StopCapture(string.Empty);
            try
            {
                List<CapturedPacket>? packets;
                using (var stream = File.OpenRead(path)) packets = PcapFile.Read(stream, MaxPackets);
                if (packets == null)
                {
                    SetStatus(Loc.Get("Capture_OpenFailed"));
                    return;
                }

                ClearPackets();
                _linkType = packets.Count > 0 ? packets[0].LinkType : PacketParser.LinkRawIp;
                foreach (var packet in packets) _packets.Add(packet);
                SetStatus(Path.GetFileName(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                SetStatus(ex.Message);
            }
        }

        private void OnSaveClick(object sender, RoutedEventArgs e)
        {
            if (_packets.Count == 0) return;

            var dialog = new SaveFileDialog
            {
                Filter = Loc.Get("Capture_FileFilter"),
                FileName = $"capture-{DateTime.Now:yyyyMMdd-HHmmss}.pcap",
                AddExtension = true,
                DefaultExt = ".pcap"
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            try
            {
                // What the filter shows is what is saved
                using (var stream = File.Create(dialog.FileName))
                    PcapFile.Write(stream, _view.Cast<CapturedPacket>().ToList(), _linkType);
                Main?.ShowNotification(Loc.Get("Notify_Success"), Loc.Format("Capture_Saved", dialog.FileName), ControlAppearance.Success);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Main?.ShowNotification(Loc.Get("Notify_Error"), ex.Message, ControlAppearance.Danger);
            }
        }

        private void UpdateButton()
        {
            StartButton.Content = Loc.Get(IsCapturing ? "Capture_Stop" : "Capture_Start");
            StartButton.Icon = new SymbolIcon { Symbol = IsCapturing ? SymbolRegular.Stop24 : SymbolRegular.Play24 };
            StartButton.Appearance = IsCapturing ? ControlAppearance.Secondary : ControlAppearance.Primary;
        }

        private void SetStatus(string status)
        {
            _status = status;
            UpdateStatus();
        }

        /// <summary>Status line: what is going on (or the hint) and how many packets there are and are shown.</summary>
        private void UpdateStatus()
        {
            if (_packets.Count == 0)
            {
                StatusText.Text = _status.Length > 0 ? _status : Loc.Get("Capture_Hint");
                return;
            }

            string count = Loc.Format("Capture_Count", _packets.Count, _view.Cast<object>().Count());
            StatusText.Text = _status.Length > 0 ? _status + "  ·  " + count : count;
        }
    }
}
