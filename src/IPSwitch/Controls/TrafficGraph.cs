using IPSwitch.Models;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace IPSwitch.Controls
{
    /// <summary>Formatting and scaling of traffic figures (pure functions, testable).</summary>
    public static class TrafficMath
    {
        private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB" };

        /// <summary>Formats a rate such as <c>1.25 MB/s</c>.</summary>
        /// <param name="bytesPerSecond">Rate in bytes per second.</param>
        /// <param name="culture">Culture for the decimal separator; the current one if omitted.</param>
        /// <returns>The formatted rate.</returns>
        public static string FormatRate(double bytesPerSecond, IFormatProvider? culture = null) =>
            FormatBytes(bytesPerSecond, culture) + "/s";

        /// <summary>Formats an amount of data such as <c>340 KB</c> (1 KB = 1024 B).</summary>
        /// <param name="bytes">Amount in bytes.</param>
        /// <param name="culture">Culture for the decimal separator; the current one if omitted.</param>
        /// <returns>The formatted amount.</returns>
        public static string FormatBytes(double bytes, IFormatProvider? culture = null)
        {
            double value = Math.Max(0, bytes);
            int unit = 0;
            while (value >= 1024 && unit < Units.Length - 1)
            {
                value /= 1024;
                unit++;
            }

            string format = unit == 0 || value >= 100 ? "0" : value >= 10 ? "0.0" : "0.00";
            return value.ToString(format, culture ?? CultureInfo.CurrentCulture) + " " + Units[unit];
        }

        /// <summary>
        /// Top of the graph scale: the peak rounded up to 1, 2 or 5 × a power of ten in its own unit (20 KB/s, 500 KB/s,
        /// 1 MB/s…), at least 10 KB/s.
        /// </summary>
        /// <param name="peak">Highest rate in the window, in bytes per second.</param>
        /// <returns>The scale maximum in bytes per second.</returns>
        public static double NiceMaximum(double peak)
        {
            const double minimum = 10 * 1024;
            if (double.IsNaN(peak) || peak <= minimum) return minimum;

            double unit = 1024;
            while (peak > unit * 1024) unit *= 1024;

            double value = peak / unit;
            foreach (double step in new[] { 1.0, 2.0, 5.0, 10.0, 20.0, 50.0, 100.0, 200.0, 500.0 })
            {
                if (value <= step) return step * unit;
            }
            return unit * 1024;
        }

        /// <summary>Formats the scale maximum without decimals, e.g. <c>20 KB/s</c>.</summary>
        /// <param name="maximum">A value returned by <see cref="NiceMaximum"/>.</param>
        /// <param name="culture">Culture for the number; the current one if omitted.</param>
        /// <returns>The formatted rate.</returns>
        public static string FormatScale(double maximum, IFormatProvider? culture = null)
        {
            int unit = 0;
            while (maximum >= 1024 && unit < Units.Length - 1)
            {
                maximum /= 1024;
                unit++;
            }
            return maximum.ToString("0", culture ?? CultureInfo.CurrentCulture) + " " + Units[unit] + "/s";
        }
    }

    /// <summary>
    /// Live graph of the download (filled area) and upload (line) rates of an adapter over the last minute.
    /// </summary>
    /// <remarks>
    /// Drawn directly in <see cref="OnRender"/> (two geometries per frame), so a graph per adapter redrawing every
    /// second costs almost nothing. It redraws when <see cref="Version"/> changes.
    /// </remarks>
    public sealed class TrafficGraph : FrameworkElement
    {
        /// <summary>Identifies <see cref="Source"/>.</summary>
        public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
            nameof(Source), typeof(TrafficAdapter), typeof(TrafficGraph),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Identifies <see cref="Version"/>.</summary>
        public static readonly DependencyProperty VersionProperty = DependencyProperty.Register(
            nameof(Version), typeof(int), typeof(TrafficGraph),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Identifies <see cref="DownloadBrush"/>.</summary>
        public static readonly DependencyProperty DownloadBrushProperty = DependencyProperty.Register(
            nameof(DownloadBrush), typeof(Brush), typeof(TrafficGraph),
            new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Identifies <see cref="UploadBrush"/>.</summary>
        public static readonly DependencyProperty UploadBrushProperty = DependencyProperty.Register(
            nameof(UploadBrush), typeof(Brush), typeof(TrafficGraph),
            new FrameworkPropertyMetadata(Brushes.Orange, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Identifies <see cref="GridBrush"/>.</summary>
        public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
            nameof(GridBrush), typeof(Brush), typeof(TrafficGraph),
            new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Adapter whose samples are drawn.</summary>
        public TrafficAdapter? Source
        {
            get => (TrafficAdapter?)GetValue(SourceProperty);
            set => SetValue(SourceProperty, value);
        }

        /// <summary>Sample counter of the adapter; a change triggers a redraw.</summary>
        public int Version
        {
            get => (int)GetValue(VersionProperty);
            set => SetValue(VersionProperty, value);
        }

        /// <summary>Color of the download series.</summary>
        public Brush DownloadBrush
        {
            get => (Brush)GetValue(DownloadBrushProperty);
            set => SetValue(DownloadBrushProperty, value);
        }

        /// <summary>Color of the upload series.</summary>
        public Brush UploadBrush
        {
            get => (Brush)GetValue(UploadBrushProperty);
            set => SetValue(UploadBrushProperty, value);
        }

        /// <summary>Color of the grid lines and of the scale label.</summary>
        public Brush GridBrush
        {
            get => (Brush)GetValue(GridBrushProperty);
            set => SetValue(GridBrushProperty, value);
        }

        /// <inheritdoc />
        protected override void OnRender(DrawingContext drawingContext)
        {
            double width = ActualWidth, height = ActualHeight;
            if (width <= 0 || height <= 0) return;

            var gridPen = new Pen(GridBrush, 1) { DashStyle = new DashStyle(new[] { 2.0, 4.0 }, 0) };
            gridPen.Freeze();
            for (int line = 0; line <= 4; line++)
            {
                double y = Math.Round(height * line / 4) + 0.5;
                drawingContext.DrawLine(gridPen, new Point(0, Math.Min(y, height - 0.5)), new Point(width, Math.Min(y, height - 0.5)));
            }

            var source = Source;
            if (source == null || source.Download.Count == 0) return;

            double peak = Math.Max(source.Download.Max(), source.Upload.Count > 0 ? source.Upload.Max() : 0);
            double maximum = TrafficMath.NiceMaximum(peak);

            var fill = DownloadBrush.Clone();
            fill.Opacity = 0.25;
            fill.Freeze();
            DrawSeries(drawingContext, source.Download, maximum, width, height, DownloadBrush, fill);
            DrawSeries(drawingContext, source.Upload, maximum, width, height, UploadBrush, null);

            var label = new FormattedText(TrafficMath.FormatScale(maximum), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11, GridBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            drawingContext.DrawText(label, new Point(4, 2));
        }

        /// <summary>Draws one series right-aligned (the newest sample at the right edge).</summary>
        private static void DrawSeries(DrawingContext context, IReadOnlyList<double> samples, double maximum,
            double width, double height, Brush stroke, Brush? fill)
        {
            if (samples.Count < 2) return;

            double step = width / (TrafficAdapter.Capacity - 1);
            Point At(int index) => new(
                width - (samples.Count - 1 - index) * step,
                height - Math.Min(1, samples[index] / maximum) * (height - 2) - 1);

            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                var first = At(0);
                if (fill != null)
                {
                    g.BeginFigure(new Point(first.X, height), true, true);
                    g.LineTo(first, false, false);
                }
                else
                {
                    g.BeginFigure(first, false, false);
                }

                for (int i = 1; i < samples.Count; i++)
                    g.LineTo(At(i), true, true);

                if (fill != null)
                    g.LineTo(new Point(At(samples.Count - 1).X, height), false, false);
            }
            geometry.Freeze();

            var pen = new Pen(stroke, 1.5) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            context.DrawGeometry(fill, pen, geometry);
        }
    }
}
