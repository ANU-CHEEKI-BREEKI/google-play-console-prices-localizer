using System.Globalization;
using Google.Apis.AndroidPublisher.v3.Data;

namespace ANU.APIs.GoogleDeveloperAPI.IAPManaging
{
    public class Command_LocalizePrices : CommandBase
    {
        public override async Task ExecuteAsync()
        {
            try
            {
                var verbose = Args.HasFlag("-v");
                var printLocalPrices = Args.HasFlag("-l");
                var dryRun = Args.HasFlag("-n") || Args.HasFlag("--dry-run");
                var keepLevel = Args.HasFlag("--keep-level");

                Console.WriteLine("loading default prices...");

                var defaultPrices = await CommandLinesUtils.LoadBasePrices(Config.ProductDefinitionsFilePath, verbose);
                if (defaultPrices is null)
                    return;

                var resolvedPath = new CommandLinesUtils.ResolvedPathGetter();

                var pricesTemplate = await CommandLinesUtils.LoadJson<LocalizedPricesPercentagesConfigs>(Config.LocalizedPricesTemplateFilePath, "./configs/localized-prices-template.json", verbose, resolvedPath);
                if (pricesTemplate is null)
                {
                    Console.WriteLine($"Failed to load localized prices template from {resolvedPath.ResolvedPath}");
                    return;
                }
                var roundPricesArray = await CommandLinesUtils.LoadJson<string[]>(Config.RoundPricesForFilePath, "./configs/round-prices-for.json", verbose, resolvedPath);
                if (roundPricesArray is null)
                {
                    Console.WriteLine($"Failed to load round prices list from {resolvedPath.ResolvedPath}");
                    return;
                }
                var rules = await CommandLinesUtils.LoadJson<PriceRules>(Args.TryGetOption("--price-rules", ""), "./configs/price-rules.json", verbose, resolvedPath);
                if (rules is null)
                {
                    Console.WriteLine($"Failed to load price rules from {resolvedPath.ResolvedPath}");
                    return;
                }
                var charmPath = Args.TryGetOption("--charm", "./configs/price-charming.csv");
                if (!File.Exists(charmPath))
                {
                    Console.WriteLine($"Failed to load Google's price charming table from {charmPath}");
                    return;
                }
                var charm = await CharmTable.LoadAsync(charmPath);

                Console.WriteLine("receiving IAP list...");

                var allProducts = await Service!.Monetization.Onetimeproducts.ListAllAsync(Package);
                var products = allProducts.Filter(IapFilter).ToList();

                if (verbose)
                {
                    Console.WriteLine("current IAP");
                    products.PrintIapList(printLocalPrices, Config.DefaultRegion);
                }

                Console.WriteLine("calculating localized prices...");

                var plan = Command_Restore.PlanPrices(products, defaultPrices);
                if (plan.Items.Count == 0)
                {
                    Console.WriteLine("nothing to localize.");
                    return;
                }

                // the whole catalog shapes every country's price ladder, so a run narrowed with --iap
                // still keeps its products apart from, and in line with, the ones it does not send
                var catalog = Priced(allProducts, defaultPrices);

                var rates = await Service.ConvertRegionPricesAsync(
                    Package,
                    Config.DefaultCurrency ?? "USD",
                    catalog.Select(p => p.Price),
                    verbose,
                    Parallelism()
                );

                var sending = products.Select(p => p.ProductId).ToHashSet();
                var ladder = new PriceLadder(charm, rules, roundPricesArray, keepLevel);
                var tierPrices = new Dictionary<(string Region, decimal BasePrice), TierPrice>();

                foreach (var region in catalog.SelectMany(p => p.Option.RegionalPricingAndAvailabilityConfigs ?? []).Select(c => c.RegionCode).Distinct())
                {
                    var inputs = new List<TierInput>();

                    foreach (var tier in catalog.GroupBy(p => p.Price))
                    {
                        if (!rates.TryGetValue(tier.Key, out var converted))
                            continue;

                        var regional = tier
                            .Select(p => (p.Product, Config: p.Option.RegionalPricingAndAvailabilityConfigs?.FirstOrDefault(c => c.RegionCode == region)))
                            .Where(p => p.Config is not null)
                            .ToList();
                        var configs = regional.Select(p => p.Config!).ToList();
                        if (configs.Count == 0)
                            continue;

                        var convertedPrice = converted.PriceFor(configs[0]);

                        inputs.Add(new TierInput
                        {
                            BasePrice = tier.Key,
                            Currency = convertedPrice.CurrencyCode,
                            Converted = convertedPrice.ToExactDecimalPrice(),
                            Multiplier = pricesTemplate.TryGetValue(region, out var multiplier) ? multiplier : 1m,
                            Current = [.. configs
                                .Where(c => c.Price?.CurrencyCode == convertedPrice.CurrencyCode)
                                .Select(c => c.Price.ToExactDecimalPrice())],
                            Held = [.. regional
                                .Where(p => !sending.Contains(p.Product.ProductId) && p.Config!.Price?.CurrencyCode == convertedPrice.CurrencyCode)
                                .Select(p => p.Config!.Price.ToExactDecimalPrice())],
                        });
                    }

                    foreach (var price in ladder.Build(region, inputs))
                        tierPrices[(region, price.Input.BasePrice)] = price;
                }

                var updated = new List<OneTimeProduct>();
                var rows = new List<List<string>>();
                var unchanged = 0;

                foreach (var (product, option, price) in plan.Items)
                {
                    if (!rates.ContainsKey(price))
                    {
                        Console.WriteLine($"Failed to convert prices for {product.ProductId}, it keeps its current prices.");
                        plan.NoRates.Add(product.ProductId);
                        continue;
                    }

                    var changed = false;
                    var newConfigs = new List<OneTimeProductPurchaseOptionRegionalPricingAndAvailabilityConfig>();

                    foreach (var oldConfig in option.RegionalPricingAndAvailabilityConfigs)
                    {
                        var current = oldConfig.Price.ToExactDecimalPrice();
                        var sameCurrency = oldConfig.Price?.CurrencyCode;
                        var newPrice = oldConfig.Price.Copy();

                        if (tierPrices.TryGetValue((oldConfig.RegionCode, price), out var tier))
                        {
                            newPrice = ToMoney(tier.Price, tier.Input.Currency);
                            var comparable = sameCurrency == tier.Input.Currency;
                            changed |= !comparable || tier.Price != current;

                            rows.Add([
                                product.ProductId,
                                Invariant(price),
                                oldConfig.RegionCode,
                                tier.Input.Currency,
                                comparable ? Invariant(current) : $"{Invariant(current)} {sameCurrency}",
                                Invariant(tier.Price),
                                comparable && current > 0 ? ((tier.Price / current - 1) * 100).ToString("0.0", CultureInfo.InvariantCulture) : "",
                                Invariant(tier.Input.Multiplier),
                                Invariant(tier.Input.Converted),
                                Invariant(Math.Round(tier.Input.Target, 2)),
                                string.Join("; ", tier.Reasons),
                            ]);
                        }
                        else if (verbose)
                        {
                            Console.WriteLine($"Warning: no new price for {product.ProductId} in {oldConfig.RegionCode}, it keeps {oldConfig.Price.FormattedPrice()}.");
                        }

                        newConfigs.Add(new OneTimeProductPurchaseOptionRegionalPricingAndAvailabilityConfig
                        {
                            Availability = oldConfig.Availability,
                            RegionCode = oldConfig.RegionCode,
                            Price = newPrice,
                        });
                    }

                    if (!changed)
                    {
                        unchanged++;
                        continue;
                    }

                    option.RegionalPricingAndAvailabilityConfigs = newConfigs;
                    updated.Add(product);
                }

                var planPath = Args.TryGetOption("--plan", DefaultPlanPath(keepLevel));
                await CommandLinesUtils.SaveCsv(planPath, PlanHeaders, rows);

                PrintPlan(rows, updated.Count, unchanged, planPath, keepLevel, rules);

                if (verbose)
                {
                    Console.WriteLine("Local updated prices:");
                    updated.PrintIapList(printLocalPrices, Config.DefaultRegion);
                }

                if (dryRun)
                {
                    Console.WriteLine();
                    Console.WriteLine($"[DRY RUN] nothing was sent to Google. {updated.Count} product(s) would be written, every new price is in {planPath}");
                    return;
                }

                if (updated.Count == 0)
                {
                    Console.WriteLine("every product already has these prices, nothing to send.");
                    return;
                }

                Console.WriteLine("Sending IAP to Google Play Console...");

                var sent = await updated.SendWithRetryAsync(Service, Package, sensitive: Args.HasFlag("--sensitive"), parallel: Parallelism());

                if (verbose)
                {
                    Console.WriteLine("updated IAP");

                    (await Service.Monetization.Onetimeproducts.ListAllAsync(Package))
                        .Filter(IapFilter)
                        .PrintIapList(printLocalPrices, Config.DefaultRegion);
                }

                Command_Restore.PrintSummary(Name, plan, rates.Count, sent);
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
            }
        }

        private static readonly List<string> PlanHeaders =
        [
            "product_id", "base_price", "region", "currency", "current", "new", "change_percent",
            "multiplier", "google_converted", "target", "reasons",
        ];

        private static List<(OneTimeProduct Product, OneTimeProductPurchaseOption Option, decimal Price)> Priced(IEnumerable<OneTimeProduct> products, ProductConfigs defaultPrices)
        {
            var result = new List<(OneTimeProduct, OneTimeProductPurchaseOption, decimal)>();

            foreach (var product in products)
            {
                if (product.LegacyOption() is not { } option || !defaultPrices.TryGetValue(product.ProductId, out var price))
                    continue;

                if (Math.Truncate(price) == price)
                    price -= 0.01m;

                result.Add((product, option, price));
            }

            return result;
        }

        private string DefaultPlanPath(bool keepLevel)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(Config.ProductDefinitionsFilePath)) ?? ".";
            return Path.Combine(directory, keepLevel ? "localize-plan-keep-level.csv" : "localize-plan.csv");
        }

        private static Money ToMoney(decimal price, string currency)
        {
            var units = (long)Math.Floor(price);
            return new Money
            {
                CurrencyCode = currency,
                Units = units,
                Nanos = (int)Math.Round((price - units) * 1_000_000_000m),
            };
        }

        private static string Invariant(decimal value)
            => value.ToString("0.##", CultureInfo.InvariantCulture);

        private static void PrintPlan(List<List<string>> rows, int toSend, int unchanged, string planPath, bool keepLevel, PriceRules rules)
        {
            var changed = rows.Where(r => r[4] != r[5]).ToList();

            Console.WriteLine();
            Console.WriteLine(keepLevel
                ? "plan (--keep-level: every country keeps its price level, only the look and the errors are fixed):"
                : $"plan (today's exchange rates, a price rises by {rules.MaxRaisePercent:0}% at most):");
            Console.WriteLine($"   prices:           {rows.Count} (product x country)");
            Console.WriteLine($"   changed:          {changed.Count}");
            Console.WriteLine($"   products to send: {toSend}, already right: {unchanged}");

            foreach (var reason in changed
                .SelectMany(r => r[10].Split("; ", StringSplitOptions.RemoveEmptyEntries))
                .GroupBy(r => r)
                .OrderByDescending(g => g.Count()))
                Console.WriteLine($"      {reason.Count(),5}  {reason.Key}");

            Console.WriteLine($"   plan file:        {planPath}");
        }

        public override string Name => "localize";
        public override string Description => "Sets every country's price of every product from the 'default_price' column of the product definitions csv, the localized prices template and each country's own price conventions.";

        public override void PrintHelp()
        {
            Console.WriteLine("localize [--products <path-to-product-definitions.csv>] [--price-rules <path>] [--charm <path>] [--plan <path>]");
            Console.WriteLine("         [--keep-level] [--iap <id[,id...]>] [--parallel <n>] [--sensitive] [-n|--dry-run] [-v] [-l]");
            Console.WriteLine();
            Console.WriteLine();

            Console.WriteLine("description:");
            CommandLinesUtils.PrintDescription(Description);
            CommandLinesUtils.PrintDescription("For every country the base price is converted by Google, multiplied by the template, and then set to the nearest price that reads natural there: Google's price charming table (X.99 in euro, X00 yen, X0 Taiwan dollars, ...), never just over a round number, one price for all products of the same base price, neighbouring base prices never merged.");
            CommandLinesUtils.PrintDescription("Countries in 'Fixed' of price-rules.json get their price from that table, countries in 'Keep' keep their current price. A price rises at most by 'MaxRaisePercent' in one run; a price the old rounding pushed more than 'OverpricedPercent' over the template is set back.");
            CommandLinesUtils.PrintDescription("Every run writes the whole plan (product, country, current, new, why) to a csv next to the product definitions csv. Only products with a changed price are sent.");

            Console.WriteLine();
            Console.WriteLine("options:");

            CommandLinesUtils.PrintOption(
                "--products <path>",
                "Specifies path to the product definitions csv the base prices are read from. If not specified, used path from global config json ('ProductDefinitionsFilePath'), which defaults to './product-definitions.csv' next to it."
            );
            CommandLinesUtils.PrintOption(
                "--price-rules <path>",
                "Per-country rules: the raise cap, fixed price tables, countries that keep their prices, charming overrides, currencies without cents. Default path is: ./configs/price-rules.json"
            );
            CommandLinesUtils.PrintOption(
                "--charm <path>",
                "Google's price charming table, one row per country and price range. Default path is: ./configs/price-charming.csv"
            );
            CommandLinesUtils.PrintOption(
                "--plan <path>",
                "Where the plan csv goes. Default: localize-plan.csv (localize-plan-keep-level.csv with --keep-level) next to the product definitions csv."
            );
            CommandLinesUtils.PrintOption(
                "--keep-level",
                "Keep each country's current price level and only fix the look: the local endings, one price per base price, prices the old rounding pushed up. Without it the prices follow today's exchange rates."
            );
            CommandLinesUtils.PrintOption(
                "-n, --dry-run",
                "Calculate and write the plan csv, send nothing."
            );

            CommandLinesUtils.PrintOption(
                CommandLinesUtils.IapOptionName,
                CommandLinesUtils.IapOptionDescription
            );
            CommandLinesUtils.PrintOption(
                "--parallel <n>",
                "How many products go to Google at once, 1 to 16. Default is 8. Google needs about two minutes per product, so this is what decides how long the run takes."
            );
            CommandLinesUtils.PrintOption(
                "--sensitive",
                "Send the update as latency sensitive, so it reaches devices within minutes instead of up to 24 hours. Much slower on Google's side, a full region list may not finish within the timeout."
            );
            CommandLinesUtils.PrintOption(
                "-v",
                "Include additional verbose output"
            );
            CommandLinesUtils.PrintOption(
                "-l",
                "Include local pricing for all regions"
            );

            CommandLinesUtils.PrintCommonOptions();
        }
    }
}
