using System.Globalization;
using GamesConfig = Google.Apis.GamesConfiguration.v1configuration;

namespace ANU.APIs.GoogleDeveloperAPI.IAPManaging
{
    public class Command_CreateGames : CommandBase
    {
        const int MaxPointsPerAchievement = 200;
        const int MaxPointsInAll = 1000;
        const int MaxNameLength = 100;
        const int MaxDescriptionLength = 500;

        static readonly string[] RequiredHeaders = ["slug", "kind", "name"];

        public override bool NeedsAndroidPublisher => false;
        public override bool NeedsGamesConfiguration => true;

        enum Action { Create, Exists, Adopt }

        record Definition(
            Dictionary<string, string> Row,
            int Line,
            string Slug,
            string Kind,
            string Type,
            long Steps,
            int Points,
            string InitialState,
            string ScoreOrder,
            string ScoreFormat,
            int Decimals,
            long? ScoreMin,
            long? ScoreMax,
            string Name,
            string Description
        )
        {
            public string Id
            {
                get => Row.TryGetValue("id", out var id) ? id.Trim() : "";
                set => Row["id"] = value;
            }

            public bool IsAchievement => Kind == GamesItem.Achievement;
        }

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

                var path = Config.GamesDefinitionsFilePath;
                if (!File.Exists(path))
                {
                    Console.WriteLine($"[ERROR] no csv at {Path.GetFullPath(path)}");
                    Console.WriteLine("        write one first (see --help for the columns), or pass --csv <path>");
                    return;
                }

                var table = await CommandLinesUtils.LoadCsvTable(path, path, verbose);
                var definitions = Parse(table, out var errors);

                if (errors.Count > 0)
                {
                    Console.WriteLine($"[ERROR] {errors.Count} problem(s) in {Path.GetFullPath(path)}, nothing was sent:");
                    foreach (var error in errors)
                        Console.WriteLine($"        {error}");
                    return;
                }

                var only = Extensions.ParseIapFilter(Args.TryGetOption("--slug", ""));
                if (only.Count > 0)
                    definitions = definitions.Where(d => only.Contains(d.Slug)).ToList();

                Console.WriteLine($"read {definitions.Count} definition(s) from {Path.GetFullPath(path)}");
                Console.WriteLine("receiving achievements and leaderboards...");

                var language = Config.DefaultLanguageCode;
                var existing = (await GamesItems.ListAchievementsAsync(GamesService!, GamesProjectId, language))
                    .Concat(await GamesItems.ListLeaderboardsAsync(GamesService!, GamesProjectId, language))
                    .ToList();

                var plan = new List<(Definition Definition, Action Action)>();
                var planErrors = new List<string>();

                foreach (var definition in definitions)
                {
                    if (!string.IsNullOrWhiteSpace(definition.Id))
                    {
                        var match = existing.FirstOrDefault(e => e.Id == definition.Id);
                        if (match is null)
                            planErrors.Add($"line {definition.Line} '{definition.Slug}': id {definition.Id} is not in this games project");
                        else if (match.Kind != definition.Kind)
                            planErrors.Add($"line {definition.Line} '{definition.Slug}': id {definition.Id} is a {match.Kind}, the csv says {definition.Kind}");
                        else
                            plan.Add((definition, Action.Exists));
                        continue;
                    }

                    var byName = existing.FirstOrDefault(e => e.Kind == definition.Kind
                        && string.Equals(e.Name.Trim(), definition.Name, StringComparison.OrdinalIgnoreCase));

                    if (byName is not null)
                    {
                        definition.Id = byName.Id;
                        plan.Add((definition, Action.Adopt));
                    }
                    else
                    {
                        plan.Add((definition, Action.Create));
                    }
                }

                var pointsNow = existing.Where(e => e.Kind == GamesItem.Achievement).Sum(e => e.Points ?? 0);
                var pointsNew = plan.Where(p => p.Action == Action.Create && p.Definition.IsAchievement).Sum(p => p.Definition.Points);

                if (pointsNow + pointsNew > MaxPointsInAll)
                    planErrors.Add($"the achievements would hold {pointsNow + pointsNew} points, Play Games allows {MaxPointsInAll} in all ({pointsNow} already used)");

                if (planErrors.Count > 0)
                {
                    Console.WriteLine();
                    Console.WriteLine($"[ERROR] {planErrors.Count} problem(s), nothing was sent:");
                    foreach (var error in planErrors)
                        Console.WriteLine($"        {error}");
                    return;
                }

                PrintPlan(plan, pointsNow, pointsNew);

                var toCreate = plan.Where(p => p.Action == Action.Create).Select(p => p.Definition).ToList();
                var adopted = plan.Any(p => p.Action == Action.Adopt);

                if (dryRun)
                {
                    Console.WriteLine();
                    Console.WriteLine("dry run, nothing was sent and the csv was not changed.");
                    return;
                }

                if (adopted)
                    await Save(path, table);

                if (toCreate.Count == 0)
                {
                    Console.WriteLine();
                    Console.WriteLine("nothing to create.");
                    return;
                }

                Console.WriteLine();

                var created = 0;

                foreach (var definition in toCreate)
                {
                    try
                    {
                        definition.Id = definition.IsAchievement
                            ? await InsertAchievement(definition, language)
                            : await InsertLeaderboard(definition, language);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine();
                        Console.WriteLine($"[ERROR] Google refused '{definition.Slug}': {(ex as Google.GoogleApiException)?.Message ?? ex.ToString()}");
                        Console.WriteLine($"        created before it: {created} of {toCreate.Count}, their ids are in the csv. Nothing after it was sent.");
                        Console.WriteLine("        fix the row and run again: what already exists is recognised by its id and skipped.");
                        await Save(path, table);
                        return;
                    }

                    created++;
                    Console.WriteLine($"   created {definition.Kind,-11} {definition.Id,-22} {definition.Slug}");
                    await Save(path, table);
                }

                Console.WriteLine();
                Console.WriteLine($"created {created} item(s), their ids are written into {Path.GetFullPath(path)}.");
                Console.WriteLine("they are in the draft. Publish the games services configuration in the console to put them in front of players.");
                Console.WriteLine("other languages: 'locales import achievements' and 'locales import leaderboards'.");
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
                Console.WriteLine();
                Console.WriteLine("if this is a 403, enable the 'Google Play Game Services Publishing API' in your Cloud project");
            }
        }

        async Task<string> InsertAchievement(Definition d, string language)
        {
            var body = new GamesConfig.Data.AchievementConfiguration
            {
                AchievementType = d.Type.ToUpperInvariant(),
                InitialState = d.InitialState,
                StepsToUnlock = d.Type == "incremental" ? (int)d.Steps : null,
                Draft = new GamesConfig.Data.AchievementConfigurationDetail
                {
                    Name = Bundle(language, d.Name),
                    Description = Bundle(language, d.Description),
                    PointValue = d.Points,
                },
            };

            var result = await GamesService!.AchievementConfigurations.Insert(body, GamesProjectId).ExecuteAsync();
            return result.Id ?? throw new InvalidOperationException("Google answered without an id");
        }

        async Task<string> InsertLeaderboard(Definition d, string language)
        {
            var body = new GamesConfig.Data.LeaderboardConfiguration
            {
                ScoreOrder = d.ScoreOrder,
                ScoreMin = d.ScoreMin,
                ScoreMax = d.ScoreMax,
                Draft = new GamesConfig.Data.LeaderboardConfigurationDetail
                {
                    Name = Bundle(language, d.Name),
                    ScoreFormat = new GamesConfig.Data.GamesNumberFormatConfiguration
                    {
                        NumberFormatType = d.ScoreFormat,
                        NumDecimalPlaces = d.ScoreFormat == "NUMERIC" ? d.Decimals : null,
                    },
                },
            };

            var result = await GamesService!.LeaderboardConfigurations.Insert(body, GamesProjectId).ExecuteAsync();
            return result.Id ?? throw new InvalidOperationException("Google answered without an id");
        }

        static GamesConfig.Data.LocalizedStringBundle Bundle(string locale, string value)
            => new() { Translations = [new GamesConfig.Data.LocalizedString { Locale = locale, Value = value }] };

        static void PrintPlan(List<(Definition Definition, Action Action)> plan, int pointsNow, int pointsNew)
        {
            Console.WriteLine();
            foreach (var (d, action) in plan)
            {
                var label = action switch
                {
                    Action.Create => "create",
                    Action.Adopt => "adopt ",
                    _ => "exists",
                };

                var settings = d.IsAchievement
                    ? $"{d.Type,-11} steps {d.Steps,-4} {d.Points,3} pt  {d.InitialState}"
                    : $"{d.ScoreOrder} {d.ScoreFormat} decimals {d.Decimals} min {d.ScoreMin?.ToString() ?? "-"} max {d.ScoreMax?.ToString() ?? "-"}";

                Console.WriteLine($"   {label} {d.Kind,-11} {d.Slug,-18} {(string.IsNullOrEmpty(d.Id) ? "" : d.Id),-22} {settings}");
                Console.WriteLine($"          \"{d.Name}\"{(d.IsAchievement ? $": {d.Description}" : "")}");
            }

            Console.WriteLine();
            Console.WriteLine($"{plan.Count(p => p.Action == Action.Create)} to create, {plan.Count(p => p.Action == Action.Adopt)} found by name (id written into the csv), {plan.Count(p => p.Action == Action.Exists)} already created.");
            Console.WriteLine($"achievement points: {pointsNow} in the project now + {pointsNew} new = {pointsNow + pointsNew} of {MaxPointsInAll}.");
        }

        static List<Definition> Parse(CommandLinesUtils.CsvTable table, out List<string> errors)
        {
            errors = [];
            var result = new List<Definition>();

            foreach (var header in RequiredHeaders)
            {
                if (!table.Headers.Contains(header, StringComparer.OrdinalIgnoreCase))
                    errors.Add($"no '{header}' column");
            }

            if (errors.Count > 0)
                return result;

            if (!table.Headers.Contains("id", StringComparer.OrdinalIgnoreCase))
                table.Headers.Add("id");

            for (int i = 0; i < table.Rows.Count; i++)
            {
                var row = table.Rows[i];
                var line = i + 2;
                string Cell(string name) => row.TryGetValue(name, out var v) ? v.Trim() : "";

                var slug = Cell("slug");
                var kind = Cell("kind").ToLowerInvariant();
                var name = Cell("name");
                var description = Cell("description");
                var where = $"line {line} '{slug}'";

                if (string.IsNullOrEmpty(slug))
                    errors.Add($"line {line}: empty slug");
                if (string.IsNullOrEmpty(name))
                    errors.Add($"{where}: empty name");
                if (name.Length > MaxNameLength)
                    errors.Add($"{where}: name is {name.Length} characters, at most {MaxNameLength}");

                if (kind == GamesItem.Achievement)
                {
                    var type = Cell("type").ToLowerInvariant();
                    if (type is not ("standard" or "incremental"))
                        errors.Add($"{where}: type must be 'standard' or 'incremental', not '{type}'");

                    long steps = 1;
                    if (type == "incremental" && (!long.TryParse(Cell("steps"), out steps) || steps < 2 || steps > 10000))
                        errors.Add($"{where}: an incremental achievement needs steps between 2 and 10000, not '{Cell("steps")}'");
                    if (type == "standard" && Cell("steps") is { Length: > 0 } s && s != "1")
                        errors.Add($"{where}: a standard achievement has no steps, '{s}' given");

                    if (!int.TryParse(Cell("points"), out var points) || points < 0 || points > MaxPointsPerAchievement || points % 5 != 0)
                        errors.Add($"{where}: points must be a multiple of 5 between 0 and {MaxPointsPerAchievement}, not '{Cell("points")}'");

                    var state = Cell("initial_state").ToUpperInvariant();
                    if (state == "")
                        state = "REVEALED";
                    if (state is not ("REVEALED" or "HIDDEN"))
                        errors.Add($"{where}: initial_state must be REVEALED or HIDDEN, not '{state}'");

                    if (string.IsNullOrEmpty(description))
                        errors.Add($"{where}: an achievement needs a description");
                    if (description.Length > MaxDescriptionLength)
                        errors.Add($"{where}: description is {description.Length} characters, at most {MaxDescriptionLength}");

                    result.Add(new Definition(row, line, slug, kind, type, steps, points, state, "", "", 0, null, null, name, description));
                }
                else if (kind == GamesItem.Leaderboard)
                {
                    var order = Cell("score_order").ToUpperInvariant();
                    if (order == "")
                        order = "LARGER_IS_BETTER";
                    if (order is not ("LARGER_IS_BETTER" or "SMALLER_IS_BETTER"))
                        errors.Add($"{where}: score_order must be LARGER_IS_BETTER or SMALLER_IS_BETTER, not '{order}'");

                    var format = Cell("score_format").ToUpperInvariant();
                    if (format == "")
                        format = "NUMERIC";
                    if (format is not ("NUMERIC" or "TIME_DURATION" or "CURRENCY"))
                        errors.Add($"{where}: score_format must be NUMERIC, TIME_DURATION or CURRENCY, not '{format}'");

                    var decimals = 0;
                    if (Cell("decimals") is { Length: > 0 } dc && (!int.TryParse(dc, out decimals) || decimals < 0 || decimals > 9))
                        errors.Add($"{where}: decimals must be 0..9, not '{dc}'");

                    long? min = null, max = null;
                    if (Cell("score_min") is { Length: > 0 } mn)
                    {
                        if (long.TryParse(mn, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) min = v;
                        else errors.Add($"{where}: score_min '{mn}' is not a whole number");
                    }
                    if (Cell("score_max") is { Length: > 0 } mx)
                    {
                        if (long.TryParse(mx, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) max = v;
                        else errors.Add($"{where}: score_max '{mx}' is not a whole number");
                    }
                    if (min is not null && max is not null && min > max)
                        errors.Add($"{where}: score_min is above score_max");

                    result.Add(new Definition(row, line, slug, kind, "", 0, 0, "", order, format, decimals, min, max, name, description));
                }
                else
                {
                    errors.Add($"{where}: kind must be '{GamesItem.Achievement}' or '{GamesItem.Leaderboard}', not '{kind}'");
                }
            }

            foreach (var group in result.GroupBy(d => d.Slug, StringComparer.Ordinal).Where(g => g.Count() > 1))
                errors.Add($"slug '{group.Key}' is used {group.Count()} times");

            foreach (var group in result.GroupBy(d => (d.Kind, d.Name.ToLowerInvariant())).Where(g => g.Count() > 1))
                errors.Add($"{group.Key.Kind} name '{group.First().Name}' is used by {string.Join(" and ", group.Select(d => d.Slug))}: names must be unique");

            return result;
        }

        static Task Save(string path, CommandLinesUtils.CsvTable table)
            => CommandLinesUtils.SaveCsv(
                path,
                table.Headers,
                [.. table.Rows.Select(r => table.Headers.Select(h => r.TryGetValue(h, out var v) ? v : "").ToList())]
            );

        public override string Name => "create-games";

        public override string Description
            => "Creates Play Games Services achievements and leaderboards from a csv, in the draft, and writes the ids Google gives them back into the csv.";

        public override void PrintHelp()
        {
            Console.WriteLine("create-games [--csv <path>] [--slug <slug[,slug...]>] [--games-project <id>] [--language <code>] [-n|--dry-run] [-v]");
            Console.WriteLine();
            Console.WriteLine();

            Console.WriteLine("description:");
            CommandLinesUtils.PrintDescription(Description);
            CommandLinesUtils.PrintDescription("Columns: slug (your own key, never sent), kind (achievement | leaderboard), name, description, id (filled in by this command), and");
            CommandLinesUtils.PrintDescription("   for an achievement: type (standard | incremental), steps (incremental only, 2..10000), points (multiple of 5, 0..200, at most 1000 in all), initial_state (REVEALED | HIDDEN, default REVEALED);");
            CommandLinesUtils.PrintDescription("   for a leaderboard: score_order (LARGER_IS_BETTER | SMALLER_IS_BETTER, default LARGER_IS_BETTER), score_format (NUMERIC | TIME_DURATION | CURRENCY, default NUMERIC), decimals (NUMERIC only, default 0), score_min, score_max (optional).");
            CommandLinesUtils.PrintDescription("Name and description are written in the default language only. Other languages go through 'locales import achievements' / 'locales import leaderboards' with the new ids.");
            CommandLinesUtils.PrintDescription("The whole csv is checked before anything is sent. A row with an id is taken as created and skipped; a row without one whose name an existing item of that kind already has adopts that item's id instead of creating a twin. So a run that stopped half way is simply run again.");
            CommandLinesUtils.PrintDescription("Created one by one; the csv is saved after every item, so the ids of what exists are never lost. Nothing is ever updated or deleted, and nothing is published: publish the games services configuration in the console.");
            CommandLinesUtils.PrintDescription("No icons: Play shows its default icon until one is uploaded ('locales import achievement-icons' or the console).");

            Console.WriteLine();
            Console.WriteLine("options:");

            CommandLinesUtils.PrintOption(
                "--csv <path>",
                "Specifies path to the definitions csv. Default is the path from global config json ('GamesDefinitionsFilePath'), './games-definitions.csv' next to it."
            );
            CommandLinesUtils.PrintOption(
                "--slug <slug[,slug...]>",
                "Only these rows."
            );
            CommandLinesUtils.PrintOption(
                "--games-project <id>",
                "Play Games Services project id. Default is the id from global config.json."
            );
            CommandLinesUtils.PrintOption(
                "--language <code>",
                "Language of the name and description. Default is 'DefaultLanguageCode' from global config.json."
            );
            CommandLinesUtils.PrintOption(
                "-n|--dry-run",
                "Check the csv against the games project and print the plan, send nothing and leave the csv alone."
            );
            CommandLinesUtils.PrintOption(
                "-v",
                "Include additional verbose output"
            );

            CommandLinesUtils.PrintCommonOptions();
        }
    }
}
