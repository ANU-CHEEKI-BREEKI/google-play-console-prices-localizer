using System.Globalization;

namespace ANU.APIs.GoogleDeveloperAPI.IAPManaging
{
    public class PriceRules
    {
        public decimal MaxRaisePercent { get; set; } = 10;
        public decimal OverpricedPercent { get; set; } = 15;
        public decimal RateDeadbandPercent { get; set; } = 10;
        public List<string> Keep { get; set; } = [];
        public Dictionary<string, Dictionary<string, decimal>> Fixed { get; set; } = [];
        public Dictionary<string, List<string>> CharmOverrides { get; set; } = [];
        public List<string> WholeCurrencies { get; set; } = [];

        public decimal? FixedPrice(string region, decimal basePrice)
            => Fixed.TryGetValue(region, out var table)
               && table.TryGetValue(basePrice.ToString("0.00", CultureInfo.InvariantCulture), out var price)
                ? price
                : null;
    }

    public class CharmTable
    {
        public static readonly (decimal Lo, decimal Hi)[] Ranges =
        [
            (0, 5), (5, 10), (10, 50), (50, 100), (100, 500), (500, 1_000), (1_000, 5_000), (5_000, 10_000),
            (10_000, 50_000), (50_000, 100_000), (100_000, 500_000), (500_000, 1_000_000), (1_000_000, decimal.MaxValue),
        ];

        private readonly Dictionary<string, (string Currency, List<string>[] Patterns)> _rows = [];
        private readonly Dictionary<string, string> _homeOfCurrency = new() { ["USD"] = "US", ["EUR"] = "DE" };

        public static async Task<CharmTable> LoadAsync(string path)
        {
            var table = new CharmTable();
            var csv = await CommandLinesUtils.LoadCsvTable(path, path, false);

            foreach (var row in csv.Rows)
            {
                var patterns = new List<string>[Ranges.Length];
                for (int i = 0; i < Ranges.Length; i++)
                {
                    var cell = i + 2 < csv.Headers.Count ? row.GetValueOrDefault(csv.Headers[i + 2], "") : "";
                    patterns[i] = [.. cell.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
                }

                var region = row.GetValueOrDefault("region_code", "");
                var currency = row.GetValueOrDefault("currency_code", "");
                table._rows[region] = (currency, patterns);
                table._homeOfCurrency.TryAdd(currency, region);
            }

            return table;
        }

        public List<string>? PatternsFor(string region, string currency, int range, PriceRules rules)
        {
            if (!_rows.TryGetValue(region, out var row) || row.Currency != currency)
            {
                // a country priced in usd or eur (its own currency is not on Play) reads those
                // prices the way the currency's home country does
                if (!_homeOfCurrency.TryGetValue(currency, out var home) || !_rows.TryGetValue(home, out row))
                    return null;
                region = home;
            }

            if (rules.CharmOverrides.TryGetValue(region, out var overrides) && range < overrides.Count)
                return [.. overrides[range].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

            return row.Patterns[range];
        }
    }

    public class TierInput
    {
        public decimal BasePrice { get; init; }
        public string Currency { get; init; } = "";
        public decimal Converted { get; init; }
        public decimal Multiplier { get; init; }
        public List<decimal> Current { get; init; } = [];
        public List<decimal> Held { get; init; } = [];

        public decimal Target => Converted * Multiplier;
    }

    public class TierPrice
    {
        public TierInput Input { get; init; } = null!;
        public decimal Price { get; set; }
        public decimal Level { get; set; }
        public decimal Max { get; set; } = decimal.MaxValue;
        public List<string> Reasons { get; } = [];
        public bool Pinned { get; set; }
    }

    public class PriceLadder
    {
        private const decimal Near = 0.10m;
        private const decimal TierSlack = 0.15m;

        private readonly CharmTable _charm;
        private readonly PriceRules _rules;
        private readonly HashSet<string> _wholeRegions;
        private readonly bool _keepLevel;

        public PriceLadder(CharmTable charm, PriceRules rules, IEnumerable<string> wholeRegions, bool keepLevel)
        {
            _charm = charm;
            _rules = rules;
            _wholeRegions = [.. wholeRegions];
            _keepLevel = keepLevel;
        }

        public List<TierPrice> Build(string region, IReadOnlyList<TierInput> tiers)
        {
            var ladder = tiers.OrderBy(t => t.BasePrice).Select(t => Price(region, t)).ToList();

            for (int i = 1; i < ladder.Count; i++)
            {
                var (low, high) = (ladder[i - 1], ladder[i]);
                if (high.Price > low.Price || low.Pinned && high.Pinned)
                    continue;

                var floor = i >= 2 ? ladder[i - 2].Price : 0;
                var below = AllNear(region, low.Input.Currency, low.Price)
                    .Where(c => c < high.Price && c > floor && c >= low.Level * (1 - TierSlack))
                    .ToList();

                if (!low.Pinned && below.Count > 0)
                {
                    low.Price = below[^1];
                    low.Reasons.Add("tiers apart");
                    continue;
                }

                var above = AllNear(region, high.Input.Currency, high.Price * 1.05m)
                    .Where(c => c > low.Price && c <= high.Max && c <= high.Level * (1 + TierSlack))
                    .ToList();

                if (!high.Pinned && above.Count > 0)
                {
                    high.Price = above[0];
                    high.Reasons.Add("tiers apart");
                    continue;
                }

                high.Reasons.Add("same price as the cheaper tier");
            }

            foreach (var tier in ladder)
            {
                if (tier.Input.Current.Count > 0 && tier.Reasons.Count == 0 && tier.Price != Mode(tier.Input.Current))
                    tier.Reasons.Add("local look");
            }

            return ladder;
        }

        private TierPrice Price(string region, TierInput tier)
        {
            var result = new TierPrice { Input = tier };
            var current = tier.Current;

            if (current.Distinct().Count() > 1)
                result.Reasons.Add("one price per tier");

            if (_rules.FixedPrice(region, tier.BasePrice) is { } fixedPrice)
            {
                result.Price = result.Level = fixedPrice;
                result.Pinned = true;
                result.Reasons.Insert(0, "fixed table");
                return result;
            }

            if (_rules.Keep.Contains(region) && current.Count > 0)
            {
                result.Price = result.Level = Mode(current);
                result.Pinned = true;
                return result;
            }

            if (tier.Held.Count > 0)
            {
                result.Price = result.Level = Mode(tier.Held);
                result.Pinned = true;
                result.Reasons.Add("same as the products not sent");
                return result;
            }

            var target = tier.Target;
            if (current.Count == 0 || target <= 0)
            {
                result.Level = target;
                result.Price = Snap(region, tier.Currency, target, target, decimal.MaxValue);
                return result;
            }

            var reference = _keepLevel ? Mode(current) : current.MinBy(c => Math.Abs(c - target));
            var raiseCap = reference * (1 + _rules.MaxRaisePercent / 100);
            result.Max = current.Max() * (1 + _rules.MaxRaisePercent / 100);

            if (reference > target * (1 + _rules.OverpricedPercent / 100))
            {
                result.Level = target;
                result.Reasons.Add("was overpriced");
            }
            else if (_keepLevel || InDeadband(reference, target))
            {
                result.Level = reference;
            }
            else if (target > raiseCap)
            {
                result.Level = raiseCap;
                result.Reasons.Add($"rate, raise capped at {_rules.MaxRaisePercent:0}%");
            }
            else
            {
                result.Level = target;
                result.Reasons.Add("rate");
            }

            result.Price = result.Level == reference && AllNear(region, tier.Currency, reference).Contains(reference)
                ? UnderRound(region, tier.Currency, reference, result.Max)
                : Snap(region, tier.Currency, result.Level, reference, result.Max);

            if (!_keepLevel && result.Level == reference && !InDeadband(result.Price, target))
            {
                var fromTarget = Snap(region, tier.Currency, target, reference, result.Max);
                if (InDeadband(fromTarget, target))
                    result.Price = fromTarget;
            }

            if (!result.Reasons.Contains("was overpriced")
                && result.Price < reference
                && Lead(Math.Max(reference, 10)).CompareTo(Lead(Math.Max(result.Price, 10))) > 0)
                result.Reasons.Add("under the round number");

            return result;
        }

        public decimal Snap(string region, string currency, decimal value, decimal reference, decimal max)
        {
            var candidates = Nice(region, currency, value, max);
            if (candidates.Count == 0)
                return value;

            var best = Nearest(candidates, value);

            if (best > reference * 1.01m && reference >= 10 && Lead(best).CompareTo(Lead(reference)) > 0)
            {
                var below = candidates.Where(c => c <= reference).ToList();
                if (below.Count > 0 && below[^1] >= reference * 0.90m)
                    best = below[^1];
            }

            return UnderRound(region, currency, best, max);
        }

        private decimal UnderRound(string region, string currency, decimal price, decimal max)
        {
            if (price < 10)
                return price;

            var (digits, first) = Lead(price);
            var round = first * Pow10(digits - 1);
            if (price < round || price >= round * 1.04m)
                return price;

            var below = Nice(region, currency, round * 0.97m, max).Where(c => c < round).ToList();
            return below.Count > 0 && below[^1] >= price * 0.95m ? below[^1] : price;
        }

        private bool InDeadband(decimal price, decimal target)
            => Math.Abs(price / target - 1) <= _rules.RateDeadbandPercent / 100;

        private List<decimal> Nice(string region, string currency, decimal value, decimal max)
        {
            var charmed = Candidates(region, currency, value).Where(c => c <= max).ToList();
            if (charmed.Count > 0 && Math.Abs(Nearest(charmed, value) / value - 1) <= Near)
                return charmed;

            // Google's table is coarse in some currencies (PYG has one price between 5 000 and 10 000);
            // a finer local step beats a nice number 30 % away from the price
            return [.. charmed.Union(Fine(region, currency, value).Where(c => c <= max)).Order()];
        }

        private List<decimal> AllNear(string region, string currency, decimal value)
            => [.. Candidates(region, currency, value).Union(Fine(region, currency, value)).Order()];

        private static decimal Nearest(List<decimal> candidates, decimal value)
            => candidates.MinBy(c => (Math.Abs(c - value), c));

        private bool Whole(string region, string currency)
            => _wholeRegions.Contains(region) || _rules.WholeCurrencies.Contains(currency);

        public List<decimal> Candidates(string region, string currency, decimal value)
        {
            var whole = Whole(region, currency);
            var lo = value * 0.5m;
            var hi = value * 2m;
            var result = new SortedSet<decimal>();

            for (int i = 0; i < CharmTable.Ranges.Length; i++)
            {
                var (rangeLo, rangeHi) = CharmTable.Ranges[i];
                if (rangeHi <= lo || rangeLo >= hi)
                    continue;

                foreach (var pattern in _charm.PatternsFor(region, currency, i, _rules) ?? [])
                {
                    foreach (var v in PatternValues(pattern, Math.Max(rangeLo, lo), Math.Min(rangeHi, hi)))
                    {
                        if (!whole || v == decimal.Truncate(v))
                            result.Add(v);
                    }
                }
            }

            return [.. result];
        }

        private List<decimal> Fine(string region, string currency, decimal value)
        {
            var lo = value * 0.5m;
            var hi = value * 2m;

            if (Whole(region, currency) || currency == "ARS")
            {
                var digits = decimal.Truncate(Math.Max(value, 1)).ToString(CultureInfo.InvariantCulture).Length;
                var step = Pow10(Math.Max(0, digits - 2));
                var pattern = step == 1 ? "X" : "X" + new string('0', digits - 2);
                if (currency == "ARS" && step > 1)
                    pattern = "X" + new string('9', digits - 2);
                return [.. PatternValues(pattern, lo, hi)];
            }

            var patterns = value < 10 ? new[] { ".X9" }
                : value < 100 ? ["X.99"]
                : value < 1_000 ? ["X4.99", "X9.99"]
                : ["X9.99"];
            return [.. patterns.SelectMany(p => PatternValues(p, lo, hi)).Distinct().Order()];
        }

        public static IEnumerable<decimal> PatternValues(string pattern, decimal lo, decimal hi)
        {
            if (pattern == "X")
            {
                for (var v = Math.Max(1, Math.Ceiling(lo)); v < hi; v++)
                    yield return v;
                yield break;
            }

            if (!pattern.Contains('X'))
            {
                var v = decimal.Parse(pattern, CultureInfo.InvariantCulture);
                if (v >= lo && v < hi)
                    yield return v;
                yield break;
            }

            if (pattern == ".X9")
            {
                // Google's ".X9" allows .09 .. .99: under one unit all of them, above it only .49 and .99,
                // the endings a 3.79 or a 12.39 never reads as
                for (var k = Math.Floor(lo); k < hi + 1; k++)
                {
                    var endings = k == 0
                        ? new[] { 0.09m, 0.19m, 0.29m, 0.39m, 0.49m, 0.59m, 0.69m, 0.79m, 0.89m, 0.99m }
                        : [0.49m, 0.99m];
                    foreach (var v in endings.Select(e => k + e))
                    {
                        if (v >= lo && v < hi)
                            yield return v;
                    }
                }
                yield break;
            }

            decimal step, offset;
            if (pattern.StartsWith(".X"))
            {
                step = 0.1m;
                offset = decimal.Parse("0.0" + pattern[2..], CultureInfo.InvariantCulture);
            }
            else
            {
                var suffix = pattern[(pattern.IndexOf('X') + 1)..];
                if (suffix.StartsWith('.'))
                {
                    step = 1;
                    offset = decimal.Parse("0" + suffix, CultureInfo.InvariantCulture);
                }
                else
                {
                    step = Pow10(suffix.Split('.')[0].Length);
                    offset = decimal.Parse(suffix, CultureInfo.InvariantCulture);
                }
            }

            for (var k = Math.Max(0, Math.Floor((lo - offset) / step)); ; k++)
            {
                var v = k * step + offset;
                if (v >= hi)
                    yield break;
                if (v >= lo && v > 0)
                    yield return v;
            }
        }

        public static decimal Mode(IEnumerable<decimal> values)
            => values.GroupBy(v => v).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;

        private static (int Digits, int First) Lead(decimal value)
        {
            var text = decimal.Truncate(value).ToString(CultureInfo.InvariantCulture);
            return (text.Length, text[0] - '0');
        }

        private static decimal Pow10(int power)
        {
            var result = 1m;
            for (int i = 0; i < power; i++)
                result *= 10;
            return result;
        }
    }
}
