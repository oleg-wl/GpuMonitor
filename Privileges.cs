using System;
using System.Diagnostics;
using System.Security.Principal;

namespace GpuMonitor;

internal static class Privileges
{
    public static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    /// <summary>True if the current process can capture FPS (PresentMon):
    /// either elevated, or the current user is a member of the "Performance Log Users"
    /// group (checked via the access token, with a SAM fallback).</summary>
    public static bool CanCaptureFps()
    {
        if (IsAdministrator()) return true;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            foreach (var g in identity.Groups)
                if (g.Value == "S-1-5-32-559") return true;
        }
        catch { /* ignore */ }
        return IsInPerfLogUsers(Environment.UserName);
    }

    /// <summary>Resolve the localized name of the built-in "Performance Log Users"
    /// group (S-1-5-32-559) so the feature works on non-English Windows too.</summary>
    public static string GetPerfLogUsersGroupName()
    {
        try
        {
            var sid = new SecurityIdentifier("S-1-5-32-559");
            var account = (NTAccount)sid.Translate(typeof(NTAccount));
            string name = account.Value;
            int idx = name.LastIndexOf('\\');
            return idx >= 0 ? name.Substring(idx + 1) : name;
        }
        catch
        {
            return "Performance Log Users";
        }
    }

    public static bool IsInPerfLogUsers(string user)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "net",
                Arguments = $"localgroup \"{GetPerfLogUsersGroupName()}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi);
            string output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();

            foreach (var line in output.Split('\n'))
            {
                string t = line.Trim();
                if (t.Equals(user, StringComparison.OrdinalIgnoreCase) ||
                    t.EndsWith("\\" + user, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch { /* ignore */ }
        return false;
    }
}
