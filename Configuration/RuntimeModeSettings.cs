namespace LibraryApi.Configuration;

/// <summary>Require an intentional mode and host list before accepting production traffic.</summary>
public sealed class RuntimeModeSettings
{
    public string? ReadOnly { get; set; }
    public string? DisableRegistration { get; set; }
    public string? AllowedHosts { get; set; }

    public static bool HasExactHosts(string? hosts)
    {
        if (string.IsNullOrWhiteSpace(hosts)) return false;
        var entries = hosts.Split(';', StringSplitOptions.TrimEntries);
        return entries.All(host => !host.Contains('*') &&
            Uri.CheckHostName(host) is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6);
    }
}
