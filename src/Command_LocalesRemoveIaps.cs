using Google.Apis.AndroidPublisher.v3.Data;

namespace ANU.APIs.GoogleDeveloperAPI.IAPManaging
{
    /// <summary>
    /// Deletes whole languages from the One-time product listings, the counterpart of 'locales remove
    /// listing' for products. A product listing is not an object of its own in the api: the product is
    /// written back with its listings minus the dropped languages, under the update mask "listings",
    /// so prices, regions and purchase options are never part of the request.
    /// </summary>
    public class Command_LocalesRemoveIaps : Command_IapListingsBase
    {
        public override string Name => "locales remove iaps";

        public override string Description
            => "Deletes whole languages (title and description) from the One-time product listings, all products in one request. Prints the plan and deletes nothing without --confirm.";

        public override void PrintHelp()
        {
            Console.WriteLine("locales remove iaps --locales <code[,code...]> [--iap <id[,id...]>] [--confirm] [-v]");
            Console.WriteLine();
            Console.WriteLine();

            Console.WriteLine("description:");
            CommandLinesUtils.PrintDescription(Description);
            CommandLinesUtils.PrintDescription("The default language of the app is never deleted. Product listings change live, there is no draft and no review for them.");
            CommandLinesUtils.PrintDescription("The patch carries an update mask of 'listings', so prices, regions and purchase options are not in the request at all.");

            Console.WriteLine();
            Console.WriteLine("options:");

            CommandLinesUtils.PrintOption("--locales <code[,code...]>", "The languages to delete, in Google's codes, e.g. 'bn-BD,hi-IN'. Required.");
            CommandLinesUtils.PrintOption(CommandLinesUtils.IapOptionName, CommandLinesUtils.IapOptionDescription);
            CommandLinesUtils.PrintOption("--confirm", "Actually delete. Without it the command only prints what it would delete.");
            CommandLinesUtils.PrintOption("-v", "Include additional verbose output");

            CommandLinesUtils.PrintCommonOptions();
        }

        public override async Task ExecuteAsync()
        {
            try
            {
                var verbose = Args.HasFlag("-v");
                var confirm = Args.HasFlag("--confirm");

                var dropped = Args.TryGetOption("--locales", "")
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                if (dropped.Count == 0)
                {
                    Console.WriteLine("[ERROR] name the languages to delete: --locales <code[,code...]>");
                    return;
                }

                if (string.IsNullOrWhiteSpace(Package))
                {
                    Console.WriteLine("no package name. specify it in config.json or with --package");
                    return;
                }

                var defaultLanguage = await DefaultLanguage();
                if (defaultLanguage is not null && dropped.Contains(defaultLanguage))
                {
                    Console.WriteLine($"[ERROR] '{defaultLanguage}' is the default language of the app and cannot be deleted.");
                    return;
                }

                Console.WriteLine("receiving IAP list...");

                var wanted = Extensions.ParseIapFilter(IapFilter);

                var products = (await Service!.Monetization.Onetimeproducts.ListAllAsync(Package))
                    .Where(p => !string.IsNullOrWhiteSpace(p.ProductId))
                    .Where(p => wanted.Count == 0 || wanted.Contains(p.ProductId!))
                    .ToList();

                var changed = new List<OneTimeProduct>();
                var perLocale = dropped.ToDictionary(code => code, _ => 0, StringComparer.OrdinalIgnoreCase);

                foreach (var product in products)
                {
                    var gone = (product.Listings ?? [])
                        .Where(l => l.LanguageCode is not null && dropped.Contains(l.LanguageCode))
                        .ToList();

                    if (gone.Count == 0)
                        continue;

                    foreach (var listing in gone)
                    {
                        product.Listings!.Remove(listing);
                        perLocale[listing.LanguageCode!]++;

                        if (verbose)
                            Console.WriteLine($"   {product.ProductId} [{listing.LanguageCode}]: {listing.Title}");
                    }

                    if (product.Listings!.Count == 0)
                    {
                        Console.WriteLine($"[ERROR] {product.ProductId} would be left with no listing at all. Nothing was deleted.");
                        return;
                    }

                    changed.Add(product);
                }

                foreach (var (code, count) in perLocale.Where(p => p.Value == 0))
                    Console.WriteLine($"Warning: no product has a '{code}' listing.");

                Console.WriteLine();

                if (changed.Count == 0)
                {
                    Console.WriteLine("nothing to delete.");
                    return;
                }

                if (!confirm)
                {
                    Console.WriteLine("plan only, nothing will be deleted. Pass --confirm to delete:");
                    foreach (var (code, count) in perLocale.Where(p => p.Value > 0))
                        Console.WriteLine($"        would delete [{code}] from {count} product(s)");
                    foreach (var product in changed)
                        Console.WriteLine($"        {product.ProductId}  {product.Listings!.Count} listing(s) left");
                    return;
                }

                var regionsVersion = await RegionsVersion(changed, products);

                if (string.IsNullOrWhiteSpace(regionsVersion))
                {
                    Console.WriteLine("[ERROR] could not work out the regions version, and Google rejects a product write without one.");
                    return;
                }

                Console.WriteLine($"   -> updating {changed.Count} product(s) in one request...");
                Console.WriteLine("      Google takes a couple of minutes to write a batch, this is normal.");

                var error = await SendBatch(ListingsBatch(changed, regionsVersion));

                if (error is not null)
                {
                    Console.WriteLine();
                    Console.WriteLine("[ERROR] Google Play rejected the batch, and a batch is all or nothing. Nothing was deleted.");
                    Console.WriteLine($"        {error.Message.Trim()}");
                    return;
                }

                Console.WriteLine();
                foreach (var (code, count) in perLocale.Where(p => p.Value > 0))
                    Console.WriteLine($"deleted [{code}] from {count} product(s).");
                Console.WriteLine("Prices were not part of the request.");
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
            }
        }

        async Task<string?> DefaultLanguage()
        {
            AppEdit? edit = null;

            try
            {
                edit = await Service!.Edits.Insert(null, Package).ExecuteAsync();
                return (await Service.Edits.Details.Get(Package, edit.Id).ExecuteAsync()).DefaultLanguage;
            }
            finally
            {
                if (edit is not null)
                    await Service!.Edits.Delete(Package, edit.Id).ExecuteAsync();
            }
        }
    }
}
