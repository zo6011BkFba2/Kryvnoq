using System.Diagnostics;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Windows.Forms;

namespace Kryvnoq.Launcher;

internal static class Program
{
    private const int ApiPort = 5102;
    private const string ApiAddress = "http://127.0.0.1:5102";
    private static readonly HttpClient ApiClient = new() { Timeout = TimeSpan.FromSeconds(2) };
    private static readonly object LogLock = new();

    [STAThread]
    private static async Task<int> Main()
    {
        Process? apiProcess = null;
        var logPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Kryvnoq", "API", "launcher.log");

        try
        {
            var packageDirectory = AppContext.BaseDirectory;
            var apiPath = Path.Combine(packageDirectory, "api", "KryvnoqAPI.exe");
            var desktopPath = Path.Combine(packageDirectory, "desktop", "Kryvnoq.Desktop.exe");
            if (!File.Exists(apiPath) || !File.Exists(desktopPath))
                throw new FileNotFoundException("The Kryvnoq package is incomplete. Extract the entire package folder before launching it.");

            Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
            AppendLog(logPath, "Starting the packaged Kryvnoq API.");

            if (await IsPortInUseAsync(ApiPort))
                throw new InvalidOperationException($"Port {ApiPort} is already in use. Close the other service and start Kryvnoq again.");

            apiProcess = StartApi(apiPath, logPath);
            await WaitForApiAsync(apiProcess, logPath);

            AppendLog(logPath, "API is ready. Starting the desktop application.");
            var desktopStartInfo = new ProcessStartInfo
            {
                FileName = desktopPath,
                WorkingDirectory = Path.GetDirectoryName(desktopPath)!,
                UseShellExecute = false
            };
            desktopStartInfo.Environment["KRYVNOQ_API_URL"] = $"{ApiAddress}/";
            using var desktopProcess = Process.Start(desktopStartInfo)
                ?? throw new InvalidOperationException("Windows could not start the Kryvnoq desktop application.");

            await desktopProcess.WaitForExitAsync();
            return desktopProcess.ExitCode;
        }
        catch (Exception exception)
        {
            AppendLog(logPath, exception.ToString());
            MessageBox.Show(
                $"Kryvnoq could not start.\n\n{exception.Message}\n\nDetails are in:\n{logPath}",
                "Kryvnoq startup error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return 1;
        }
        finally
        {
            if (apiProcess is not null)
            {
                try
                {
                    if (!apiProcess.HasExited)
                    {
                        apiProcess.Kill(entireProcessTree: true);
                        await apiProcess.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                    }
                }
                catch (InvalidOperationException)
                {
                }
                catch (System.ComponentModel.Win32Exception)
                {
                }
                catch (TimeoutException)
                {
                }
                finally
                {
                    apiProcess.Dispose();
                }
            }
        }
    }

    private static Process StartApi(string apiPath, string logPath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = apiPath,
            WorkingDirectory = Path.GetDirectoryName(apiPath)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("--urls");
        startInfo.ArgumentList.Add(ApiAddress);
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        startInfo.Environment["DOTNET_ENVIRONMENT"] = "Production";

        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, eventArgs) => AppendLogLine(logPath, eventArgs.Data);
        process.ErrorDataReceived += (_, eventArgs) => AppendLogLine(logPath, eventArgs.Data);
        if (!process.Start())
        {
            process.Dispose();
            throw new InvalidOperationException("Windows could not start the bundled API process.");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private static async Task WaitForApiAsync(Process apiProcess, string logPath)
    {
        var stopwatch = Stopwatch.StartNew();
        Exception? lastError = null;

        while (stopwatch.Elapsed < TimeSpan.FromSeconds(45))
        {
            if (apiProcess.HasExited)
                throw new InvalidOperationException($"The bundled API stopped during startup (exit code {apiProcess.ExitCode}). Check the API log.");

            try
            {
                using var response = await ApiClient.GetAsync($"{ApiAddress}/api/devtools/counts");
                if (response.IsSuccessStatusCode)
                {
                    var counts = await response.Content.ReadFromJsonAsync<DevelopmentCounts>();
                    if (counts is { IsDevelopment: false, TutorialCount: >= 0, ExerciseCount: >= 0 })
                    {
                        AppendLog(logPath, "Production API health check succeeded.");
                        return;
                    }
                }
                lastError = new InvalidOperationException($"API health check returned HTTP {(int)response.StatusCode} or an unexpected payload.");
            }
            catch (OperationCanceledException)
            {
                lastError = new TimeoutException("The API health check timed out.");
            }
            catch (HttpRequestException exception)
            {
                lastError = exception;
            }
            catch (JsonException exception)
            {
                lastError = exception;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }

        throw new TimeoutException("The bundled API did not become ready within 45 seconds.", lastError);
    }

    private static async Task<bool> IsPortInUseAsync(int port)
    {
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync("127.0.0.1", port).WaitAsync(TimeSpan.FromMilliseconds(500));
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private static void AppendLogLine(string logPath, string? line)
    {
        if (!string.IsNullOrEmpty(line))
            AppendLog(logPath, line);
    }

    private static void AppendLog(string logPath, string message)
    {
        try
        {
            lock (LogLock)
                File.AppendAllText(logPath, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class DevelopmentCounts
    {
        public bool IsDevelopment { get; set; }
        public int TutorialCount { get; set; }
        public int ExerciseCount { get; set; }
    }
}