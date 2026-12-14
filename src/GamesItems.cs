using GamesConfig = Google.Apis.GamesConfiguration.v1configuration;

namespace ANU.APIs.GoogleDeveloperAPI.IAPManaging
{
    public record GamesItem(
        string Kind,
        string Id,
        string State,
        string Type,
        long? Steps,
        int? Points,
        string InitialState,
        string ScoreOrder,
        string ScoreFormat,
        int? Decimals,
        long? ScoreMin,
        long? ScoreMax,
        string Name,
        string Description,
        int? SortRank
    )
    {
        public const string Achievement = "achievement";
        public const string Leaderboard = "leaderboard";
    }

    public static class GamesItems
    {
        public static string StateOf(object? draft, object? published)
            => (draft, published) switch
            {
                (not null, not null) => "published+draft",
                (null, not null) => "published",
                (not null, null) => "draft only",
                _ => "empty",
            };

        public static async Task<List<GamesItem>> ListAchievementsAsync(GamesConfig.GamesConfigurationService service, string project, string language)
        {
            var result = new List<GamesItem>();

            foreach (var a in await service.AchievementConfigurations.ListAllAsync(project))
            {
                var detail = a.Draft ?? a.Published;
                result.Add(new GamesItem(
                    GamesItem.Achievement,
                    a.Id ?? "",
                    StateOf(a.Draft, a.Published),
                    (a.AchievementType ?? "").ToLowerInvariant(),
                    a.StepsToUnlock,
                    detail?.PointValue,
                    a.InitialState ?? "",
                    "",
                    "",
                    null,
                    null,
                    null,
                    detail?.Name.ValueFor(language) ?? "",
                    detail?.Description.ValueFor(language) ?? "",
                    detail?.SortRank
                ));
            }

            return result;
        }

        public static async Task<List<GamesItem>> ListLeaderboardsAsync(GamesConfig.GamesConfigurationService service, string project, string language)
        {
            var result = new List<GamesItem>();

            foreach (var l in await service.LeaderboardConfigurations.ListAllAsync(project))
            {
                var detail = l.Draft ?? l.Published;
                result.Add(new GamesItem(
                    GamesItem.Leaderboard,
                    l.Id ?? "",
                    StateOf(l.Draft, l.Published),
                    "",
                    null,
                    null,
                    "",
                    l.ScoreOrder ?? "",
                    detail?.ScoreFormat?.NumberFormatType ?? "",
                    detail?.ScoreFormat?.NumDecimalPlaces,
                    l.ScoreMin,
                    l.ScoreMax,
                    detail?.Name.ValueFor(language) ?? "",
                    "",
                    detail?.SortRank
                ));
            }

            return result;
        }
    }
}
