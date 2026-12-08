using IPSwitch.Controls;
using IPSwitch.Models;
using IPSwitch.Services;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;

namespace IPSwitch.Pages
{
    /// <summary>
    /// Traffic monitor: current download and upload rates of every connected adapter with a live graph.
    /// </summary>
    /// <remarks>
    /// The byte counters of each adapter are read once per second on a background thread
    /// (<see cref="NetworkInterface.GetIPv4Statistics"/> is a cheap per-adapter query; the expensive adapter
    /// enumeration runs only when the page opens or the network changes). Sampling stops when the page is left.
    /// </remarks>
    public partial class TrafficPage : Page
    {
        private readonly ObservableCollection<TrafficAdapter> _adapters = new();
        private CancellationTokenSource? _cancellation;
        private volatile bool _networkChanged;

        /// <summary>Counters of one adapter at the previous sample.</summary>
        private sealed class Counter
        {
            public NetworkInterface Nic = null!;
            public TrafficAdapter View = null!;
            public long Received, Sent, TotalReceived, TotalSent;
        }

        /// <summary>Creates the page.</summary>
        public TrafficPage()
        {
            InitializeComponent();
            AdapterList.ItemsSource = _adapters;

            Loaded += (_, _) =>
            {
                _cancellation?.Cancel();
                _cancellation = new CancellationTokenSource();
                NetworkChange.NetworkAddressChanged += OnNetworkChanged;
                _ = RunAsync(_cancellation.Token);
            };
            Unloaded += (_, _) =>
            {
                NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
                _cancellation?.Cancel();
            };
        }

        private void OnNetworkChanged(object? sender, EventArgs e) => _networkChanged = true;

        /// <summary>Samples the adapters once per second until cancelled.</summary>
        private async Task RunAsync(CancellationToken token)
        {
            var counters = await LoadAdaptersAsync();
            var watch = Stopwatch.StartNew();

            while (!token.IsCancellationRequested)
            {
                try { await Task.Delay(1000, token); } catch (TaskCanceledException) { return; }

                if (_networkChanged)
                {
                    _networkChanged = false;
                    counters = await LoadAdaptersAsync();
                    watch.Restart();
                    continue;
                }

                var current = counters;
                var samples = await Task.Run(() => current.Select(Read).ToList());
                double seconds = Math.Max(0.2, watch.Elapsed.TotalSeconds);
                watch.Restart();
                if (token.IsCancellationRequested) return;

                string totalFormat = Loc.Get("Traffic_Total");
                for (int i = 0; i < current.Count; i++)
                {
                    var counter = current[i];
                    var (received, sent) = samples[i];
                    // A counter that goes backwards (adapter reset) counts as no traffic for this second
                    long down = Math.Max(0, received - counter.Received);
                    long up = Math.Max(0, sent - counter.Sent);
                    counter.Received = received;
                    counter.Sent = sent;
                    counter.TotalReceived += down;
                    counter.TotalSent += up;

                    counter.View.AddSample(down / seconds, up / seconds);
                    counter.View.DownText = TrafficMath.FormatRate(down / seconds);
                    counter.View.UpText = TrafficMath.FormatRate(up / seconds);
                    counter.View.TotalText = string.Format(totalFormat,
                        TrafficMath.FormatBytes(counter.TotalReceived), TrafficMath.FormatBytes(counter.TotalSent));
                }
            }
        }

        /// <summary>Lists the visible, connected adapters (background) and rebuilds the cards, keeping existing graphs.</summary>
        private async Task<List<Counter>> LoadAdaptersAsync()
        {
            var hidden = App.Settings.HiddenAdapters?.ToList();
            var found = await Task.Run(() => AdapterService.GetVisibleInterfaces(hidden)
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .OrderBy(n => n.Name)
                .Select(n =>
                {
                    var (received, sent) = Read(n);
                    return new Counter { Nic = n, Received = received, Sent = sent };
                })
                .ToList());

            var previous = _adapters.ToDictionary(a => a.Name, StringComparer.OrdinalIgnoreCase);
            _adapters.Clear();
            foreach (var counter in found)
            {
                counter.View = previous.TryGetValue(counter.Nic.Name, out var view)
                    ? view
                    : new TrafficAdapter
                    {
                        Name = counter.Nic.Name,
                        Description = counter.Nic.Description,
                        DownText = TrafficMath.FormatRate(0),
                        UpText = TrafficMath.FormatRate(0)
                    };
                _adapters.Add(counter.View);
            }

            EmptyText.Visibility = _adapters.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            return found;
        }

        private static (long Received, long Sent) Read(Counter counter) => Read(counter.Nic);

        private static (long Received, long Sent) Read(NetworkInterface nic)
        {
            try
            {
                var statistics = nic.GetIPv4Statistics();
                return (statistics.BytesReceived, statistics.BytesSent);
            }
            catch (NetworkInformationException)
            {
                return (0, 0);
            }
        }
    }
}
