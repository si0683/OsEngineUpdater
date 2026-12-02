using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OsEngineUpdater.Core
{
    /// <summary>
    /// Кнопка «Запустить» в карточке копии: старт готового OsEngine.exe из bin\Debug.
    /// Если OsEngine этой копии уже запущен, второй экземпляр не запускается (две копии
    /// из одной папки портят настройки) — вместо этого показывается его окно.
    /// </summary>
    public static class OsEngineLauncher
    {
        /// <summary>Запуск OsEngine копии. null — успех, иначе текст ошибки для пользователя.</summary>
        public static string Launch(CopyInfo copy)
        {
            if (!File.Exists(copy.OsEngineExePath))
            {
                return "Не найден " + copy.OsEngineExePath + ". Соберите проект или обновите копию.";
            }

            // ищем уже запущенный OsEngine именно этой копии (как UpdateEngine.IsCopyRunning)
            string prefix = copy.Root.TrimEnd('\\') + "\\";

            foreach (Process p in Process.GetProcessesByName("OsEngine"))
            {
                try
                {
                    string path = p.MainModule?.FileName;

                    if (path != null && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        // окно на передний план; у свёрнутого сначала восстановить.
                        // MainWindowHandle может быть нулевым — второй экземпляр всё равно не запускаем
                        IntPtr hWnd = p.MainWindowHandle;

                        if (hWnd != IntPtr.Zero)
                        {
                            if (IsIconic(hWnd))
                            {
                                ShowWindow(hWnd, 9 /*SW_RESTORE*/);
                            }

                            SetForegroundWindow(hWnd);
                        }

                        return null;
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

            try
            {
                // рабочая папка обязательна: OsEngine читает настройки по относительным путям
                using Process started = Process.Start(new ProcessStartInfo(copy.OsEngineExePath)
                {
                    WorkingDirectory = Path.GetDirectoryName(copy.OsEngineExePath),
                    UseShellExecute = true
                });

                return null;
            }
            catch (Exception ex)
            {
                return "Не удалось запустить OsEngine: " + ex.Message;
            }
        }

        /// <summary>Корни копий, у которых сейчас запущен OsEngine. Один проход по процессам OsEngine.</summary>
        public static HashSet<string> FindRunningRoots(IEnumerable<CopyInfo> copies)
        {
            HashSet<string> roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<CopyInfo> list = copies.ToList();

            if (list.Count == 0)
            {
                return roots;
            }

            foreach (Process p in Process.GetProcessesByName("OsEngine"))
            {
                try
                {
                    string path = p.MainModule?.FileName;

                    if (path == null)
                    {
                        continue;
                    }

                    foreach (CopyInfo copy in list)
                    {
                        if (path.StartsWith(copy.Root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                        {
                            roots.Add(copy.Root);
                        }
                    }
                }
                catch
                {
                    // нет доступа к процессу — пропускаем
                }
                finally
                {
                    p.Dispose();
                }
            }

            return roots;
        }

        /// <summary>Вежливое закрытие OsEngine копии (как крестик окна). null — успех или уже закрыт, иначе текст ошибки. Kill никогда не вызывается.</summary>
        public static string Close(CopyInfo copy)
        {
            string prefix = copy.Root.TrimEnd('\\') + "\\";

            foreach (Process p in Process.GetProcessesByName("OsEngine"))
            {
                try
                {
                    string path = p.MainModule?.FileName;

                    if (path == null || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    // окно на передний план, чтобы диалог подтверждения OsEngine был виден; свёрнутое сначала восстановить
                    IntPtr hWnd = p.MainWindowHandle;

                    if (hWnd != IntPtr.Zero)
                    {
                        if (IsIconic(hWnd))
                        {
                            ShowWindow(hWnd, 9 /*SW_RESTORE*/);
                        }

                        SetForegroundWindow(hWnd);
                    }

                    if (!p.CloseMainWindow())
                    {
                        return "У OsEngine этой копии нет окна, которое можно закрыть. Закройте его вручную.";
                    }

                    return null;
                }
                catch (Exception ex)
                {
                    return "Не удалось закрыть OsEngine: " + ex.Message;
                }
                finally
                {
                    p.Dispose();
                }
            }

            // процесс не найден — уже закрыт
            return null;
        }

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);
    }
}
