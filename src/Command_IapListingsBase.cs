using Google.Apis.AndroidPublisher.v3.Data;

namespace ANU.APIs.GoogleDeveloperAPI.IAPManaging
{
    /// <summary>
    /// What every command that rewrites One-time product listings shares: the regions version Google
    /// wants on any product write, the batch with an update mask of "listings" only, and sending it
    /// through Google's 503s.
    /// </summary>
    public abstract class Command_IapListingsBase : CommandBase
    {
        /// <summary>
        /// Google demands a regions version on any product write, even one that only touches text.
        /// Every listed product already carries the one it was last written with, so the exchange rate
        /// endpoint is only asked when none of them does
        /// </summary>
        protected async Task<string?> RegionsVersion(IEnumerable<OneTimeProduct> changed, IEnumerable<OneTimeProduct> all)
            => changed.Select(p => p.RegionsVersion?.Version).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))
               ?? all.Select(p => p.RegionsVersion?.Version).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))
               ?? await CurrentRegionsVersion();

        /// <summary>
        /// one batch, not thirty patches. Google writes a product in its own time, and asked one at a
        /// time it took a quarter of an hour each - the same thirty products go through in about two
        /// minutes when they are sent together
        /// </summary>
        protected static BatchUpdateOneTimeProductsRequest ListingsBatch(IEnumerable<OneTimeProduct> changed, string regionsVersion)
            => new()
            {
                Requests = [.. changed.Select(product => new UpdateOneTimeProductRequest
                {
                    OneTimeProduct = product,

                    // listings only: without the mask this would be read as "here is the whole
                    // product", and everything the command does not know about would be wiped
                    UpdateMask = "listings",

                    RegionsVersion = new RegionsVersion { Version = regionsVersion },
                    LatencyTolerance = Extensions.LatencyTolerant,
                })],
            };

        /// <summary>
        /// Sends the batch, riding out the 503s Google throws at a big one. null means it went
        /// through, anything else is Google's own objection and worth reading
        /// </summary>
        protected async Task<Google.GoogleApiException?> SendBatch(BatchUpdateOneTimeProductsRequest body)
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    await Extensions.Timed("the listings update", async () =>
                    {
                        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
                        await Service!.Monetization.Onetimeproducts.BatchUpdate(body, Package).ExecuteAsync(timeout.Token);
                    });

                    return null;
                }
                catch (Google.GoogleApiException ex)
                {
                    // 5xx is Google being busy, not Google disagreeing
                    if ((int)ex.HttpStatusCode < 500)
                        return ex;

                    Console.WriteLine($"      {ex.HttpStatusCode}, retrying...");
                    await Task.Delay(TimeSpan.FromSeconds(5 * (attempt + 1)));
                }
            }

            return null;
        }

        /// <summary>
        /// The regions version Google is on right now. Read off the exchange rate endpoint, which is
        /// the only place the api hands it out, and the price it is asked about does not matter
        /// </summary>
        async Task<string?> CurrentRegionsVersion()
        {
            var response = await Service!.Monetization
                .ConvertRegionPrices(new ConvertRegionPricesRequest
                {
                    Price = new Money { CurrencyCode = "USD", Units = 1, Nanos = 0 }
                }, Package)
                .ExecuteAsync();

            return response.RegionVersion?.Version;
        }
    }
}
