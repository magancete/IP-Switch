using IPSwitch.Services;
using System.Collections.ObjectModel;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace IPSwitch.Pages
{
    /// <summary>
    /// Network diagnostic tools (<see cref="NetworkTools"/>): ping, traceroute, DNS lookup, port check, subnet scan
    /// and public IP. One tool runs at a time and can be stopped; switching tools keeps what was typed for each.
    /// </summary>
    public partial class ToolsPage : Page
    {
        private readonly ObservableCollection<ToolRow> _rows = new();
        private readonly Dictionary<string, string> _targets = new();
        private CancellationTokenSource? _cancellation;
        private string _tool = "Ping";
        private string _defaultHost = string.Empty;
        private string _defaultNetwork = string.Empty;
        private List<string> _sources = new();
        private bool _defaultsLoaded;

        /// <summary>Creates the page.</summary>
        public ToolsPage()
        {
            InitializeComponent();
            ResultsGrid.ItemsSource = _rows;
            ToolBox.SelectedIndex = 0;

            var ping = new PingSettings();
            var trace = new TraceSettings();
            CountBox.Text = ping.Count.ToString();
            IntervalBox.Text = ping.IntervalMs.ToString();
            TimeoutBox.Text = ping.TimeoutMs.ToString();
            SizeBox.Text = ping.PacketSize.ToString();
            TtlBox.Text = ping.Ttl.ToString();
            HopsBox.Text = trace.MaxHops.ToString();

            Loaded += async (_, _) =>
            {
                Loc.LanguageChanged += OnLanguageChanged;
                ApplyTool();
                await LoadDefaultsAsync();
            };
            // Leaving the page stops the running tool (a ping would otherwise keep going unseen)
            Unloaded += (_, _) =>
            {
                Loc.LanguageChanged -= OnLanguageChanged;
                _cancellation?.Cancel();
            };
        }

        private bool IsRunning => _cancellation != null;

        private void OnLanguageChanged(object? sender, EventArgs e) => ApplyTool();

        /// <summary>
        /// Suggests the gateway and the local network of the first connected adapter as targets, and lists the local
        /// IPv4 addresses a ping or traceroute can be sent from. Runs every time the page is shown: applying a profile
        /// changes the addresses.
        /// </summary>
        private async Task LoadDefaultsAsync()
        {
            var hidden = App.Settings.HiddenAdapters?.ToList();
            var sources = await Task.Run(() => NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(a => (Address: a.Address.ToString(), Adapter: n.Name)))
                .ToList());
            ApplySources(sources);

            if (_defaultsLoaded) return;
            _defaultsLoaded = true;

            (_defaultHost, _defaultNetwork) = await Task.Run(() =>
            {
                foreach (var nic in AdapterService.GetVisibleInterfaces(hidden).Where(n => n.OperationalStatus == OperationalStatus.Up))
                {
                    var properties = nic.GetIPProperties();
                    var address = properties.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork);
                    var gateway = properties.GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork);
                    if (address == null || gateway == null) continue;

                    // Large networks are suggested as the /24 around this computer
                    string network = $"{address.Address} {address.IPv4Mask}";
                    if (!NetworkTools.EnumerateHosts(network, out _)) network = address.Address + "/24";
                    else if (IpUtils.TryNormalizeAddressWithMask(network, out string normalized)) network = normalized;
                    return (gateway.Address.ToString(), network);
                }
                return (string.Empty, string.Empty);
            });

            if (!IsRunning) ApplyTool();
        }

        /// <summary>Fills the source address list ("Automatic" first), keeping the selection if it still exists.</summary>
        private void ApplySources(List<(string Address, string Adapter)> sources)
        {
            if (IsRunning) return;

            string? selected = SelectedSource;
            _sources = sources.Select(s => s.Address).ToList();
            SourceBox.Items.Clear();
            SourceBox.Items.Add(Loc.Get("Tools_SourceAuto"));
            foreach (var (address, adapter) in sources) SourceBox.Items.Add($"{address}  ·  {adapter}");
            SourceBox.SelectedIndex = selected == null ? 0 : _sources.IndexOf(selected) + 1;
        }

        /// <summary>Source address chosen in the advanced settings, or <see langword="null"/> for automatic.</summary>
        private string? SelectedSource =>
            SourceBox.SelectedIndex >= 1 && SourceBox.SelectedIndex <= _sources.Count ? _sources[SourceBox.SelectedIndex - 1] : null;

        private void OnContinuousChanged(object sender, RoutedEventArgs e) =>
            CountBox.IsEnabled = ContinuousBox.IsChecked != true && !IsRunning;

        private void OnToolChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;

            _targets[_tool] = TargetBox.Text;
            _tool = (ToolBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "Ping";
            _rows.Clear();
            ApplyTool();
        }

        /// <summary>Adapts inputs, column headers and hint to the selected tool.</summary>
        private void ApplyTool()
        {
            bool scan = _tool == "Scan", publicIp = _tool == "PublicIp";
            TargetBox.IsEnabled = !publicIp && !IsRunning;
            TargetBox.PlaceholderText = publicIp ? string.Empty : Loc.Get(scan ? "Tools_NetworkPlaceholder" : "Tools_HostPlaceholder");
            PortsBox.Visibility = _tool == "Ports" ? Visibility.Visible : Visibility.Collapsed;
            ContinuousBox.Visibility = _tool == "Ping" ? Visibility.Visible : Visibility.Collapsed;

            AdvancedPanel.Visibility = _tool is "Ping" or "Trace" ? Visibility.Visible : Visibility.Collapsed;
            foreach (FrameworkElement field in AdvancedFields.Children)
                field.Visibility = field.Tag as string == "Both" || field.Tag as string == _tool ? Visibility.Visible : Visibility.Collapsed;
            if (SourceBox.Items.Count > 0)
            {
                int index = SourceBox.SelectedIndex;
                SourceBox.Items[0] = Loc.Get("Tools_SourceAuto");
                SourceBox.SelectedIndex = index;
            }

            string fallback = scan ? _defaultNetwork : publicIp ? string.Empty : _defaultHost;
            if (!IsRunning)
                TargetBox.Text = _targets.TryGetValue(_tool, out string? typed) && typed.Length > 0 ? typed : fallback;

            string[] headers = _tool switch
            {
                "Trace" => new[] { Loc.Get("Tools_ColHop"), Loc.Get("Tools_ColAddress"), Loc.Get("Tools_ColTime"), Loc.Get("Tools_ColName") },
                "Dns" => new[] { Loc.Get("Tools_ColType"), Loc.Get("Tools_ColValue"), string.Empty, string.Empty },
                "Ports" => new[] { Loc.Get("Tools_ColPort"), Loc.Get("Tools_ColStatus"), Loc.Get("Tools_ColTime"), string.Empty },
                "Scan" => new[] { Loc.Get("Tools_ColIp"), Loc.Get("Tools_ColMac"), Loc.Get("Tools_ColName"), Loc.Get("Tools_ColTime") },
                "PublicIp" => new[] { Loc.Get("Tools_ColIp"), string.Empty, string.Empty, string.Empty },
                _ => new[] { Loc.Get("Tools_ColSeq"), Loc.Get("Tools_ColAddress"), Loc.Get("Tools_ColTime"), Loc.Get("Tools_ColStatus") }
            };
            Col1.Header = headers[0];
            Col2.Header = headers[1];
            Col3.Header = headers[2];
            Col4.Header = headers[3];

            if (!IsRunning) StatusText.Text = Hint();
        }

        private string Hint() => _tool switch
        {
            "Trace" => Loc.Get("Tools_TraceHint"),
            "Dns" => Loc.Get("Tools_DnsHint"),
            "Ports" => Loc.Get("Tools_PortsHint"),
            "Scan" => Loc.Get("Tools_ScanHint"),
            "PublicIp" => Loc.Get("Tools_PublicIpHint"),
            _ => Loc.Get("Tools_PingHint")
        };

        private void OnInputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && !IsRunning) OnRunClick(sender, e);
        }

        private async void OnRunClick(object sender, RoutedEventArgs e)
        {
            if (IsRunning)
            {
                _cancellation?.Cancel();
                return;
            }

            string target = TargetBox.Text.Trim();
            var hosts = new List<string>();
            var ports = new List<int>();
            if (_tool == "Scan" ? !NetworkTools.EnumerateHosts(target, out hosts)
                : _tool != "PublicIp" && target.Length == 0)
            {
                StatusText.Text = Loc.Get(_tool == "Scan" ? "Tools_InvalidNetwork" : "Tools_InvalidTarget");
                return;
            }
            if (_tool == "Ports" && !NetworkTools.TryParsePorts(PortsBox.Text, out ports))
            {
                StatusText.Text = Loc.Get("Tools_InvalidPorts");
                return;
            }

            var pingSettings = new PingSettings();
            var traceSettings = new TraceSettings();
            if (_tool is "Ping" or "Trace" && !ReadAdvanced(pingSettings, traceSettings)) return;

            _rows.Clear();
            var cancellation = new CancellationTokenSource();
            _cancellation = cancellation;
            SetRunning(true);
            StatusText.Text = Loc.Get("Tools_Running");

            try
            {
                StatusText.Text = await RunToolAsync(target, hosts, ports, pingSettings, traceSettings, cancellation.Token);
            }
            finally
            {
                _cancellation = null;
                cancellation.Dispose();
                SetRunning(false);
            }
        }

        /// <summary>
        /// Reads the advanced settings of ping and traceroute. If a value is out of range, says which one in the
        /// status line and opens the panel.
        /// </summary>
        /// <returns><see langword="false"/> if something is invalid.</returns>
        private bool ReadAdvanced(PingSettings ping, TraceSettings trace)
        {
            bool Read(System.Windows.Controls.TextBox box, string labelKey, int minimum, int maximum, Action<int> assign)
            {
                if (NetworkTools.TryParseOption(box.Text, minimum, maximum, out int value))
                {
                    assign(value);
                    return true;
                }

                StatusText.Text = Loc.Format("Tools_InvalidOption", Loc.Get(labelKey), minimum, maximum);
                AdvancedPanel.IsExpanded = true;
                box.Focus();
                return false;
            }

            ping.Source = trace.Source = SelectedSource;
            ping.DontFragment = DontFragmentBox.IsChecked == true;
            trace.ResolveNames = ResolveBox.IsChecked == true;
            ping.Count = 0;

            bool timeout = Read(TimeoutBox, "Tools_Timeout", 100, 30000, v => ping.TimeoutMs = trace.TimeoutMs = v);
            if (!timeout) return false;
            if (_tool == "Trace") return Read(HopsBox, "Tools_MaxHops", 1, 255, v => trace.MaxHops = v);

            return (ContinuousBox.IsChecked == true || Read(CountBox, "Tools_Count", 1, 9999, v => ping.Count = v)) &&
                Read(IntervalBox, "Tools_Interval", 100, 60000, v => ping.IntervalMs = v) &&
                Read(SizeBox, "Tools_Size", 0, 65500, v => ping.PacketSize = v) &&
                Read(TtlBox, "Tools_Ttl", 1, 255, v => ping.Ttl = v);
        }

        /// <summary>Runs the selected tool and returns its summary line.</summary>
        private async Task<string> RunToolAsync(string target, List<string> hosts, List<int> ports,
            PingSettings pingSettings, TraceSettings traceSettings, CancellationToken token)
        {
            switch (_tool)
            {
                case "Trace":
                    return Loc.Get(await NetworkTools.TracerouteAsync(target, _rows.Add, token, DescribeStatus, traceSettings) ? "Tools_TraceDone" : "Tools_TraceFailed");

                case "Dns":
                    return await NetworkTools.ResolveAsync(target, _rows.Add) ? Hint() : Loc.Get("Tools_NoResults");

                case "Ports":
                    int open = await NetworkTools.CheckPortsAsync(target, ports, Loc.Get("Tools_Open"), Loc.Get("Tools_Closed"), _rows.Add, token);
                    return Loc.Format("Tools_PortsSummary", open, _rows.Count);

                case "Scan":
                    string progress = Loc.Get("Tools_ScanProgress");
                    int found = await NetworkTools.ScanAsync(hosts, InsertSorted,
                        done => StatusText.Text = string.Format(progress, done, hosts.Count), token);
                    return Loc.Format("Tools_ScanSummary", found);

                case "PublicIp":
                    string? address = await NetworkTools.GetPublicIpAsync();
                    if (address == null) return Loc.Get("Tools_PublicIpFailed");
                    _rows.Add(new ToolRow(true, address));
                    return Hint();

                default:
                    var (received, sent) = await NetworkTools.PingAsync(target, row =>
                    {
                        _rows.Add(row);
                        ResultsGrid.ScrollIntoView(row);
                    }, token, DescribeStatus, pingSettings);
                    return Loc.Format("Tools_PingSummary", received, sent);
            }
        }

        /// <summary>Text of a ping status (the callbacks of ping and traceroute run on the UI thread).</summary>
        private static string DescribeStatus(System.Net.NetworkInformation.IPStatus status) => status switch
        {
            System.Net.NetworkInformation.IPStatus.Success => Loc.Get("Tools_StatusReply"),
            System.Net.NetworkInformation.IPStatus.TimedOut => Loc.Get("Tools_StatusTimeout"),
            System.Net.NetworkInformation.IPStatus.DestinationHostUnreachable or
            System.Net.NetworkInformation.IPStatus.DestinationNetworkUnreachable => Loc.Get("Tools_StatusUnreachable"),
            System.Net.NetworkInformation.IPStatus.TtlExpired or
            System.Net.NetworkInformation.IPStatus.TimeExceeded => Loc.Get("Tools_StatusTtlExpired"),
            System.Net.NetworkInformation.IPStatus.PacketTooBig => Loc.Get("Tools_StatusTooBig"),
            _ => status.ToString()
        };

        /// <summary>Keeps the scan results ordered by IP address as devices answer.</summary>
        private void InsertSorted(ToolRow row)
        {
            int index = 0;
            while (index < _rows.Count && _rows[index].SortKey < row.SortKey) index++;
            _rows.Insert(index, row);
        }

        private void SetRunning(bool running)
        {
            ToolBox.IsEnabled = !running;
            TargetBox.IsEnabled = !running && _tool != "PublicIp";
            PortsBox.IsEnabled = !running;
            ContinuousBox.IsEnabled = !running;
            AdvancedFields.IsEnabled = !running;
            CountBox.IsEnabled = !running && ContinuousBox.IsChecked != true;
            RunButton.Content = Loc.Get(running ? "Tools_Stop" : "Tools_Run");
            RunButton.Icon = new Wpf.Ui.Controls.SymbolIcon
            {
                Symbol = running ? Wpf.Ui.Controls.SymbolRegular.Stop24 : Wpf.Ui.Controls.SymbolRegular.Play24
            };
            RunButton.Appearance = running ? Wpf.Ui.Controls.ControlAppearance.Secondary : Wpf.Ui.Controls.ControlAppearance.Primary;
        }
    }
}
