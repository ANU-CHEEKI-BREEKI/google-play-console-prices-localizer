using System.Text.RegularExpressions;
using GamesConfig = Google.Apis.GamesConfiguration.v1configuration;

namespace ANU.APIs.GoogleDeveloperAPI.IAPManaging
{
    public class Command_LocalesImportLeaderboards : CommandBase
    {
        const string NameField = "name";

        public override bool NeedsAndroidPublisher => false;
        public override bool NeedsGamesConfiguration => true;

        public override async Task ExecuteAsync()
        {
            try
            {
                var verbose = Args.HasFlag("-v");
                var dryRun = Args.HasFlag("-n") || Args.HasFlag("--dry-run");

                if (string.IsNullOrWhiteSpace(GamesProjectId))
                {
                    Console.WriteLine("no games project id. specify 'GamesProjectId' in config.json, or pass --games-project <id>");
                    return;
                }

                var path = Config.LeaderboardTranslationsFilePath;
                if (!File.Exists(path))
                {
                    Console.WriteLine($"[ERROR] no csv at {Path.GetFullPath(path)}");
                    Console.WriteLine("        run 'locales export leaderboards' first, or pass --csv <path>");
                    return;
                }

                var csv = await Translations.LoadAsync(path, await LoadLocalesFile(verbose), verbose);
                Console.WriteLine($"read {csv.Rows.Count} key(s) in {csv.Locales.Count} language(s) from {Path.GetFullPath(path)}");

                var clashes = csv.Locales
                    .SelectMany(locale => csv.Rows
                        .Where(r => r.Field == NameField && r.Values.ContainsKey(locale.Locale))
                        .GroupBy(r => r.Values[locale.Locale].Trim(), StringComparer.OrdinalIgnoreCase)
                        .Where(g => g.Count() > 1)
                        .Select(g => $"[{locale.Column}] \"{g.Key}\" is used by {string.Join(" and ", g.Select(r => r.Id))}"))
                    .ToList();

                if (clashes.Count > 0)
                {
                    Console.WriteLine($"[ERROR] {clashes.Count} leaderboard name(s) are not unique within their language, nothing was sent:");
                    foreach (var clash in clashes)
                        Console.WriteLine($"        {clash}");
                    return;
                }

                Console.WriteLine("receiving leaderboards...");

                var leaderboards = (await GamesService!.LeaderboardConfigurations.ListAllAsync(GamesProjectId))
                    .Where(l => !string.IsNullOrWhiteSpace(l.Id))
                    .ToDictionary(l => l.Id!, StringComparer.Ordinal);

                var changed = new List<(GamesConfig.Data.LeaderboardConfiguration Leaderboard, Dictionary<string, string> Values)>();

                foreach (var group in csv.ById)
                {
                    if (!leaderboards.TryGetValue(group.Key, out var leaderboard))
                    {
                        Console.WriteLine($"Warning: no leaderboard '{group.Key}' in this games project, skipped.");
                        continue;
                    }

                    var values = group.Where(r => r.Field == NameField).SelectMany(r => r.Values)
                        .ToDictionary(v => v.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);

                    foreach (var row in group.Where(r => r.Field != NameField))
                        Console.WriteLine($"Warning: '{row.Key}' is not a {NameField}, skipped.");

                    var current = (leaderboard.Draft ?? leaderboard.Published)?.Name;
                    var differs = values.Where(v => current.ValueFor(v.Key) != v.Value).ToDictionary(v => v.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);

                    if (differs.Count > 0)
                        changed.Add((leaderboard, differs));
                }

                Console.WriteLine();
                Console.WriteLine($"{changed.Count} leaderboard(s) to update.");

                foreach (var (leaderboard, values) in changed)
                    Console.WriteLine($"        {leaderboard.Id}  {string.Join(", ", values.Select(v => $"{v.Key}: {v.Value}"))}");

                if (changed.Count == 0)
                    return;

                if (dryRun)
                {
                    Console.WriteLine();
                    Console.WriteLine("dry run, nothing was sent.");
                    return;
                }

                var refused = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var written = 0;

                foreach (var (leaderboard, values) in changed)
                {
                    if (await Write(leaderboard, values, refused))
                        written++;
                }

                Console.WriteLine();
                Console.WriteLine($"updated {written} leaderboard(s), in the draft. Publish the games services configuration in the console to put them in front of players.");

                if (refused.Count > 0)
                {
                    Console.WriteLine();
                    Console.WriteLine($"Google refused {string.Join(", ", refused)}: not added to the games project. Add them once:");
                    Console.WriteLine("        Play Games Services -> Setup and management -> Configuration -> Edit properties -> Manage translations");
                    Console.WriteLine("then run this command again.");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
            }
        }

        async Task<bool> Write(GamesConfig.Data.LeaderboardConfiguration leaderboard, Dictionary<string, string> values, HashSet<string> refused)
        {
            for (int attempt = 0; attempt <= values.Count + 1; attempt++)
            {
                var fresh = await GamesService!.LeaderboardConfigurations.Get(leaderboard.Id).ExecuteAsync();
                fresh.Draft ??= fresh.Published ?? new GamesConfig.Data.LeaderboardConfigurationDetail();
                fresh.Draft.Name ??= new GamesConfig.Data.LocalizedStringBundle();
                fresh.Draft.Name.Translations ??= [];

                var sent = 0;
                foreach (var (locale, value) in values.Where(v => !refused.Contains(v.Key)))
                {
                    var existing = fresh.Draft.Name.Translations.FirstOrDefault(t => string.Equals(t.Locale, locale, StringComparison.OrdinalIgnoreCase));
                    if (existing is null)
                        fresh.Draft.Name.Translations.Add(new GamesConfig.Data.LocalizedString { Locale = locale, Value = value });
                    else
                        existing.Value = value;
                    sent++;
                }

                if (sent == 0)
                    return false;

                try
                {
                    await GamesService.LeaderboardConfigurations.Update(fresh, fresh.Id).ExecuteAsync();
                    Console.WriteLine($"   {fresh.Id}: {sent} language(s)");
                    return true;
                }
                catch (Google.GoogleApiException ex)
                {
                    var match = Regex.Match(ex.Message, @"The locale (?<locale>[A-Za-z0-9\-_]+) in the \w+ field is not supported");
                    if (!match.Success)
                    {
                        Console.WriteLine($"[ERROR] Google refused {fresh.Id}: {ex.Message.Trim()}");
                        return false;
                    }

                    refused.Add(match.Groups["locale"].Value);
                }
            }

            return false;
        }

        public override string Name => "locales import leaderboards";

        public override string Description
            => "Writes a translated leaderboards csv back into Play Games Services, in the draft.";

        public override void PrintHelp()
        {
            Console.WriteLine("locales import leaderboards [--csv <path>] [--locales-file <path>] [--games-project <id>] [-n|--dry-run] [-v]");
            Console.WriteLine();
            Console.WriteLine();

            Console.WriteLine("description:");
            CommandLinesUtils.PrintDescription(Description);
            CommandLinesUtils.PrintDescription($"Reads the csv 'locales export leaderboards' writes: keys '<leaderboard_id>{Command_LocalesExportLeaderboards.NameSuffix}', one column per language. Empty cells are left alone, identical values are not sent.");
            CommandLinesUtils.PrintDescription("A language Google refuses because it is not added to the games project is dropped for the rest of the run and named at the end: add it in the console (Manage translations) and run again.");
            CommandLinesUtils.PrintDescription("Score format, order and limits never change. Only the draft is written; publish the games services configuration in the console.");

            Console.WriteLine();
            Console.WriteLine("options:");

            CommandLinesUtils.PrintOption(
                "--csv <path>",
                "Specifies path to the csv to read. Default is the path from global config json ('LeaderboardTranslationsFilePath'), './leaderboard-translations.csv' next to it."
            );
            CommandLinesUtils.PrintOption("--locales-file <path>", "The json that maps a column name back to its locale code. Default './locales.json' next to config.json.");
            CommandLinesUtils.PrintOption("--games-project <id>", "Play Games Services project id. Default is the id from global config.json.");
            CommandLinesUtils.PrintOption("-n|--dry-run", "Show what would be written and send nothing.");
            CommandLinesUtils.PrintOption("-v", "Include additional verbose output");

            CommandLinesUtils.PrintCommonOptions();
        }
    }
}
