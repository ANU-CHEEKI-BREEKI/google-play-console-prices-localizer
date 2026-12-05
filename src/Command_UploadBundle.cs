using Google.Apis.AndroidPublisher.v3.Data;
using Google.Apis.Upload;

namespace ANU.APIs.GoogleDeveloperAPI.IAPManaging
{
    public class Command_UploadBundle : Command_LocalesEditBase
    {
        const int ChunkSize = 32 * 1024 * 1024;
        const int ResumeAttempts = 10;

        string TrackName => Args.TryGetOption("--track", "internal");
        bool Rollout => Args.HasFlag("--rollout");

        public override async Task ExecuteAsync()
        {
            try
            {
                var verbose = Args.HasFlag("-v");
                var dryRun = Args.HasFlag("-n") || Args.HasFlag("--dry-run");

                if (string.IsNullOrWhiteSpace(Package))
                {
                    Console.WriteLine("no package name. specify it in config.json or with --package");
                    return;
                }

                var path = Args.Length > 1 && !Args[1].StartsWith('-') ? Args[1] : "";
                if (!File.Exists(path))
                {
                    Console.WriteLine($"[ERROR] no bundle at '{path}'. usage: upload-bundle <path.aab>");
                    return;
                }

                // Google answers the last chunk only after it has processed the whole bundle,
                // which takes minutes for a big one. Must be set before the first request.
                Service!.HttpClient.Timeout = TimeSpan.FromMinutes(60);

                var size = new FileInfo(path).Length;
                Console.WriteLine($"bundle: {Path.GetFullPath(path)} ({Mb(size)} MB)");
                Console.WriteLine($"reading the '{TrackName}' track...");

                AppEdit? edit = null;
                var committed = false;
                try
                {
                    edit = await Service.Edits.Insert(null, Package).ExecuteAsync();

                    var track = await FindTrack(edit.Id);
                    if (track is null)
                        return;

                    track.Releases ??= [];
                    var release = track.Releases.FirstOrDefault(r => string.Equals(r.Status, "draft", StringComparison.OrdinalIgnoreCase));

                    Console.WriteLine(release is null
                        ? "no draft release in the track, a new one will be created."
                        : $"draft release: {Describe(release)}");

                    if (dryRun)
                    {
                        Console.WriteLine();
                        Console.WriteLine("dry run, nothing was uploaded.");
                        return;
                    }

                    var versionCode = await Upload(edit.Id, path, size);
                    if (versionCode is null)
                        return;

                    Console.WriteLine($"uploaded, version code {versionCode}.");

                    if (release is null)
                    {
                        release = new TrackRelease();
                        track.Releases.Add(release);
                    }
                    else if (release.VersionCodes is { Count: > 0 } replaced)
                    {
                        Console.WriteLine($"the draft carried version code(s) {string.Join(", ", replaced)}, the new bundle replaces them.");
                    }

                    release.VersionCodes = [versionCode];
                    release.Status = Rollout ? "completed" : "draft";

                    Console.WriteLine($"   -> putting {versionCode} into the '{TrackName}' track as '{release.Status}' and committing the edit...");

                    await Service.Edits.Tracks.Update(track, Package, edit.Id, track.TrackValue ?? TrackName).ExecuteAsync();

                    await CommitEdit(edit.Id);
                    committed = true;

                    Console.WriteLine();
                    Console.WriteLine(Rollout
                        ? $"version code {versionCode} is released to the '{TrackName}' track."
                        : $"version code {versionCode} sits in the '{TrackName}' draft release. Roll it out in the Play Console, or re-run with --rollout.");
                    PrintCommitted();
                }
                catch (Google.GoogleApiException ex)
                {
                    Console.WriteLine();
                    Console.WriteLine("[ERROR] Google rejected the edit, nothing was published:");
                    Console.WriteLine($"        {ex.Message.Trim()}");

                    PrintCommitHint(ex);
                }
                finally
                {
                    if (!committed)
                        await DiscardEdit(edit, verbose);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
            }
        }

        async Task<long?> Upload(string editId, string path, long size)
        {
            await using var stream = File.OpenRead(path);

            var upload = Service!.Edits.Bundles.Upload(Package, editId, stream, "application/octet-stream");
            upload.ChunkSize = ChunkSize;
            upload.AckBundleInstallationWarning = true;

            Bundle? bundle = null;
            upload.ResponseReceived += b => bundle = b;

            var started = DateTime.UtcNow;
            upload.ProgressChanged += progress =>
            {
                if (progress.Status != UploadStatus.Uploading)
                    return;

                var seconds = Math.Max(1, (DateTime.UtcNow - started).TotalSeconds);
                Console.WriteLine($"   {Mb(progress.BytesSent)} / {Mb(size)} MB, {progress.BytesSent / seconds / 1024 / 1024:0.0} MB/s");
            };

            Console.WriteLine("uploading...");
            var result = await upload.UploadAsync();

            for (var attempt = 1; result.Status == UploadStatus.Failed && attempt <= ResumeAttempts; attempt++)
            {
                Console.WriteLine($"   interrupted ({result.Exception?.Message.Trim()}), resuming, attempt {attempt} of {ResumeAttempts}...");
                await Task.Delay(TimeSpan.FromSeconds(5 * attempt));
                result = await upload.ResumeAsync();
            }

            if (result.Status != UploadStatus.Completed || bundle?.VersionCode is null)
            {
                Console.WriteLine();
                Console.WriteLine($"[ERROR] the upload did not finish: {result.Exception?.Message.Trim() ?? result.Status.ToString()}");
                return null;
            }

            Console.WriteLine($"   {Mb(size)} MB sent in {(DateTime.UtcNow - started).TotalMinutes:0.0} min.");
            return bundle.VersionCode;
        }

        async Task<Track?> FindTrack(string editId)
        {
            var tracks = (await Service!.Edits.Tracks.List(Package, editId).ExecuteAsync()).Tracks ?? [];

            var track = tracks.FirstOrDefault(t => string.Equals(t.TrackValue, TrackName, StringComparison.OrdinalIgnoreCase));
            if (track is not null)
                return track;

            Console.WriteLine($"no track '{TrackName}' in this app.");
            Console.WriteLine($"tracks that exist: {string.Join(", ", tracks.Select(t => t.TrackValue))}");
            return null;
        }

        static string Describe(TrackRelease release)
        {
            var codes = release.VersionCodes is { Count: > 0 } list
                ? string.Join(", ", list)
                : "no bundle yet";

            return $"'{release.Name}' version code(s): {codes}, notes in {(release.ReleaseNotes ?? []).Count} language(s)";
        }

        static string Mb(long bytes) => (bytes / 1024.0 / 1024.0).ToString("0");

        public override string Name => "upload-bundle";

        public override string Description
            => "Uploads an .aab and puts it into the draft release of a track (internal by default). Resumes the upload after a dropped connection.";

        public override void PrintHelp()
        {
            Console.WriteLine("upload-bundle <path.aab> [--track <name>] [--rollout] [--review] [-n|--dry-run] [-v]");
            Console.WriteLine();
            Console.WriteLine();

            Console.WriteLine("description:");
            CommandLinesUtils.PrintDescription(Description);
            CommandLinesUtils.PrintDescription("The bundle goes into the track's draft release, replacing any version code the draft already had; its name and release notes stay. Without a draft a new release is created.");
            CommandLinesUtils.PrintDescription("The upload is sent in 32 MB chunks. When the connection drops, it continues from the last chunk Google confirmed instead of starting over.");

            Console.WriteLine();
            Console.WriteLine("options:");

            CommandLinesUtils.PrintOption(
                "--track <name>",
                "Track to put the bundle into: internal, alpha, beta, production, or a custom track name. Default is internal."
            );
            CommandLinesUtils.PrintOption(
                "--rollout",
                "Release it to the track's testers or players right away (status 'completed'). Without it the release stays a draft."
            );
            CommandLinesUtils.PrintOption(
                "--review",
                "Send the changes straight to Google review instead of leaving them as a Play Console draft. Needed for apps whose changes Google sends for review automatically."
            );
            CommandLinesUtils.PrintOption(
                "-n|--dry-run",
                "Show the track and its draft release, upload nothing."
            );
            CommandLinesUtils.PrintOption(
                "-v",
                "Include additional verbose output"
            );

            CommandLinesUtils.PrintCommonOptions();
        }
    }
}
