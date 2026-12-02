using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace OsEngineUpdater.Core
{
    public static class CopyBuilder
    {
        public static async Task<int> RunAsync(CopyInfo copy, string command, Action<string> onLine, CancellationToken ct)
        {
            ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c " + command)
            {
                WorkingDirectory = copy.Root,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            psi.Environment["DOTNET_CLI_UI_LANGUAGE"] = "ru";

            using Process p = new Process { StartInfo = psi };
            p.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) onLine(e.Data); };
            p.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) onLine(e.Data); };
            Stopwatch stopwatch = Stopwatch.StartNew();
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();

            try
            {
                await p.WaitForExitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    p.Kill(true);
                }
                catch
                {
                    // Процесс мог завершиться до отмены.
                }

                throw;
            }

            // сборка «без изменений» (~1 с) не настоящая длительность: с ней процент сразу упирался бы в 99
            if (p.ExitCode == 0 && stopwatch.Elapsed >= TimeSpan.FromSeconds(5))
            {
                SaveLastDuration(copy, stopwatch.Elapsed);
            }

            return p.ExitCode;
        }

        public static async Task<bool> HasDotnetSdkAsync(CancellationToken ct)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("dotnet", "--list-sdks")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using Process p = Process.Start(psi);

                if (p == null)
                {
                    return false;
                }

                Task<string> output = p.StandardOutput.ReadToEndAsync(ct);
                _ = p.StandardError.ReadToEndAsync(ct);
                await p.WaitForExitAsync(ct);
                return p.ExitCode == 0 && !string.IsNullOrWhiteSpace(await output);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // dotnet не найден в PATH
                return false;
            }
        }

        public static TimeSpan? LoadLastDuration(CopyInfo copy)
        {
            try
            {
                string path = Path.Combine(copy.DataDir, "last-build-seconds.txt");
                string text = File.ReadAllText(path).Trim();

                if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long seconds) && seconds > 0)
                {
                    return TimeSpan.FromSeconds(seconds);
                }
            }
            catch
            {
                // Длительность нужна только для приблизительного процента.
            }

            return null;
        }

        private static void SaveLastDuration(CopyInfo copy, TimeSpan d)
        {
            try
            {
                Directory.CreateDirectory(copy.DataDir);
                string seconds = ((long)d.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                File.WriteAllText(Path.Combine(copy.DataDir, "last-build-seconds.txt"), seconds);
            }
            catch
            {
                // Неудачное сохранение длительности не влияет на результат сборки.
            }
        }

        public static bool IsOsEngineRunning(CopyInfo copy)
        {
            string prefix = copy.Root.TrimEnd('\\') + "\\";

            foreach (Process p in Process.GetProcessesByName("OsEngine"))
            {
                try
                {
                    string path = p.MainModule?.FileName;

                    if (path != null && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                catch
                {
                    // нет доступа к процессу — не наш
                }
                finally
                {
                    p.Dispose();
                }
            }

            return false;
        }
    }
}
