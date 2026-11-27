using System;
using System.Diagnostics;
using System.IO;

internal static class ProviderHost
{
    private static int Main(string[] args)
    {
        var dir = AppDomain.CurrentDomain.BaseDirectory;
        var provider = Path.Combine(dir, "provider.ps1");
        if (!File.Exists(provider))
        {
            Console.Error.WriteLine("provider.ps1 not found: " + provider);
            return 2;
        }

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + provider + "\"",
            WorkingDirectory = dir,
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
