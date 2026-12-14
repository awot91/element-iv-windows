using System.Runtime.Versioning;
using Microsoft.Win32;

namespace ElementIV.App;

/// <summary>Whether the app starts when the user signs in.</summary>
public interface IStartup
{
    bool IsSupported { get; }

    bool IsEnabled { get; set; }
}

/// <summary>
/// The per-user "Run" entry of the registry: the same place Task Manager's Startup tab lists, and
/// one that needs no administrator rights.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsStartup(string exePath) : IStartup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "ElementIV";

    private string Command => $"\"{exePath}\"";

    public bool IsSupported => true;

    /// <summary>On only while the entry points at this copy of the app; one left behind by a copy that was moved does not count.</summary>
    public bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return string.Equals(key?.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception problem) when (problem is System.Security.SecurityException or IOException or UnauthorizedAccessException) { return false; }
        }
        set
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                if (value) key.SetValue(Name, Command);
                else key.DeleteValue(Name, throwOnMissingValue: false);
            }
            catch (Exception problem) when (problem is System.Security.SecurityException or IOException or UnauthorizedAccessException) { }
        }
    }
}

/// <summary>Where there is no such thing, or in tests.</summary>
public sealed class NoStartup : IStartup
{
    public bool IsSupported => false;

    public bool IsEnabled { get => false; set { } }
}
