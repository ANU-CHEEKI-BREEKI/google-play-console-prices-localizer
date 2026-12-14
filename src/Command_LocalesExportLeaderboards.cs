namespace ANU.APIs.GoogleDeveloperAPI.IAPManaging
{
    public class Command_LocalesExportLeaderboards : CommandBase
    {
        public const string NameSuffix = ".name";
        const int NameLimit = 100;

        public override bool NeedsAndroidPublisher => false;
        public override bool NeedsGamesConfiguration => true;

        public override async Task ExecuteAsync()
        {
            try
            {
                var verbose = Args.HasFlag("-v");

                if (string.IsNullOrWhiteSpace(GamesProjectId))
                {
                    Console.WriteLine("no games project id. specify 'GamesProjectId' in config.json, or pass --games-project <id>");
                    return;
                }

                var path = Config.LeaderboardTranslationsFilePath;

                Console.WriteLine("receiving leaderboards...");

                var leaderboards = (await GamesService!.LeaderboardConfigurations.ListAllAsync(GamesProjectId))
                    .Where(l => (l.Draft ?? l.Published) is not null)
                    .OrderBy(l => (l.Draft ?? l.Published)!.SortRank ?? int.MaxValue)
                    .ToList();

                if (leaderboards.Count == 0)
                {
                    Console.WriteLine("no leaderboards to export.");
                    return;
                }

                var locales = await ResolveLocales(
                    leaderboards.SelectMany(l => (l.Draft ?? l.Published)!.Name.Locales()),
                    verbose
                );

                var rows = new List<List<string>>();

                foreach (var leaderboard in leaderboards)
                {
                    var name = (leaderboard.Draft ?? leaderboard.Published)!.Name;
                    var title = name.ValueFor(locales[0].Locale);

                    rows.Add([
                        leaderboard.Id + NameSuffix,
                        $"Play Games leaderboard '{title}' > Name. Max {NameLimit} characters.",
                        .. locales.Select(l => name.ValueFor(l.Locale)),
                    ]);
                }

                List<string> headers = [LocaleColumns.KeyColumn, LocaleColumns.CommentsColumn, .. locales.Select(LocaleColumns.ColumnName)];

                await CommandLinesUtils.SaveCsv(path, headers, rows);

                Console.WriteLine();
                Console.WriteLine($"written: {Path.GetFullPath(path)}");
                Console.WriteLine($"{rows.Count} leaderboard(s), {locales.Count} language(s): {string.Join(", ", locales)}");
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
            }
        }

        public override string Name => "locales export leaderboards";

        public override string Description
            => "Exports every Play Games Services leaderboard name into a csv, one row per leaderboard and one column per language.";

        public override void PrintHelp()
        {
            Console.WriteLine("locales export leaderboards [--csv <path>] [--source-locales <code[,code...]>] [--locales-file <path>] [--locales <code[,code...]>] [--all-locales] [--games-project <id>] [-v]");
            Console.WriteLine();
            Console.WriteLine();

            Console.WriteLine("description:");
            CommandLinesUtils.PrintDescription(Description);
            CommandLinesUtils.PrintDescription($"Keys are '<leaderboard_id>{NameSuffix}'. Columns are chosen and ordered exactly as by 'locales export achievements'. From the draft, or the published version when there is no draft.");

            Console.WriteLine();
            Console.WriteLine("options:");

            CommandLinesUtils.PrintOption(
                "--csv <path>",
                "Specifies path to the csv to write. Default is the path from global config json ('LeaderboardTranslationsFilePath'), './leaderboard-translations.csv' next to it."
            );
            CommandLinesUtils.PrintOption("--source-locales <code[,code...]>", "Locales that lead the columns, see 'locales export achievements --help'.");
            CommandLinesUtils.PrintOption("--locales-file <path>", "The json that orders the columns, see 'locales export achievements --help'.");
            CommandLinesUtils.PrintOption("--locales <code[,code...]>", "Exactly these columns, for this run only.");
            CommandLinesUtils.PrintOption("--all-locales", "A column for every locale in the locales json, even empty ones.");
            CommandLinesUtils.PrintOption("--games-project <id>", "Play Games Services project id. Default is the id from global config.json.");
            CommandLinesUtils.PrintOption("-v", "Include additional verbose output");

            CommandLinesUtils.PrintCommonOptions();
        }
    }
}
