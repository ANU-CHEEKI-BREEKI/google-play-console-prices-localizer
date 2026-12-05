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
        long? UploadedVersionCode => long.TryParse(Args.TryGetOption("--version-code", ""), out var code) ? code : null;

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
                if (UploadedVersionCode is null && !File.Exists(path))
                {
                    Console.WriteLine($"[ERROR] no bundle at '{path}'. usage: upload-bundle <path.aab> | --version-code <code>");
                    return;
                }

                // Google answers the last chunk only after it has processed the whole bundle,
                // which takes minutes for a big one. Must be set before the first request.
                Service!.HttpClient.Timeout = TimeSpan.FromMinutes(60);

                if (UploadedVersionCode is null)
                    Console.WriteLine($"bundle: {Path.GetFullPath(path)} ({Mb(new FileInfo(path).Length)} MB)");
                else
                    Console.WriteLine($"bundle: version code {UploadedVersionCode}, already uploaded");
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

                    foreach (var existing in track.Releases)
                        Console.WriteLine($"release: {Describe(existing)}");

                    if (release is null)
                        Console.WriteLine("no draft release in the track, a new one will be created.");

                    if (dryRun)
                    {
                        Console.WriteLine();
                        Console.WriteLine("dry run, nothing was uploaded.");
                        return;
                    }

                    var versionCode = UploadedVersionCode ?? await Upload(edit.Id, path);
                    if (versionCode is null)
                        return;

                    Console.WriteLine($"version code {versionCode}.");

                    if (release is null)
                    {
                        release = new TrackRelease();
                        track.Releases.Add(release);
                    }
                    else if (release.VersionCodes is { Count: > 0 } kept)
                    {
                        Console.WriteLine($"the draft already carries version code(s) {string.Join(", ", kept)}, they stay next to the new one.");
                    }

                    release.VersionCodes = [.. (release.VersionCodes ?? []).Where(c => c != versionCode), versionCode];
                    release.Status = Rollout ? "completed" : "draft";

                    // Google allows one completed release per track: the new one supersedes the
                    // rest, exactly what the Play Console does when a release is rolled out
                    if (Rollout)
                        track.Releases = [release];

                    Console.WriteLine($"   -> putting {string.Join(", ", release.VersionCodes)} into the '{TrackName}' track as '{release.Status}' and committing the edit...");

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

        async Task<long?> Upload(string editId, string path)
        {
            var size = new FileInfo(path).Length;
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

            return $"'{release.Name}' [{release.Status}] version code(s): {codes}, notes in {(release.ReleaseNotes ?? []).Count} language(s)";
        }

        static string Mb(long bytes) => (bytes / 1024.0 / 1024.0).ToString("0");

        public override string Name => "upload-bundle";

        public override string Description
            => "Uploads an .aab and puts it into the draft release of a track (internal by default). Resumes the upload after a dropped connection.";

        public override void PrintHelp()
        {
            Console.WriteLine("upload-bundle <path.aab> | --version-code <code> [--track <name>] [--rollout] [--review] [-n|--dry-run] [-v]");
            Console.WriteLine();
            Console.WriteLine();

            Console.WriteLine("description:");
            CommandLinesUtils.PrintDescription(Description);
            CommandLinesUtils.PrintDescription("The bundle goes into the track's draft release, next to the version codes the draft already carries (the Play Console pre-fills the retained ones); its name and release notes stay. Without a draft a new release is created. With --rollout it becomes the track's only release, as in the Play Console.");
            CommandLinesUtils.PrintDescription("The upload is sent in 32 MB chunks. When the connection drops, it continues from the last chunk Google confirmed instead of starting over.");

            Console.WriteLine();
            Console.WriteLine("options:");

            CommandLinesUtils.PrintOption(
                "--track <name>",
                "Track to put the bundle into: internal, alpha, beta, production, or a custom track name. Default is internal."
            );
            CommandLinesUtils.PrintOption(
                "--version-code <code>",
                "Use a bundle that is already uploaded instead of uploading a file, e.g. after a commit failed once the upload had finished."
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
