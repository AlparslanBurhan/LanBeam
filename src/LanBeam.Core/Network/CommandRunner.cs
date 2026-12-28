using System.Diagnostics;

namespace LanBeam.Core.Network;

/// <summary>Yalnız okuyan küçük sistem araçlarını (networksetup, ioreg) çalıştırır.</summary>
internal static class CommandRunner
{
    /// <summary>Standart çıktı; araç yoksa, hata verirse ya da süreyi aşarsa null.</summary>
    public static string? TryRun(string file, string[] arguments, TimeSpan timeout)
    {
        try
        {
            using Process? p = Process.Start(new ProcessStartInfo(file, arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (p is null) return null;
            Task<string> output = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!output.Wait(timeout) || !p.WaitForExit(1000))
            {
                p.Kill();
                return null;
            }
            return p.ExitCode == 0 ? output.Result : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
