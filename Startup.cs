using Microsoft.Win32;
using Windows.ApplicationModel;

namespace mawqoot;

/// <summary>Starting with Windows. The Store version has a startup task for it, the downloaded one an entry in the registry.</summary>
internal static class Startup
{
    private const string Run = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string Name = "Mawqoot"; // Also in installer.iss.

    /// <summary>Null for the downloaded version.</summary>
    public static Package? Package { get; } = FindPackage();

    public static async Task<StartupTaskState> GetAsync()
    {
        if (Package is not null) return (await StartupTask.GetAsync("mawqoot")).State;
        if (Registry.GetValue(Run, Name, null) is null) return StartupTaskState.Disabled;
        // Windows Settings leaves the entry and writes an odd number here when the user turns it off there.
        return Registry.GetValue(Approved, Name, null) is byte[] { Length: > 0 } state && state[0] % 2 == 1 ? StartupTaskState.DisabledByUser : StartupTaskState.Enabled;
    }

    public static async Task SetAsync(bool isOn)
    {
        if (Package is not null)
        {
            var task = await StartupTask.GetAsync("mawqoot");
            if (isOn) await task.RequestEnableAsync();
            else task.Disable();
        }
        else if (isOn) Registry.SetValue(Run, Name, $"\"{Environment.ProcessPath}\"");
        else
        {
            using var key = Registry.CurrentUser.OpenSubKey(Run[(Run.IndexOf('\\') + 1)..], writable: true);
            key?.DeleteValue(Name, throwOnMissingValue: false);
        }
    }

    private static Package? FindPackage()
    {
        try
        {
            return Package.Current;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
