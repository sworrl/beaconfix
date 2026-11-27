using System;
using System.Diagnostics;
using System.IO;

internal static class HookHost
{
    private static int Main(string[] args)
    {
        var script = args.Length > 0
            ? args[0]
            : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "BeaconFix-TaskbarClick.ps1");
        if (!File.Exists(script))
        {
            return 2;
        }

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -STA -ExecutionPolicy Bypass -File \"" + script + "\"",
            WorkingDirectory = Path.GetDirectoryName(script) ?? AppDomain.CurrentDomain.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = false,
            RedirectStandardOutput = false,
            RedirectStandardError = false
        };

        using (var child = Process.Start(psi))
        {
            if (child == null) return 3;
            child.WaitForExit();
            return child.ExitCode;
        }
    }
}
