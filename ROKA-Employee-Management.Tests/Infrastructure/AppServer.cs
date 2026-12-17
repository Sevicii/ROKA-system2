using System.Diagnostics;

namespace ROKA_Employee_Management.Tests.Infrastructure;

/// <summary>
/// Makes sure the web app is running at <see cref="TestSettings.BaseUrl"/> before the tests start.
/// If nothing answers there, it starts the web project with "dotnet run --launch-profile http"
/// (port 5056, Development mode) and stops it again when the test run ends.
/// </summary>
public static class AppServer
{
    private static Process? _started;

    public static async Task EnsureRunningAsync()
    {
        if (await IsUpAsync())
        {
            await WarmUpAsync();
            return;
        }

        var project = FindWebProject()
            ?? throw new InvalidOperationException(
                $"The app is not running at {TestSettings.BaseUrl} and the web project folder could not be found. " +
                "Start it with: dotnet run --launch-profile http (in the ROKA-Employee-Management folder).");

        var projectDir = Path.GetDirectoryName(project)!;
        var builtDll = Path.Combine(projectDir, "bin", "Debug", "net10.0", "ROKA-Employee-Management.dll");
        // Visual Studio builds the app before Run All; skipping the build avoids a "file in use" error
        // when another copy of the app is already open.
        var noBuild = File.Exists(builtDll) ? " --no-build" : "";

        var info = new ProcessStartInfo("dotnet", $"run --launch-profile http{noBuild}")
        {
            WorkingDirectory = projectDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        _started = Process.Start(info) ?? throw new InvalidOperationException("Could not start the web app.");
        _started.OutputDataReceived += (_, _) => { };
        _started.ErrorDataReceived += (_, e) => { if (e.Data != null) TestContext.Progress.WriteLine("[app] " + e.Data); };
        _started.BeginOutputReadLine();
        _started.BeginErrorReadLine();

        var deadline = DateTime.UtcNow.AddMinutes(3);
        while (DateTime.UtcNow < deadline)
        {
            if (_started.HasExited)
                throw new InvalidOperationException(
                    $"The web app stopped while starting (exit code {_started.ExitCode}). Is port 5056 already in use?");
            if (await IsUpAsync())
            {
                await WarmUpAsync();
                return;
            }
            await Task.Delay(1000);
        }
        Stop();
        throw new TimeoutException($"The web app did not answer at {TestSettings.BaseUrl} within 3 minutes.");
    }

    /// <summary>
    /// Requests the login page and the app's own files it links to (CSS, JS, images) once, so the first
    /// test does not pay the app's first-request start-up cost inside its 15-second browser timeout.
    /// </summary>
    private static async Task WarmUpAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            var html = await http.GetStringAsync(TestSettings.BaseUrl + "/Account/Login");
            var assets = System.Text.RegularExpressions.Regex.Matches(html, "(?:href|src)=\"(/[^\"#]+)\"")
                .Select(m => m.Groups[1].Value)
                .Distinct();
            foreach (var asset in assets)
            {
                try { using var _ = await http.GetAsync(TestSettings.BaseUrl + asset); }
                catch { /* a missing file is the page's problem, not the warm-up's */ }
            }
        }
        catch
        {
            // Warm-up is best effort; the tests report any real problem.
        }
    }

    public static void Stop()
    {
        if (_started is { HasExited: false })
            _started.Kill(entireProcessTree: true);
        _started?.Dispose();
        _started = null;
    }

    private static async Task<bool> IsUpAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            using var response = await http.GetAsync(TestSettings.BaseUrl + "/Account/Login");
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Walks up from the test output folder to the folder that holds the web project.</summary>
    private static string? FindWebProject()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "ROKA-Employee-Management", "ROKA-Employee-Management.csproj");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
