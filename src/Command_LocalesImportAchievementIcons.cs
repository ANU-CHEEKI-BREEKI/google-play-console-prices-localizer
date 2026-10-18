using System.Net.Http.Headers;
using Newtonsoft.Json.Linq;
using static ANU.APIs.GoogleDeveloperAPI.IAPManaging.ImageFiles;

namespace ANU.APIs.GoogleDeveloperAPI.IAPManaging
{
    public class Command_LocalesImportAchievementIcons : Command_LocalesAchievementIconsBase
    {
        const int RequiredSize = 512;
        const int MaxBytes = 1_000_000;
        const int MaxParallel = 4;
        const int MaxAttempts = 5;

        static readonly string[] IconExtensions = [".png", ".jpg", ".jpeg"];

        class LocalIcon
        {
            public required string AchievementId { get; init; }
            public required string Path { get; init; }
            public required byte[] Bytes { get; init; }
            public required string Sha256 { get; init; }
            public string Name { get; set; } = "";
            public string ContentType => IsJpeg(Bytes) ? "image/jpeg" : "image/png";
        }

        class UploadRefusedException(System.Net.HttpStatusCode status, string body)
            : Exception($"{(int)status} {status}: {body.Trim()}")
        {
            public System.Net.HttpStatusCode Status { get; } = status;
        }

        public override async Task ExecuteAsync()
        {
            try
            {
                var verbose = Args.HasFlag("-v");
                var dryRun = Args.HasFlag("-n") || Args.HasFlag("--dry-run");

                if (!CheckGamesProject())
                    return;

                if (!Directory.Exists(IconsDir))
                {
                    Console.WriteLine($"[ERROR] no directory at {Path.GetFullPath(IconsDir ?? "")}");
                    Console.WriteLine("        run 'locales export achievement-icons' first, or pass --icons-dir <path>");
                    return;
                }

                var icons = await CollectIcons();
                if (icons is null)
                    return;

                if (icons.Count == 0)
                {
                    Console.WriteLine($"no icons found in {Path.GetFullPath(IconsDir)}.");
                    Console.WriteLine("expected '<achievement_id>.png', e.g. 'CgkIAAAAAAAAAAAAAA.png'.");
                    return;
                }

                Console.WriteLine($"{icons.Count} local icon(s), checking: png or jpeg, exactly {RequiredSize}x{RequiredSize}, at most 1 MB, no two alike...");

                if (!Validate(icons))
                {
                    Console.WriteLine();
                    Console.WriteLine("nothing was sent. Fix the files above and run again.");
                    return;
                }

                Console.WriteLine("receiving achievements...");

                var achievements = (await ListAchievements()).ToDictionary(a => a.Id!, StringComparer.Ordinal);

                var unknown = icons.Where(i => !achievements.ContainsKey(i.AchievementId)).ToList();
                foreach (var icon in unknown)
                    Console.WriteLine($"Warning: no achievement '{icon.AchievementId}' in the games project, {System.IO.Path.GetFileName(icon.Path)} skipped.");

                var known = icons.Except(unknown).ToList();
                foreach (var icon in known)
                    icon.Name = NameOf(achievements[icon.AchievementId]);

                var manifest = await LoadManifest(verbose);
                var exported = manifest.ToDictionary(m => m.AchievementId, StringComparer.Ordinal);

                var changed = known
                    .Where(i => !exported.TryGetValue(i.AchievementId, out var row) || row.FileSha256 != i.Sha256)
                    .ToList();

                Console.WriteLine();
                Console.WriteLine($"{changed.Count} icon(s) to upload, {known.Count - changed.Count} still what the export wrote, {unknown.Count} unknown.");

                if (manifest.Count == 0)
                    Console.WriteLine($"no '{ManifestFileName}' in the folder, so every icon counts as changed. 'locales export achievement-icons' writes one.");

                var missing = achievements.Keys.Where(id => !icons.Any(i => i.AchievementId == id)).ToList();
                if (missing.Count > 0)
                    Console.WriteLine($"{missing.Count} achievement(s) have no local file and keep their icon.");

                if (changed.Count == 0)
                {
                    Console.WriteLine("nothing to send.");
                    return;
                }

                PrintPlan(changed);

                if (dryRun)
                {
                    Console.WriteLine();
                    Console.WriteLine("dry run, nothing was sent.");
                    return;
                }

                Console.WriteLine();

                var uploaded = await UploadAll(changed, exported, verbose);

                await SaveManifest([.. exported.Values]);

                Console.WriteLine();
                Console.WriteLine($"uploaded {uploaded} of {changed.Count} icon(s) into the draft.");

                if (uploaded > 0)
                    Console.WriteLine("Publish the games services configuration in the console to put them in front of players.");

                if (uploaded < changed.Count)
                    Console.WriteLine($"the uploaded ones are recorded in '{ManifestFileName}' now, so running again sends only the rest.");
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
                Console.WriteLine();
                Console.WriteLine("if this is a 403, enable the 'Google Play Game Services Publishing API' in your Cloud project");
            }
        }

        async Task<List<LocalIcon>?> CollectIcons()
        {
            var files = Directory.EnumerateFiles(IconsDir)
                .Where(f => IconExtensions.Contains(System.IO.Path.GetExtension(f).ToLowerInvariant()))
                .OrderBy(f => f, StringComparer.Ordinal)
                .ToList();

            var twice = files
                .GroupBy(f => System.IO.Path.GetFileNameWithoutExtension(f), StringComparer.Ordinal)
                .Where(g => g.Count() > 1)
                .ToList();

            foreach (var group in twice)
                Console.WriteLine($"[ERROR] {string.Join(" and ", group.Select(System.IO.Path.GetFileName))} are two icons for one achievement. Keep one.");

            if (twice.Count > 0)
                return null;

            var icons = new List<LocalIcon>();

            foreach (var file in files)
            {
                var bytes = await File.ReadAllBytesAsync(file);
                icons.Add(new LocalIcon
                {
                    AchievementId = System.IO.Path.GetFileNameWithoutExtension(file),
                    Path = file,
                    Bytes = bytes,
                    Sha256 = Sha256Of(bytes),
                });
            }

            return icons;
        }

        static bool Validate(List<LocalIcon> icons)
        {
            var valid = true;

            foreach (var icon in icons)
            {
                var file = System.IO.Path.GetFileName(icon.Path);
                var extension = System.IO.Path.GetExtension(icon.Path).ToLowerInvariant();

                if (!IsPng(icon.Bytes) && !IsJpeg(icon.Bytes))
                {
                    Console.WriteLine($"[ERROR] {file} is neither a png nor a jpeg.");
                    valid = false;
                    continue;
                }

                if (IsPng(icon.Bytes) != (extension == ".png"))
                {
                    Console.WriteLine($"[ERROR] {file} is a {(IsPng(icon.Bytes) ? "png" : "jpeg")} with the wrong extension.");
                    valid = false;
                }

                if (SizeOf(icon.Bytes) is not { } size)
                {
                    Console.WriteLine($"[ERROR] {file}: could not read its dimensions.");
                    valid = false;
                }
                else if (size.Width != RequiredSize || size.Height != RequiredSize)
                {
                    Console.WriteLine($"[ERROR] {file} is {size.Width}x{size.Height}, Google wants exactly {RequiredSize}x{RequiredSize}.");
                    valid = false;
                }

                if (icon.Bytes.Length > MaxBytes)
                {
                    Console.WriteLine($"[ERROR] {file} is {icon.Bytes.Length / 1000} KB, Google takes at most {MaxBytes / 1000} KB.");
                    valid = false;
                }
            }

            foreach (var group in icons.GroupBy(i => i.Sha256).Where(g => g.Count() > 1))
            {
                Console.WriteLine($"[ERROR] identical icons: {string.Join(", ", group.Select(i => System.IO.Path.GetFileName(i.Path)))}. Every achievement needs its own.");
                valid = false;
            }

            return valid;
        }

        static void PrintPlan(List<LocalIcon> changed)
        {
            Console.WriteLine();
            Console.WriteLine("plan:");

            foreach (var icon in changed)
                Console.WriteLine($"        {icon.AchievementId}  {icon.Bytes.Length / 1000,4} KB  \"{icon.Name}\"");
        }

        async Task<int> UploadAll(List<LocalIcon> changed, Dictionary<string, ManifestRow> exported, bool verbose)
        {
            var canary = changed[0];

            try
            {
                Record(exported, canary, await UploadWithRetry(canary));
                Console.WriteLine($"   -> {canary.AchievementId}  \"{canary.Name}\"");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERROR] Google refused the first icon, \"{canary.Name}\", so nothing else was sent:");
                Console.WriteLine($"        {ex.Message}");

                if (ex is UploadRefusedException { Status: System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone or System.Net.HttpStatusCode.MethodNotAllowed or System.Net.HttpStatusCode.ServiceUnavailable })
                {
                    Console.WriteLine();
                    Console.WriteLine($"Google has marked the image upload of the Publishing API deprecated, and it answered the same way all {MaxAttempts} times; it may be gone.");
                    Console.WriteLine("Upload the icons from the plan above by hand: Play Games Services > Setup and management > Achievements > the achievement > Icon.");
                }

                return 0;
            }

            var uploaded = 1;
            using var throttle = new SemaphoreSlim(MaxParallel);
            var gate = new object();

            var tasks = changed.Skip(1).Select(async icon =>
            {
                await throttle.WaitAsync();
                try
                {
                    var url = await UploadWithRetry(icon);

                    lock (gate)
                        Record(exported, icon, url);

                    Interlocked.Increment(ref uploaded);
                    Console.WriteLine($"   -> {icon.AchievementId}  \"{icon.Name}\"");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Warning: {icon.AchievementId} \"{icon.Name}\" was not uploaded: {ex.Message}");
                }
                finally
                {
                    throttle.Release();
                }
            });

            await Task.WhenAll(tasks);

            return uploaded;
        }

        static void Record(Dictionary<string, ManifestRow> exported, LocalIcon icon, string url)
            => exported[icon.AchievementId] = new ManifestRow(icon.AchievementId, icon.Name, System.IO.Path.GetFileName(icon.Path), url, icon.Sha256);

        async Task<string> UploadWithRetry(LocalIcon icon)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return await Upload(icon);
                }
                catch (UploadRefusedException ex) when (IsTransient(ex.Status) && attempt < MaxAttempts)
                {
                    Console.WriteLine($"  [Attempt {attempt}/{MaxAttempts}] {icon.AchievementId} failed: {ex.Message}");
                    Console.WriteLine("  Waiting 5 seconds before retrying...");
                    await Task.Delay(TimeSpan.FromSeconds(5));
                }
            }
        }

        static bool IsTransient(System.Net.HttpStatusCode status)
            => status == System.Net.HttpStatusCode.TooManyRequests || (int)status >= 500;

        async Task<string> Upload(LocalIcon icon)
        {
            // imageConfigurations.upload is deprecated and no longer in the generated library, so the
            // documented endpoint is called directly through the authorized client; if Google has
            // switched it off, the canary in UploadAll stops the run after one refusal
            var url = $"https://www.googleapis.com/upload/games/v1configuration/images/{Uri.EscapeDataString(icon.AchievementId)}/imageType/ACHIEVEMENT_ICON?uploadType=media";

            using var content = new ByteArrayContent(icon.Bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue(icon.ContentType);

            using var response = await GamesService!.HttpClient.PostAsync(url, content);
            var body = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                throw new UploadRefusedException(response.StatusCode, body.Length > 500 ? body[..500] : body);

            try
            {
                return JObject.Parse(body)["url"]?.ToString() ?? "";
            }
            catch (Newtonsoft.Json.JsonException)
            {
                return "";
            }
        }

        public override string Name => "locales import achievement-icons";

        public override string Description
            => "Uploads the redrawn achievement icons into the Play Games Services draft, one '<achievement_id>.png' per achievement, skipping every file that is still what the export wrote.";

        public override void PrintHelp()
        {
            Console.WriteLine("locales import achievement-icons [--icons-dir <path>] [--games-project <id>] [-n|--dry-run] [-v]");
            Console.WriteLine();
            Console.WriteLine();

            Console.WriteLine("description:");
            CommandLinesUtils.PrintDescription(Description);
            CommandLinesUtils.PrintDescription($"Reads the folder 'locales export achievement-icons' writes: '<achievement_id>.png' or '.jpg'. A file still byte for byte what the export wrote (the '{ManifestFileName}' knows) is skipped, an achievement with no file keeps its icon, a file for an id the games project does not have is skipped with a warning.");
            CommandLinesUtils.PrintDescription($"Checked before anything is sent, and the whole run refused on any failure: png or jpeg with the matching extension, exactly {RequiredSize}x{RequiredSize}, at most 1 MB, one file per achievement and no two identical icons.");
            CommandLinesUtils.PrintDescription("Written to the draft. Publish the games services configuration in the console to put the icons in front of players. Google greys the icon out on its own for a revealed but locked achievement.");
            CommandLinesUtils.PrintDescription("Google marks the image upload of the Publishing API deprecated. The first icon goes alone; if Google refuses it, nothing else is sent and the plan doubles as the list to upload by hand in the console.");

            Console.WriteLine();
            Console.WriteLine("options:");

            CommandLinesUtils.PrintOption(
                "--icons-dir <path>",
                "Specifies the directory to read the icons from. If not specified, used path from global config json ('AchievementIconsDirPath'), which defaults to './achievement-icons' next to it."
            );
            CommandLinesUtils.PrintOption(
                "--games-project <id>",
                "Play Games Services project id, shown in the console next to the game name as 'Project ID'. Default is the id from global config.json."
            );
            CommandLinesUtils.PrintOption(
                "-n|--dry-run",
                "Check the files and show which icons would be uploaded. Reads the achievement list, sends nothing."
            );
            CommandLinesUtils.PrintOption(
                "-v",
                "Include additional verbose output"
            );

            CommandLinesUtils.PrintCommonOptions();
        }
    }
}
