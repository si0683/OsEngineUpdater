using System.Security.Cryptography;
using System.Text;

namespace OsEngineUpdater.Core
{
    /// <summary>
    /// История официального репозитория: какие пути в нём были когда-либо и какие версии (git-blob-SHA) у них были.
    /// Нужна, чтобы найти старые официальные файлы, удалённые из OsEngine до того, как утилита начала следить за копией:
    /// их нет в official-manifest.txt, и обычное обновление их не трогает, а сборка падает на дублях типов.
    /// Хранится один раз на компьютер: облегчённый клон без содержимого файлов (--filter=blob:none, ~10 МБ).
    /// </summary>
    public sealed class OfficialHistory
    {
        /// <summary>Путь → все версии файла (git-blob-SHA), которые когда-либо были в репозитории.</summary>
        public Dictionary<string, HashSet<string>> Versions { get; } = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Пути в коммите, до которого обновлена копия.</summary>
        public HashSet<string> Current { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static string CacheRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OsEngineUpdater", "history");

        /// <summary>Скачать (или дополнить) историю и прочитать её до коммита sha.</summary>
        public static async Task<OfficialHistory> LoadAsync(UpdaterConfig cfg, string sha, CancellationToken ct)
        {
            string key = $"{cfg.Owner}_{cfg.Repo}".ToLowerInvariant();
            string dir = Path.Combine(CacheRoot, key + ".git");

            // одна копия истории на компьютер: окно и задания Планировщика не должны качать её одновременно
            using Semaphore guard = new Semaphore(1, 1, "Local\\OsEngineUpdater.History." + Hash(key));

            if (!guard.WaitOne(TimeSpan.FromMinutes(10)))
            {
                throw new InvalidOperationException("история OsEngine занята другим обновлением.");
            }

            try
            {
                await FetchAsync(cfg, dir, sha, ct);
                return await ReadAsync(dir, sha, ct);
            }
            finally
            {
                guard.Release();
            }
        }

        private static async Task FetchAsync(UpdaterConfig cfg, string dir, string sha, CancellationToken ct)
        {
            string url = $"https://github.com/{cfg.Owner}/{cfg.Repo}.git";
            string refspec = $"+refs/heads/{cfg.Branch}:refs/heads/{cfg.Branch}";

            if (Directory.Exists(dir))
            {
                if (await HasCommitAsync(dir, sha, ct))
                {
                    return;
                }

                (int code, _, _) = await GitRunner.RunAsync(dir, ct, "fetch", "-q", "--filter=blob:none", url, refspec);

                if (code == 0 && await HasCommitAsync(dir, sha, ct))
                {
                    return;
                }

                // испорченный или чужой кэш — качаем заново
                PackageManager.DeleteTree(dir);
            }

            Directory.CreateDirectory(CacheRoot);
            (int c, _, string err) = await GitRunner.RunAsync(CacheRoot, ct, "clone", "-q", "--bare", "--filter=blob:none", "--branch", cfg.Branch, url, dir);

            if (c != 0)
            {
                PackageManager.DeleteTree(dir);
                throw new InvalidOperationException(GitRunner.ShortError(err));
            }

            if (!await HasCommitAsync(dir, sha, ct))
            {
                throw new InvalidOperationException($"в истории нет коммита {sha}.");
            }
        }

        private static async Task<bool> HasCommitAsync(string dir, string sha, CancellationToken ct)
        {
            (int code, _, _) = await GitRunner.RunAsync(dir, ct, "cat-file", "-e", sha + "^{commit}");
            return code == 0;
        }

        private static async Task<OfficialHistory> ReadAsync(string dir, string sha, CancellationToken ct)
        {
            OfficialHistory h = new OfficialHistory();

            (int code, string tree, string err) = await GitRunner.RunAsync(dir, ct, "ls-tree", "-r", "-z", "--name-only", sha);

            if (code != 0)
            {
                throw new InvalidOperationException(GitRunner.ShortError(err));
            }

            foreach (string p in tree.Split('\0'))
            {
                if (p.Length > 0)
                {
                    h.Current.Add(p);
                }
            }

            // все изменения файлов во всех коммитах: ":старый_режим новый_режим старый_sha новый_sha статус\tпуть"
            (code, string log, err) = await GitRunner.RunAsync(dir, ct, "-c", "core.quotepath=false", "log", "--root", "-m",
                "--format=", "--raw", "--no-abbrev", "--no-renames", sha);

            if (code != 0)
            {
                throw new InvalidOperationException(GitRunner.ShortError(err));
            }

            foreach (string line in log.Split('\n'))
            {
                int tab = line.IndexOf('\t');

                if (!line.StartsWith(':') || tab < 0)
                {
                    continue;
                }

                string path = line.Substring(tab + 1).TrimEnd('\r');
                string[] meta = line.Substring(0, tab).Split(' ');

                if (meta.Length < 5)
                {
                    continue;
                }

                if (!h.Versions.TryGetValue(path, out HashSet<string> versions))
                {
                    versions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    h.Versions[path] = versions;
                }

                AddSha(versions, meta[2]);
                AddSha(versions, meta[3]);
            }

            return h;
        }

        private static void AddSha(HashSet<string> versions, string sha)
        {
            if (sha.Length == 40 && sha.Any(ch => ch != '0'))
            {
                versions.Add(sha);
            }
        }

        private static string Hash(string s)
        {
            return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s))).Substring(0, 12);
        }
    }
}
