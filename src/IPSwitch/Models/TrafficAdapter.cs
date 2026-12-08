using CommunityToolkit.Mvvm.ComponentModel;

namespace IPSwitch.Models
{
    /// <summary>Live traffic of one adapter, as shown on the Traffic page.</summary>
    public partial class TrafficAdapter : ObservableObject
    {
        /// <summary>Number of samples kept (one per second).</summary>
        public const int Capacity = 60;

        /// <summary>Adapter name.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Adapter description (driver name).</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>Download rates in bytes per second, oldest first.</summary>
        public List<double> Download { get; } = new(Capacity);

        /// <summary>Upload rates in bytes per second, oldest first.</summary>
        public List<double> Upload { get; } = new(Capacity);

        /// <summary>Current download rate, formatted.</summary>
        [ObservableProperty] private string _downText = string.Empty;

        /// <summary>Current upload rate, formatted.</summary>
        [ObservableProperty] private string _upText = string.Empty;

        /// <summary>Bytes transferred since the page was opened, formatted.</summary>
        [ObservableProperty] private string _totalText = string.Empty;

        /// <summary>Changes with every sample so the graph redraws.</summary>
        [ObservableProperty] private int _version;

        /// <summary>Adds a sample, dropping the oldest one when the window is full.</summary>
        /// <param name="download">Download rate in bytes per second.</param>
        /// <param name="upload">Upload rate in bytes per second.</param>
        public void AddSample(double download, double upload)
        {
            if (Download.Count >= Capacity) Download.RemoveAt(0);
            if (Upload.Count >= Capacity) Upload.RemoveAt(0);
            Download.Add(download);
            Upload.Add(upload);
            Version++;
        }
    }
}
