using Google.Apis.AndroidPublisher.v3;
using Google.Apis.AndroidPublisher.v3.Data;

namespace ANU.APIs.GoogleDeveloperAPI.IAPManaging
{
    public class Command_LocalesRemoveImages : Command_LocalesImagesBase
    {
        public override string Name => "locales remove images";

        public override string Description
            => "Deletes the icon, feature graphic and tv banner from every store language except the default one, so they all show the default. One edit, committed as a draft. Prints the plan and deletes nothing without --confirm.";

        public override void PrintHelp()
        {
            Console.WriteLine("locales remove images [--types <type[,type...]>] [--locales <code[,code...]>] [--confirm] [--review] [-v]");
            Console.WriteLine();
            Console.WriteLine();

            Console.WriteLine("description:");
            CommandLinesUtils.PrintDescription(Description);
            CommandLinesUtils.PrintDescription("A language with no image of its own shows the default language's one. The default language itself is never touched.");

            Console.WriteLine();
            Console.WriteLine("options:");

            CommandLinesUtils.PrintOption("--types <type[,type...]>", $"The image types to delete. Default: {string.Join(",", SharedTypes)}. Screenshot types only when named here.");
            CommandLinesUtils.PrintOption("--locales <code[,code...]>", "Only these languages. Default: every listing language except the default one.");
            CommandLinesUtils.PrintOption("--confirm", "Actually delete. Without it the command only prints what it would delete.");
            CommandLinesUtils.PrintOption("--review", "Send the edit to Google review right away instead of leaving a draft in the console.");
            CommandLinesUtils.PrintOption("-v", "Include additional verbose output");

            CommandLinesUtils.PrintCommonOptions();
        }

        public override async Task ExecuteAsync()
        {
            var verbose = Args.HasFlag("-v");
            var confirm = Args.HasFlag("--confirm");

            if (string.IsNullOrWhiteSpace(Package))
            {
                Console.WriteLine("no package name. specify it in config.json or with --package");
                return;
            }

            var types = string.IsNullOrWhiteSpace(Args.TryGetOption("--types", ""))
                ? [.. SharedTypes]
                : ResolveTypes();
            if (types is null)
                return;

            AppEdit? edit = null;
            var committed = false;

            try
            {
                edit = await Service!.Edits.Insert(null, Package).ExecuteAsync();

                var defaultLanguage = await DefaultLanguage(edit.Id);
                var languages = FilterLanguages(await ListingLanguages(edit.Id));

                if (languages.Remove(languages.FirstOrDefault(l => string.Equals(l, defaultLanguage, StringComparison.OrdinalIgnoreCase)) ?? ""))
                    Console.WriteLine($"'{defaultLanguage}' is the default language, its images stay.");

                var found = new List<(string Language, string Type, int Count)>();

                foreach (var language in languages)
                    foreach (var type in types)
                    {
                        var images = (await Service.Edits.Images
                            .List(Package, edit.Id, language, TypeEnum<EditsResource.ImagesResource.ListRequest.ImageTypeEnum>(type))
                            .ExecuteAsync()).Images ?? [];

                        if (images.Count > 0)
                            found.Add((language, type, images.Count));
                        else if (verbose)
                            Console.WriteLine($"   {language,-10} {type,-22} none");
                    }

                if (found.Count == 0)
                {
                    Console.WriteLine($"no language other than '{defaultLanguage}' has its own {string.Join(", ", types)}. Nothing to delete.");
                    return;
                }

                Console.WriteLine();
                Console.WriteLine(confirm ? "deleting:" : "plan only, nothing will be deleted. Pass --confirm to delete:");
                foreach (var (language, type, count) in found)
                    Console.WriteLine($"        {language,-10} {type,-22} {count} image(s)");

                if (!confirm)
                    return;

                Console.WriteLine();

                foreach (var (language, type, _) in found)
                {
                    await Service.Edits.Images
                        .Deleteall(Package, edit.Id, language, TypeEnum<EditsResource.ImagesResource.DeleteallRequest.ImageTypeEnum>(type))
                        .ExecuteAsync();

                    Console.WriteLine($"   -> {language,-10} {type,-22} deleted");
                }

                Console.WriteLine("   -> committing the edit...");
                await CommitEdit(edit.Id);
                committed = true;

                Console.WriteLine();
                Console.WriteLine($"deleted {found.Sum(f => f.Count)} image(s) in {found.Count} set(s); those languages now show the '{defaultLanguage}' ones.");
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
