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
        if (await IsUpAsync()) return;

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
            if (await IsUpAsync()) return;
            await Task.Delay(1000);
        }
        Stop();
        throw new TimeoutException($"The web app did not answer at {TestSettings.BaseUrl} within 3 minutes.");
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
