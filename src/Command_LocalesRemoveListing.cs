using Google.Apis.AndroidPublisher.v3.Data;

namespace ANU.APIs.GoogleDeveloperAPI.IAPManaging
{
    public class Command_LocalesRemoveListing : Command_LocalesListingBase
    {
        public override string Name => "locales remove listing";

        public override string Description
            => "Deletes whole languages from the store listing (texts and their store images) in one edit, committed as a draft. Prints the plan and deletes nothing without --confirm.";

        public override void PrintHelp()
        {
            Console.WriteLine("locales remove listing --locales <code[,code...]> [--confirm] [--review] [-v]");
            Console.WriteLine();
            Console.WriteLine();

            Console.WriteLine("description:");
            CommandLinesUtils.PrintDescription(Description);
            CommandLinesUtils.PrintDescription("The default language of the listing is never deleted. Only the store page loses the languages: Play Games Services and the products keep theirs.");

            Console.WriteLine();
            Console.WriteLine("options:");

            CommandLinesUtils.PrintOption("--locales <code[,code...]>", "The listing languages to delete, in Google's codes, e.g. 'bn-BD,hi-IN'. Required.");
            CommandLinesUtils.PrintOption("--confirm", "Actually delete. Without it the command only prints what it would delete.");
            CommandLinesUtils.PrintOption("--review", "Send the edit to Google review right away instead of leaving a draft in the console.");
            CommandLinesUtils.PrintOption("-v", "Include additional verbose output");
        }

        public override async Task ExecuteAsync()
        {
            var verbose = Args.HasFlag("-v");
            var confirm = Args.HasFlag("--confirm");

            var wanted = Args.TryGetOption("--locales", "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();

            if (wanted.Count == 0)
            {
                Console.WriteLine("[ERROR] name the languages to delete: --locales <code[,code...]>");
                return;
            }

            if (string.IsNullOrWhiteSpace(Package))
            {
                Console.WriteLine("no package name. specify it in config.json or with --package");
                return;
            }

            AppEdit? edit = null;
            var committed = false;

            try
            {
                edit = await Service!.Edits.Insert(null, Package).ExecuteAsync();

                var details = await Service.Edits.Details.Get(Package, edit.Id).ExecuteAsync();
                var listings = ((await Service.Edits.Listings.List(Package, edit.Id).ExecuteAsync()).Listings ?? [])
                    .Where(l => !string.IsNullOrWhiteSpace(l.Language))
                    .Select(l => l.Language!)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                if (wanted.Any(code => string.Equals(code, details.DefaultLanguage, StringComparison.OrdinalIgnoreCase)))
                {
                    Console.WriteLine($"[ERROR] '{details.DefaultLanguage}' is the default language of the listing and cannot be deleted.");
                    return;
                }

                var present = wanted.Where(listings.Contains).ToList();

                foreach (var missing in wanted.Except(present, StringComparer.OrdinalIgnoreCase))
                    Console.WriteLine($"Warning: '{missing}' has no store listing.");

                if (present.Count == 0)
                {
                    Console.WriteLine("nothing to delete.");
                    return;
                }

                if (!confirm)
                {
                    Console.WriteLine("plan only, nothing will be deleted. Pass --confirm to delete:");
                    foreach (var code in present)
                        Console.WriteLine($"        would delete the store listing [{code}]");
                    return;
                }

                foreach (var code in present)
                {
                    await Service.Edits.Listings.Delete(Package, edit.Id, code).ExecuteAsync();
                    Console.WriteLine($"   -> deleted the store listing [{code}]");
                }

                Console.WriteLine("   -> committing the edit...");
                await CommitEdit(edit.Id);
                committed = true;

                Console.WriteLine();
                Console.WriteLine($"deleted {present.Count} language(s) from the store listing.");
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
    }
}
