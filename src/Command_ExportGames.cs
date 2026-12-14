using System.Globalization;

namespace ANU.APIs.GoogleDeveloperAPI.IAPManaging
{
    public class Command_ExportGames : CommandBase
    {
        public static readonly List<string> Headers =
        [
            "kind", "id", "state", "type", "steps", "points", "initial_state",
            "score_order", "score_format", "decimals", "score_min", "score_max",
            "name", "description",
        ];

        public override bool NeedsAndroidPublisher => false;
        public override bool NeedsGamesConfiguration => true;

        public override async Task ExecuteAsync()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(GamesProjectId))
                {
                    Console.WriteLine("no games project id. specify 'GamesProjectId' in config.json, or pass --games-project <id>");
                    return;
                }

                var path = Config.GamesConfigFilePath;
                var language = Config.DefaultLanguageCode;

                Console.WriteLine("receiving achievements and leaderboards...");

                var achievements = (await GamesItems.ListAchievementsAsync(GamesService!, GamesProjectId, language))
                    .OrderBy(a => a.SortRank ?? int.MaxValue)
                    .ToList();
                var leaderboards = (await GamesItems.ListLeaderboardsAsync(GamesService!, GamesProjectId, language))
                    .OrderBy(l => l.SortRank ?? int.MaxValue)
                    .ToList();

                var rows = achievements.Concat(leaderboards).Select(Row).ToList();
                await CommandLinesUtils.SaveCsv(path, Headers, rows);

                Console.WriteLine();
                Console.WriteLine($"{achievements.Count} achievement(s), {achievements.Sum(a => a.Points ?? 0)} point(s) in all:");
                foreach (var a in achievements)
                    Console.WriteLine($"        {a.Id,-22} {a.State,-16} {a.Type,-12} steps {a.Steps?.ToString() ?? "-",-4} {a.Points,4} pt  {a.InitialState,-9} {a.Name}");

                Console.WriteLine();
                Console.WriteLine($"{leaderboards.Count} leaderboard(s):");
                foreach (var l in leaderboards)
                    Console.WriteLine($"        {l.Id,-22} {l.State,-16} {l.ScoreOrder,-18} {l.ScoreFormat,-13} decimals {l.Decimals?.ToString() ?? "-"}  min {l.ScoreMin?.ToString() ?? "-"}  max {l.ScoreMax?.ToString() ?? "-"}  {l.Name}");

                Console.WriteLine();
                Console.WriteLine($"written: {Path.GetFullPath(path)}");
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
                Console.WriteLine();
                Console.WriteLine("if this is a 403, enable the 'Google Play Game Services Publishing API' in your Cloud project");
            }
        }

        static List<string> Row(GamesItem item)
            =>
            [
                item.Kind, item.Id, item.State, item.Type, Str(item.Steps), Str(item.Points), item.InitialState,
                item.ScoreOrder, item.ScoreFormat, Str(item.Decimals), Str(item.ScoreMin), Str(item.ScoreMax),
                item.Name, item.Description,
            ];

        static string Str(long? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";

        public override string Name => "export-games";

        public override string Description
            => "Exports every Play Games Services achievement and leaderboard with its id and settings into a csv: the id table the game code needs.";

        public override void PrintHelp()
        {
            Console.WriteLine("export-games [--csv <path>] [--games-project <id>] [--language <code>]");
            Console.WriteLine();
            Console.WriteLine();

            Console.WriteLine("description:");
            CommandLinesUtils.PrintDescription(Description);
            CommandLinesUtils.PrintDescription($"Columns: {string.Join(", ", Headers)}. Name and description are in the default language, from the draft, or the published version when there is no draft.");
            CommandLinesUtils.PrintDescription("'state' says whether the item is published, published with unpublished draft changes, or only in the draft. Read only.");

            Console.WriteLine();
            Console.WriteLine("options:");

            CommandLinesUtils.PrintOption(
                "--csv <path>",
                "Specifies path to the csv to write. Default is the path from global config json ('GamesConfigFilePath'), './games-config.csv' next to it."
            );
            CommandLinesUtils.PrintOption(
                "--games-project <id>",
                "Play Games Services project id. Default is the id from global config.json."
            );
            CommandLinesUtils.PrintOption(
                "--language <code>",
                "Language of the name and description columns. Default is 'DefaultLanguageCode' from global config.json."
            );

            CommandLinesUtils.PrintCommonOptions();
        }
    }
}
