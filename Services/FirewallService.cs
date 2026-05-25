// Copyright (c) 2026 Holger Imbery. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace PigeonPost.Services;

/// <summary>
/// Checks and manages the Windows Firewall inbound rule for PigeonPost.
///
/// <para>
/// Uses <c>netsh advfirewall</c> for the check (no elevation required) and
/// an elevated <c>cmd.exe</c> process for adding/updating the rule.
/// </para>
/// </summary>
public static class FirewallService
{
    private const string RuleName = "PigeonPost";

    /// <summary>
    /// Returns <c>true</c> when an inbound TCP firewall rule named "PigeonPost"
    /// allows the given <paramref name="port"/>.
    /// Does not require elevation.
    /// </summary>
    public static async Task<bool> HasRuleForPortAsync(int port)
    {
        try
        {
            var psi = new ProcessStartInfo("netsh")
            {
                Arguments = $"advfirewall firewall show rule name={RuleName} dir=in verbose",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi)!;
            var output = await proc.StandardOutput.ReadToEndAsync();
            await proc.WaitForExitAsync();

            if (output.Contains("No rules match", StringComparison.OrdinalIgnoreCase))
                return false;

            var portStr = port.ToString();
            foreach (var line in output.Split('\n'))
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith("LocalPort", StringComparison.OrdinalIgnoreCase))
                    continue;

                var colon = trimmed.IndexOf(':');
                if (colon < 0) continue;

                var value = trimmed[(colon + 1)..].Trim();
                foreach (var p in value.Split(','))
                {
                    if (p.Trim() == portStr)
                        return true;
                }
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Launches an elevated process to delete any existing "PigeonPost" inbound rule
    /// and add a new one for <paramref name="port"/>.
    /// Shows a UAC prompt; returns <c>false</c> if the user cancels elevation.
    /// </summary>
    public static async Task<bool> AddRuleElevated(int port)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c netsh advfirewall firewall delete rule name={RuleName} dir=in & " +
                            $"netsh advfirewall firewall add rule name={RuleName} " +
                            $"dir=in action=allow protocol=TCP localport={port}",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using var proc = Process.Start(psi);
            if (proc is null) return false;

            await proc.WaitForExitAsync();
            return proc.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // UAC was cancelled by the user.
            return false;
        }
    }
}
