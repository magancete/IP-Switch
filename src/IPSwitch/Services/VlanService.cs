using System.Diagnostics;
using System.Management;

namespace IPSwitch.Services
{
    /// <summary>VLAN capability and current value of an adapter.</summary>
    public sealed class VlanInfo
    {
        /// <summary>Creates the information.</summary>
        /// <param name="adapter">Adapter name.</param>
        /// <param name="current">Current VLAN ID (0 = untagged).</param>
        /// <param name="minimum">Lowest value accepted by the driver.</param>
        /// <param name="maximum">Highest value accepted by the driver.</param>
        public VlanInfo(string adapter, int current, int minimum, int maximum)
        {
            Adapter = adapter;
            Current = current;
            Minimum = minimum;
            Maximum = maximum;
        }

        /// <summary>Adapter name.</summary>
        public string Adapter { get; }

        /// <summary>Current VLAN ID; 0 means no VLAN (untagged traffic).</summary>
        public int Current { get; }

        /// <summary>Lowest value accepted by the driver (normally 0).</summary>
        public int Minimum { get; }

        /// <summary>Highest value accepted by the driver (normally 4094).</summary>
        public int Maximum { get; }
    }

    /// <summary>
    /// Reads and changes the VLAN of network adapters through the driver's "VLAN ID" advanced property.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Windows has no built-in VLAN support on client editions: tagging is done by the adapter driver, which exposes
    /// it as the <c>VlanID</c> advanced property (Intel, Realtek, Broadcom, VMware…). One VLAN per adapter: all of its
    /// traffic is tagged with it, and 0 means untagged. Adapters whose driver lacks the property are reported as not
    /// supported and the app hides or disables the option.
    /// </para>
    /// <para>
    /// It reads the same WMI class as <c>Get-NetAdapterAdvancedProperty</c>
    /// (<c>root\StandardCimv2</c> › <c>MSFT_NetAdapterAdvancedPropertySettingData</c>). Writing goes, like
    /// <c>Set-NetAdapterAdvancedProperty</c> underneath, to the driver's value in the network adapter class key, followed
    /// by an adapter restart (a few seconds without connection). Writing requires administrator rights. Every call
    /// queries WMI: use a background thread.
    /// </para>
    /// </remarks>
    public static class VlanService
    {
        /// <summary>Registry keyword of the property (WQL compares it case-insensitively: drivers spell it VlanID or VlanId).</summary>
        public const string Keyword = "VlanID";

        /// <summary>Highest VLAN ID defined by IEEE 802.1Q.</summary>
        public const int MaximumId = 4094;

        private const string Scope = @"root\StandardCimv2";

        /// <summary>VLAN information of every adapter whose driver supports it, by adapter name.</summary>
        /// <returns>Dictionary keyed by adapter name (case-insensitive); empty if WMI is unavailable.</returns>
        public static Dictionary<string, VlanInfo> GetAll()
        {
            var result = new Dictionary<string, VlanInfo>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var searcher = new ManagementObjectSearcher(Scope,
                    "SELECT Name, RegistryKeyword, RegistryValue, NumericParameterMinValue, NumericParameterMaxValue " +
                    "FROM MSFT_NetAdapterAdvancedPropertySettingData WHERE RegistryKeyword = '" + Keyword + "'");
                foreach (ManagementObject item in searcher.Get())
                {
                    using (item)
                    {
                        string name = item["Name"] as string ?? string.Empty;
                        if (name.Length == 0) continue;
                        result[name] = new VlanInfo(name,
                            ParseRegistryValue(item["RegistryValue"] as string[]),
                            ToInt(item["NumericParameterMinValue"], 0),
                            // Some drivers report 4095, which 802.1Q reserves
                            Math.Min(ToInt(item["NumericParameterMaxValue"], MaximumId), MaximumId));
                    }
                }
            }
            catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                Debug.WriteLine($"[VlanService] {ex.Message}");
            }
            return result;
        }

        /// <summary>VLAN information of one adapter.</summary>
        /// <param name="adapter">Adapter name.</param>
        /// <returns>The information, or <see langword="null"/> if its driver does not support VLANs.</returns>
        public static VlanInfo? Get(string adapter) =>
            GetAll().TryGetValue(adapter, out var info) ? info : null;

        /// <summary>Changes the VLAN of an adapter (the adapter restarts for a few seconds).</summary>
        /// <param name="adapter">Adapter name.</param>
        /// <param name="vlanId">VLAN ID, or 0 to remove the VLAN.</param>
        /// <returns>The result; on failure, an explanation (in English: it comes from WMI or a range check).</returns>
        public static Task<CommandResult> SetAsync(string adapter, int vlanId) => Task.Run(() => Set(adapter, vlanId));

        /// <summary>Synchronous version of <see cref="SetAsync"/> (background threads only).</summary>
        /// <param name="adapter">Adapter name.</param>
        /// <param name="vlanId">VLAN ID, or 0 to remove the VLAN.</param>
        /// <returns>The result.</returns>
        public static CommandResult Set(string adapter, int vlanId)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(Scope,
                    "SELECT * FROM MSFT_NetAdapterAdvancedPropertySettingData WHERE RegistryKeyword = '" + Keyword +
                    "' AND Name = '" + EscapeWql(adapter) + "'");
                var item = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
                if (item == null) return new CommandResult(false, "The adapter driver has no VLAN ID property.");

                using (item)
                {
                    int min = ToInt(item["NumericParameterMinValue"], 0);
                    int max = Math.Min(ToInt(item["NumericParameterMaxValue"], MaximumId), MaximumId);
                    if (vlanId < min || vlanId > max)
                        return new CommandResult(false, $"VLAN ID must be between {min} and {max}.");

                    if (ParseRegistryValue(item["RegistryValue"] as string[]) == vlanId) return CommandResult.Ok;

                    // WMI Put over DCOM is refused by this class ("already exists" / "invalid parameter") when the
                    // optional value is not set yet, so do what Set-NetAdapterAdvancedProperty does underneath: write
                    // the driver's registry value and restart the adapter so the driver reads it.
                    string keyword = item["RegistryKeyword"] as string ?? Keyword;
                    string? guid = ParseInstanceGuid(item["InstanceID"] as string);
                    if (guid == null || !WriteDriverValue(guid, keyword, vlanId))
                        return new CommandResult(false, "The adapter driver settings were not found in the registry.");
                }

                NetworkService.InvalidateSnapshot();
                var restart = NetworkService.RestartAdapterAsync(adapter).GetAwaiter().GetResult();
                NetworkService.InvalidateSnapshot();
                return restart;
            }
            catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException or System.Runtime.InteropServices.COMException)
            {
                Debug.WriteLine($"[VlanService] {ex.Message}");
                return new CommandResult(false, ex.Message);
            }
        }

        /// <summary>
        /// Parses a VLAN ID typed by the user (pure function, testable). Empty means "do not change".
        /// </summary>
        /// <param name="text">Text to parse.</param>
        /// <param name="vlanId">0–4094 (0 = no VLAN), or <see langword="null"/> when the text is empty.</param>
        /// <returns><see langword="true"/> if the text is empty or a valid VLAN ID.</returns>
        public static bool TryParse(string? text, out int? vlanId)
        {
            vlanId = null;
            if (string.IsNullOrWhiteSpace(text)) return true;

            if (!int.TryParse(text!.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int value) ||
                value < 0 || value > MaximumId)
                return false;

            vlanId = value;
            return true;
        }

        /// <summary>Reads the driver value (a one-element string array) as a VLAN ID; 0 when missing or invalid.</summary>
        /// <param name="value">Registry value.</param>
        /// <returns>The VLAN ID.</returns>
        public static int ParseRegistryValue(string[]? value) =>
            value is { Length: > 0 } && int.TryParse(value[0], out int id) && id is >= 0 and <= MaximumId ? id : 0;

        /// <summary>
        /// Extracts the adapter GUID from an advanced property <c>InstanceID</c> such as
        /// <c>{AFBBB3E5-…}::VlanId</c> (pure function, testable).
        /// </summary>
        /// <param name="instanceId">WMI instance ID.</param>
        /// <returns>The GUID with braces, or <see langword="null"/> if the ID has another shape.</returns>
        public static string? ParseInstanceGuid(string? instanceId)
        {
            if (string.IsNullOrEmpty(instanceId)) return null;
            int end = instanceId!.IndexOf("::", StringComparison.Ordinal);
            string candidate = end < 0 ? instanceId : instanceId.Substring(0, end);
            return Guid.TryParse(candidate, out var guid) ? guid.ToString("B").ToUpperInvariant() : null;
        }

        /// <summary>Network adapter class key: one numbered subkey per adapter with its driver settings.</summary>
        private const string NetClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";

        /// <summary>Writes the driver setting of the adapter whose <c>NetCfgInstanceId</c> is <paramref name="guid"/>.</summary>
        private static bool WriteDriverValue(string guid, string keyword, int vlanId)
        {
            using var classKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(NetClassKey);
            if (classKey == null) return false;

            foreach (string name in classKey.GetSubKeyNames())
            {
                Microsoft.Win32.RegistryKey? adapterKey;
                try { adapterKey = classKey.OpenSubKey(name, writable: false); }
                catch (System.Security.SecurityException) { continue; } // "Properties" is not readable
                if (adapterKey == null) continue;

                using (adapterKey)
                {
                    if (!string.Equals(adapterKey.GetValue("NetCfgInstanceId") as string, guid, StringComparison.OrdinalIgnoreCase))
                        continue;
                }

                using var writable = classKey.OpenSubKey(name, writable: true);
                if (writable == null) return false;
                writable.SetValue(keyword, vlanId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Microsoft.Win32.RegistryValueKind.String);
                return true;
            }
            return false;
        }

        private static int ToInt(object? value, int fallback) =>
            value != null && int.TryParse(value.ToString(), out int number) ? number : fallback;

        private static string EscapeWql(string text) => text.Replace("\\", "\\\\").Replace("'", "\\'");
    }
}
