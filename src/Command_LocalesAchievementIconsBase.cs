using GamesConfig = Google.Apis.GamesConfiguration.v1configuration;

namespace ANU.APIs.GoogleDeveloperAPI.IAPManaging
{
    public abstract class Command_LocalesAchievementIconsBase : CommandBase
    {
        protected const string ManifestFileName = "icons.csv";

        public override bool NeedsAndroidPublisher => false;
        public override bool NeedsGamesConfiguration => true;

        protected string IconsDir => Config.AchievementIconsDirPath;

        protected string ManifestPath => Path.Combine(IconsDir, ManifestFileName);

        protected bool CheckGamesProject()
        {
            if (!string.IsNullOrWhiteSpace(GamesProjectId))
                return true;

            Console.WriteLine("no games project id. specify 'GamesProjectId' in config.json, or pass --games-project <id>");
            Console.WriteLine("the console shows it next to the game name, as 'Project ID'");
            return false;
        }

        protected async Task<List<GamesConfig.Data.AchievementConfiguration>> ListAchievements()
            => [.. (await GamesService!.AchievementConfigurations.ListAllAsync(GamesProjectId))
                .OrderBy(a => Detail(a)?.SortRank ?? int.MaxValue)
                .ThenBy(a => a.Id, StringComparer.Ordinal)];

        protected static GamesConfig.Data.AchievementConfigurationDetail? Detail(GamesConfig.Data.AchievementConfiguration achievement)
            => achievement.Draft ?? achievement.Published;

        protected string NameOf(GamesConfig.Data.AchievementConfiguration achievement)
        {
            var name = Detail(achievement)?.Name;
            var value = name.ValueFor(Config.DefaultLanguageCode);
            return string.IsNullOrWhiteSpace(value) ? name?.Translations?.FirstOrDefault()?.Value ?? "" : value;
        }

        protected record ManifestRow(string AchievementId, string Name, string File, string IconUrl, string FileSha256);

        protected async Task SaveManifest(List<ManifestRow> rows)
        {
            List<string> headers = ["AchievementId", "Name", "File", "IconUrl", "FileSha256"];

            var table = rows
                .Select(r => new List<string> { r.AchievementId, r.Name, r.File, r.IconUrl, r.FileSha256 })
                .ToList();

            await CommandLinesUtils.SaveCsv(ManifestPath, headers, table);
        }

        protected async Task<List<ManifestRow>> LoadManifest(bool verbose)
        {
            if (!File.Exists(ManifestPath))
                return [];

            var table = await CommandLinesUtils.LoadCsvTable(ManifestPath, ManifestPath, verbose);

            var rows = new List<ManifestRow>();

            foreach (var row in table.Rows)
            {
                row.TryGetValue("AchievementId", out var id);
                row.TryGetValue("Name", out var name);
                row.TryGetValue("File", out var file);
                row.TryGetValue("IconUrl", out var url);
                row.TryGetValue("FileSha256", out var sha);

                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(file))
                    continue;

                rows.Add(new ManifestRow(id, name ?? "", file, url ?? "", (sha ?? "").ToLowerInvariant()));
            }

            return rows;
        }
    }
}
