using System.Text.RegularExpressions;
using static ANU.APIs.GoogleDeveloperAPI.IAPManaging.ImageFiles;

namespace ANU.APIs.GoogleDeveloperAPI.IAPManaging
{
    public class Command_LocalesExportAchievementIcons : Command_LocalesAchievementIconsBase
    {
        const int MaxParallel = 6;

        static readonly Regex SizeSuffix = new(@"=[A-Za-z0-9-]*$", RegexOptions.Compiled);

        record PlannedDownload(string AchievementId, string Name, string Url);

        public override async Task ExecuteAsync()
        {
            try
            {
                var verbose = Args.HasFlag("-v");

                if (!CheckGamesProject())
                    return;

                if (string.IsNullOrWhiteSpace(IconsDir) || File.Exists(IconsDir))
                {
                    Console.WriteLine($"[ERROR] '{IconsDir}' is not a directory to write the icons into.");
                    Console.WriteLine("        set 'AchievementIconsDirPath' in your config.json, or pass --icons-dir <path>");
                    return;
                }

                Console.WriteLine("receiving achievements...");

                var achievements = await ListAchievements();

                if (achievements.Count == 0)
                {
                    Console.WriteLine("no achievements, so no icons either.");
                    return;
                }

                var planned = new List<PlannedDownload>();

                foreach (var achievement in achievements)
                {
                    var url = Detail(achievement)?.IconUrl;

                    if (string.IsNullOrWhiteSpace(url))
                    {
                        Console.WriteLine($"Warning: {achievement.Id} \"{NameOf(achievement)}\" has no icon, skipped.");
                        continue;
                    }

                    planned.Add(new PlannedDownload(achievement.Id!, NameOf(achievement), url));
                }

                Console.WriteLine($"downloading {planned.Count} icon(s) of {achievements.Count} achievement(s) into {Path.GetFullPath(IconsDir)}...");

                Directory.CreateDirectory(IconsDir);

                var manifest = await DownloadAll(planned, verbose);

                var order = planned.Select(p => p.AchievementId).ToList();
                manifest = [.. manifest.OrderBy(m => order.IndexOf(m.AchievementId))];

                await SaveManifest(manifest);

                Console.WriteLine();
                Console.WriteLine($"written:  {Path.GetFullPath(IconsDir)}");
                Console.WriteLine($"manifest: {Path.GetFullPath(ManifestPath)}");
                Console.WriteLine($"{manifest.Count} of {planned.Count} icon(s)");

                PrintShared(manifest);
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
                Console.WriteLine();
                Console.WriteLine("if this is a 403, enable the 'Google Play Game Services Publishing API' in your Cloud project");
            }
        }

        static string FullResolution(string url)
            => url.Contains("googleusercontent.com", StringComparison.OrdinalIgnoreCase)
                ? SizeSuffix.Replace(url, "") + "=s0"
                : url;

        async Task<List<ManifestRow>> DownloadAll(List<PlannedDownload> planned, bool verbose)
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
            using var throttle = new SemaphoreSlim(MaxParallel);

            var manifest = new System.Collections.Concurrent.ConcurrentBag<ManifestRow>();
            var failed = 0;

            var tasks = planned.Select(async item =>
            {
                await throttle.WaitAsync();
                try
                {
                    var bytes = await http.GetByteArrayAsync(FullResolution(item.Url));

                    foreach (var stale in Directory.EnumerateFiles(IconsDir, item.AchievementId + ".*"))
                        File.Delete(stale);

                    var file = item.AchievementId + ExtensionOf(bytes);
                    await File.WriteAllBytesAsync(Path.Combine(IconsDir, file), bytes);

                    manifest.Add(new ManifestRow(item.AchievementId, item.Name, file, item.Url, Sha256Of(bytes)));

                    if (verbose)
                    {
                        var size = SizeOf(bytes);
                        var dimensions = size is { } s ? $"{s.Width}x{s.Height}" : "?";
                        Console.WriteLine($"   {item.AchievementId}  {dimensions,-9} {bytes.Length / 1024,5} KB  \"{item.Name}\"");
                    }
                }
                catch (Exception ex)
                {
                    Interlocked.Increment(ref failed);
                    Console.WriteLine($"Warning: could not download the icon of {item.AchievementId} \"{item.Name}\": {ex.Message}");
                }
                finally
                {
                    throttle.Release();
                }
            });

            await Task.WhenAll(tasks);

            if (failed > 0)
                Console.WriteLine($"{failed} download(s) failed, they are not in the manifest. Re-run to try again.");

            return [.. manifest];
        }

        static void PrintShared(List<ManifestRow> manifest)
        {
            var shared = manifest
                .GroupBy(m => m.FileSha256)
                .Where(g => g.Count() > 1)
                .ToList();

            if (shared.Count == 0)
                return;

            Console.WriteLine();
            Console.WriteLine("achievements that share one icon:");

            foreach (var group in shared)
                Console.WriteLine($"        {string.Join(", ", group.Select(m => $"\"{m.Name}\""))}");
        }

        public override string Name => "locales export achievement-icons";

        public override string Description
            => "Downloads the icon of every Play Games Services achievement into one folder, '<achievement_id>.png' each, ready to be redrawn and imported back.";

        public override void PrintHelp()
        {
            Console.WriteLine("locales export achievement-icons [--icons-dir <path>] [--games-project <id>] [-v]");
            Console.WriteLine();
            Console.WriteLine();

            Console.WriteLine("description:");
            CommandLinesUtils.PrintDescription(Description);
            CommandLinesUtils.PrintDescription("Read from the draft version, the one the console edits, falling back to the published one for an achievement never touched since it went live. Downloaded at full resolution.");
            CommandLinesUtils.PrintDescription($"A '{ManifestFileName}' is written next to the icons: achievement id, name, file, the icon url and the hash of the file on disk. That is how 'locales import achievement-icons' tells a redrawn icon from one that is still exactly what the export wrote, and skips the latter.");
            CommandLinesUtils.PrintDescription("Read only towards Google. On disk an existing '<achievement_id>.*' file is overwritten; files named any other way are never touched.");

            Console.WriteLine();
            Console.WriteLine("options:");

            CommandLinesUtils.PrintOption(
                "--icons-dir <path>",
                "Specifies the directory to write the icons into. If not specified, used path from global config json ('AchievementIconsDirPath'), which defaults to './achievement-icons' next to it."
            );
            CommandLinesUtils.PrintOption(
                "--games-project <id>",
                "Play Games Services project id, shown in the console next to the game name as 'Project ID'. Default is the id from global config.json."
            );
            CommandLinesUtils.PrintOption(
                "-v",
                "Include additional verbose output"
            );

            CommandLinesUtils.PrintCommonOptions();
        }
    }
}
