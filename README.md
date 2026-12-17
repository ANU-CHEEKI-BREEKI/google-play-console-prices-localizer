<sup>***Looking for [IOS Apple App Store](https://github.com/ANU-CHEEKI-BREEKI/app-store-connect-prices-localizer) analog?***</sup>

---

Have you ever created ***IAPs*** (In-App Purchases) for your app on Google Play?

Have you thought about ***setting regional prices*** to make purchases more accessible in countries with lower purchasing power?

Doing this ***manually***, even for a single IAP, ***is a nightmare...***

In this repository, there is a program that will help you ***automatically*** update all prices according to your *regional pricing template*.

---

### ATTENTION

``THE PROJECT WAS UPDATED TO USE NEW GOOGLE APIS FOR Onetimeproducts``
<br><br>
``but, since i (as Unity game-dev) dont use IAP purchase options, and use only the Default purchase option, this project designed to work only with single "LegacyCompatible"/"Backward compatible" purchase option``

<img src="image.png" alt="drawing" width="400"/>

---

### How to use

One command:

    dotnet run -- localize

And all prices will be localized!

**Or you can run the program without parameters. It will display a more detailed help in the console.**


**You also need to set up `../config.json` file**

    {
        "PackageName": "com.MyApp.Package",
        "CredentialsFilePath": "./oauth_client_credentials.json",
        "ProductDefinitionsFilePath": "./product-definitions.csv",
        "DefaultCurrency": "USD"
    }

`CredentialsFilePath` and `ProductDefinitionsFilePath` are relative to `config.json`

**About Credentials [HERE](#The-pain-in-the-ass)**

Base prices come from the `default_price` column of `product-definitions.csv` - the same file
`export-iaps` writes and `create-iaps` reads, so every command shares one source of prices.
No csv yet? Run `export-iaps` once and it is created from what the store has now.
Prices are in `DefaultCurrency` specified in `config.json` - in this example its (USD)

    product_id,default_price,title,description
    crystals_1,10,"Handful of crystals","A small pile of crystals."
    crystals_6,50,"Bag of crystals","A big bag of crystals."

---

### How it works

In the file `localized-prices-template.json`, there are multipliers for each country's prices.

    {
        "AE": 0.85,
        "AT": 1.0,
        "AU": 1.0,
        "BD": 0.3,
        "BE": 1.0,
        "BG": 0.6,
        "BH": 0.85
        //...
    }

- The program retrieves a list of all IAPs using the [Google Play Developer APIs](https://developers.google.com/android-publisher), and takes each product's base price from the `default_price` column of `product-definitions.csv` (run `export-iaps` once to create it). This is the price you can also set manually in the Google Play Console by clicking on "Update Exchange Rate".
- Then, the program multiplies Google's converted price of every country by the corresponding multiplier from the `localized-prices-template.json` file.
- After that, every country gets the nearest price that reads natural there, from Google's own
  [price charming table](https://support.google.com/googleplay/android-developer/answer/16526148)
  (`configs/price-charming.csv`): X.99 in euro and dollars, X00 yen, X0 Taiwan dollars, X9.99 hryvnia,
  whole numbers where the currency has no cents. Rules on top of the table:
  - a price is never set just over a round number (30.99 becomes 29.99) and rounding never lifts it over one;
  - all products of the same base price get one price per country;
  - neighbouring base prices never merge into one price, unless the country's ladder is too coarse to keep them apart;
  - a price rises at most by `MaxRaisePercent` (10) in one run; a price within `RateDeadbandPercent` (10) of the
    template stays where it is, so small currency moves change nothing; a price the old rounding pushed more than
    `OverpricedPercent` (15) over the template comes back down.
- `configs/price-rules.json` holds the country rules: `Fixed` price tables (Japan gets the same yen as the App Store),
  `Keep` (countries that keep their current prices, Korea), `CharmOverrides` (Hong Kong ends in 8, Taiwan in 0) and
  `WholeCurrencies`.
- `--keep-level` keeps every country's current price level and only fixes the look; without it prices follow
  today's exchange rates within the limits above.
- Every run writes the whole plan (product, country, current, new, why) to `localize-plan.csv` next to the product
  definitions csv. `-n` / `--dry-run` stops there and sends nothing. Only products with a changed price are sent.
- Finally, the program uses the [Google Play Developer APIs](https://developers.google.com/android-publisher) to update the IAPs in your project on the Google Play Console.

`localize` does not need a `restore` first, and never did: the base price is read from the csv,
not from the store, so the localized prices are the only thing it writes. `restore` is the command
for the other case - putting the plain converted default prices back, without the template.
Do not run the two at the same time, they write the same products.

---

**How long it takes**

Google needs about two minutes to write one product, no matter how small the change. That is the
whole wall clock of a price run, and nothing on this side makes a single write faster.

What is done about it: the exchange rates are asked once per distinct price instead of once per
product, only the products that actually got new prices are sent, and the ones that are sent go
several at a time. Measured on a catalog of 30 products: 17 rate requests instead of 30, and
12m 40s at `--parallel 8` where one after another would have been an hour.

`--parallel <n>` (1 to 16, default 8) decides how many go at once. Higher is faster and pushes
harder on the quota; a request that comes back `ServiceUnavailable` is retried five times, so the
worst a too-high number does is waste retries.

Every run ends with a summary, because the middle of it scrolls past for ten minutes:

    summary:
       updated:         30
       failed:          0
       skipped:         0
       exchange rates:  17 request(s) for 30 product(s)
       time sending:    12m 40s, 8 product(s) at a time

A skipped product is named with its reason - no `default_price` in the csv, no purchase option, no
exchange rates. A failed one comes with the `--iap` line to paste and run again; nothing is ever
half-written, a product either got its whole new price schedule or kept the old one.

---

Google Console does not allow decimal prices for some countries, so the `round-prices-for.json` file contains exceptions. For these countries, the prices will be whole numbers (no more `9.99`, only `10`).

Currently, the list of exceptions is relatively small:

    ["CI", "CL", "CM", "IL", "JP", "KR", "PY", "SN", "VN"]

---

### The pain in the ass

To access your project through [Google Play Developer APIs](https://developers.google.com/android-publisher), ***you need to create a desktop OAuth client*** in your [Google Cloud Console](https://console.cloud.google.com/apis/credentials) for your project and ensure that the project in [Google Cloud Console](https://console.cloud.google.com/apis/credentials) is ***either live*** or ***you are a tester***.

Then download the **`Client secrets`** of the created OAuth desktop client. This file will be your **`oauth_client_credentials.json`**.

---

### Profiles: never type `--config` again

The app configs live outside of this (public) repo, so every command used to need
`--config <path>`. Register the path once under a name instead:

    dotnet run -- config add titan-souls ../apps-configs/titan-souls
    dotnet run -- config add island-raid ../apps-configs/island-raid

The first profile you add becomes the current one, so from now on plain `dotnet run -- list`
just works. To switch:

    dotnet run -- config use island-raid
    dotnet run -- config list

    dotnet run -- list --profile titan-souls     # one-off, current profile stays

Profiles are stored in `~/.config/gps-iap/profiles.json`, the same way `gcloud` or `gh` keep
theirs. The config is picked in this order: `--config <path>`, `--profile <name>`, the current
profile, and finally `../config.json`.

---

### Country price rules (new in December 2026)

Until December 2026 `localize` did one thing: Google's converted price x the template multiplier,
rounded **up** to a whole number, minus `0.01`. That produced prices nobody in the country would
write by hand: `¥1,750` and `¥2,620` in Japan, `Rp 7,199.99` in Indonesia, `CA$1.99` for a `$0.99`
product, `€30.99` and `zł 50.99` just over a round number, and products with the same base price
priced differently because they were localized on different days. Now every country gets a
price that follows its own conventions, from Google's own table.

**Where the prices come from**

1. Google converts every distinct base price into every country's currency (taxes included, as in
   "Update exchange rate" in the Play Console).
2. The converted price is multiplied by the country's multiplier from `localized-prices-template.json`.
   That is the *target*.
3. The *level* is picked from the target and the current price:
   - the current price is within `RateDeadbandPercent` (10%) of the target: it stays, small currency
     moves change nothing;
   - the current price is more than `OverpricedPercent` (15%) over the target (old rounding pushed it
     up): it comes down to the target;
   - the target is higher: the price follows it, but rises by `MaxRaisePercent` (10%) at most per run.
     A country priced far under its target climbs one step per run, so run `localize` when currencies
     have moved (once a month or so), not twice in a row;
   - with `--keep-level` the current price level always stays; only the look is fixed.
4. The level is set to the nearest "charming" price of the country from
   `configs/price-charming.csv`, Google's
   [price charming table](https://support.google.com/googleplay/android-developer/answer/16526148)
   (one row per country, one column per price range: `X.99` for euro and dollars, `X00` / `X80` for yen,
   `X0` for Taiwan dollars, `X000` / `X500` for rupiah, ...). Countries priced in USD or EUR because
   their own currency is not on Play use the US or German row. Where Google's table is too coarse
   (one allowed price between 5,000 and 10,000 guaraní), a finer local step is used instead of a
   price 30% away.
5. On top of the table:
   - rounding never lifts a price over a new leading digit (`9.99` does not become `10.49`), and a
     price just over a round number goes under it (`30.99` -> `29.99`, `101.99` -> `99.99`);
   - a price never rises by more than `MaxRaisePercent` after rounding either;
   - all products with the same base price get one price per country;
   - neighbouring base prices never get the same price; the cheaper one goes a step down, or the
     dearer one a step up, as long as that stays within 15% of its own target. When a country's
     price ladder is too coarse for that, they share the price.

**`configs/price-rules.json`**

    {
        "MaxRaisePercent": 10,
        "OverpricedPercent": 15,
        "RateDeadbandPercent": 10,
        "Keep": ["KR"],
        "Fixed": { "JP": { "0.99": 150, "4.99": 800, "9.99": 1500, "99.99": 15000 } },
        "CharmOverrides": { "HK": ["", "8", "15,X3,X8", "X8", ...], "TW": [...] },
        "WholeCurrencies": ["JPY", "KRW", "CLP", "COP", "HUF", "IDR", "VND", ...]
    }

- `Keep`: countries whose current prices stay as they are (only one price per base price is enforced).
- `Fixed`: an exact price per base price for a country, here the App Store's yen so both stores ask the
  same in Japan. A base price missing from the table is priced by the normal rules.
- `CharmOverrides`: replaces Google's row for a country, one cell per price range in the order of the
  csv columns (`0 - 5`, `5 - 10`, `10 - 50`, ... `above 1000000`). An empty cell falls back to the
  normal rules.
- `WholeCurrencies`: currencies that never get cents. `round-prices-for.json` still lists the countries
  that Google forces to whole prices.

**The plan**

Every run writes `localize-plan.csv` next to the product definitions csv (`--plan <path>` to change
it): one row per product and country with `current`, `new`, `change_percent`, `multiplier`,
`google_converted`, `target` and `reasons`. The reasons are the rules above: `local look`,
`one price per tier`, `was overpriced`, `rate`, `rate, raise capped at 10%`, `under the round number`,
`tiers apart`, `same price as the cheaper tier`, `fixed table`. With `-n` / `--dry-run` the run stops
after writing it and sends nothing, so a price run can be checked before it goes live:

    dotnet run -- localize -n                  # plan only
    dotnet run -- localize -n --keep-level     # plan, current price levels kept
    dotnet run -- localize                     # plan, then send

Only products with at least one changed price are sent. A run narrowed with `--iap` gives the products
it sends the price the other products of the same base price already have in each country
(reason `same as the products not sent`), so a new product joins its tier instead of moving it.
To re-price a whole tier, run without `--iap`.

A second run right after the first changes nothing, except the next step of a capped raise: a price
that is already one of the country's nice prices and within the deadband is kept as it is.

---

### A couple more commands

`list [-l]`
    To simply list all IAPs in your project. `-l` To print all local prices, instead of only default prices.

`restore [-v] [-l]`
    To reset all local prices to the default prices from the `default_price` column of `product-definitions.csv`, without the percentage template. `-v` To see IAPs lists during restoring, `-l` to also see local prices

`--parallel <n>`
    Works with `restore` and `localize`: how many products go to Google at once, 1 to 16, default 8.

`--sensitive`
    Works with `restore` and `localize`: sends the update as latency sensitive, so it reaches devices
    within minutes instead of up to 24 hours. Much slower on Google's side, and a full region list may
    not finish within the timeout. Default is latency tolerant, which is what you want for a price
    change nobody is waiting on.

`localize [-n] [--keep-level] [--plan <path>] [--price-rules <path>] [--charm <path>]`
    Sets every country's price, see "Country price rules" above. `-n` writes the plan and sends
    nothing, `--keep-level` keeps each country's current price level and only fixes the look.

`--iap <id[,id...]>`
    Works with every command that touches products: run it only for these product ids, comma separated.
    Handy right after `create-iaps`, so `localize` does not re-send the whole catalog:

        dotnet run -- localize --iap pack_new_one,pack_new_two

`upload-bundle <path.aab> | --version-code <code> [--track <name>] [--rollout] [--review] [-n]`
    Uploads a release bundle and puts it into the track's draft release (`internal` by default),
    next to the version codes the draft already carries (the Play Console pre-fills the retained
    ones); its name and release notes stay. Without a draft a new release is created. With
    `--rollout` it becomes the track's only release, because Google allows one completed release
    per track. `--version-code <code>` takes a bundle that is already uploaded instead of a file. The file goes in 32 MB chunks, and a dropped connection resumes from the last
    chunk Google confirmed, which is what the Play Console upload in a browser tab cannot do.
    `--rollout` releases it to the track right away instead of leaving a draft. Apps whose changes
    Google sends for review automatically refuse a draft commit, so they need `--review` too:

        dotnet run -- upload-bundle ~/Desktop/release-1.7.10.aab --rollout --review

---

### Creating new IAPs from a csv

The Play Console has no bulk way to add products, and clicking twenty of them in by hand is exactly
as fun as it sounds. So there is a small round trip instead: export what you already have, add rows
to it in a spreadsheet, send it back.

    dotnet run -- export-iaps

writes every One-time product into the csv at `ProductDefinitionsFilePath` from `config.json`
(`./product-definitions.csv` next to it by default):

    product_id,default_price,title,description
    crystals_1,0.99,Tiny of Gems,Tiny of Gems
    crystals_6,99.99,Vault of Gems,Vault of Gems

The price column is the price in your `DefaultRegion` only. All the other regions are left out on
purpose, they are what `localize` computes from the percentage template.

The title and the description are the store listing in `DefaultLanguageCode` (`en-US` by default).
The other languages are not exported, and a created product gets that one listing only, the rest are
added in the Play Console.

Add a row per new product, then:

    dotnet run -- create-iaps -n     # dry run, shows what would be created
    dotnet run -- create-iaps        # for real, the products are activated right away
    dotnet run -- localize --iap new_one,new_two   # apply the percentage template to them

A freshly created product is a draft nobody can buy, so `create-iaps` activates it on its own
(`--no-activate` to skip that). For products created elsewhere, or after a failed activation:

    dotnet run -- activate           # everything that is not active yet
    dotnet run -- activate --iap new_one,new_two

Products that already exist are skipped and **never** modified, so running `create-iaps` twice is
safe and the file can stay as a full snapshot of your catalog. Existing prices are only ever touched
by `restore` and `localize`.

All new products go to Google in **one batch request**, the way Google recommends for catalog
creation (`allowMissing` + `LATENCY_TOLERANT`). Prices for every region come from Google's own
exchange rates, and the region list is copied from a product you already have, so a new product
lands in exactly the same countries as the rest of your catalog. The tax category is not set, the
products get the Play Console default.

One row per product. Only the backward compatible purchase option is exported, and a created product
gets exactly one. The csv separator is detected automatically, so re-exporting the file from Numbers
or Excel as `;`-separated works too.

---

### Android vitals export

The Play Console shows crashes, ANRs, slow starts and the rest of Android vitals spread over dozens of screens,
with the actually interesting slices (this device model, that API level, that one release) hidden behind filters.

    dotnet run vitals

exports all of it into **one markdown file** you can drop into ChatGPT/Claude and just ask *"what is wrong with my app?"*.

The report contains:

- daily (or hourly) timelines for crash rate, ANR rate and error report counts - including the `userPerceived*`
  variants Google uses for the "bad behaviour" thresholds (2% crashes / 0.47% ANRs)
- breakdowns by `versionCode`, `apiLevel`, `deviceModel` and `countryCode`, ranked by real impact
  (`rate × affected users`), so a 40% crash rate on 3 devices does not drown out a regression on your whole install base
- the top crash/ANR clusters with **full sample stack traces**, affected version/API ranges, links to the Console
  and Google's own hints about the issue
- anomalies Google detected on its own
- data freshness per metric set, so you know how much of the tail is still missing

Useful variants:

    dotnet run vitals --days 56 --sets all --by all --top 25     # everything, wide
    dotnet run vitals --period HOURLY --days 3 --sets crash,anr  # right after a release
    dotnet run vitals --filter "versionCode = 1234" --issues 50  # one release, deep
    dotnet run vitals --samples 0                                # numbers only, no stack traces
    dotnet run vitals --max-trace-lines 0                        # full ANR thread dumps
    dotnet run vitals --format both                              # markdown + raw json

By default the window is the **last 28 days**, ending at the freshest data each metric set actually has
(they are not equally fresh, so a section can end a day earlier than the rest - the report says so).
**No version filter is applied** - all releases in the `OS_PUBLIC` cohort are included, and `versionCode`
shows up as one of the breakdowns. Use `--filter "versionCode = 1234"` to narrow it down.

Sample traces are trimmed to the first 150 lines, because an ANR report is a dump of *every* thread
in the process and the blocked main thread is at the top.

Run `dotnet run vitals --help` for the full option list.

Reports are written to `VitalsOutputPath` from `config.json` (`./vitals-export` next to it by default),
or to whatever you pass in `--out`.

**Two things to set up first**, because this uses a *different* Google API than the IAP commands:

1. enable **`Google Play Developer Reporting API`** in your [Google Cloud Console](https://console.cloud.google.com/apis/library/playdeveloperreporting.googleapis.com)
   for the same project your OAuth client belongs to
2. the first `vitals` run asks for consent again - it needs the `playdeveloperreporting` scope.
   That token is cached separately, so your IAP commands keep working without re-consenting.

Your Play Console account needs at least the *"View app information (read-only)"* permission for the app.

---

### Languages: `locales`

    locales                         # which languages exist where
    locales export achievements     # achievement text out to a csv
    locales export iaps             # product text out to a csv
    locales export release-notes    # release notes out to a csv
    locales export listing          # the store page texts out to a csv
    locales export images           # store screenshots and graphics into per language folders
    locales export achievement-icons  # every achievement icon into one folder
    locales import achievements     # the translated csv back in
    locales import iaps
    locales import release-notes    # the translated notes into the draft release
    locales import listing          # the translated store page back up
    locales import images           # the localized images back up
    locales import achievement-icons  # the redrawn icons into the achievements draft
    locales remove images           # the icon / feature graphic copies of every language but the default

Google auto translates your **store page** and nothing else. Achievements and product listings stay in
whatever language you typed them in, in every country - and the product listing is what the Play purchase
sheet shows at the moment somebody pays.

Run `locales <subcommand> --help` for options.

#### `locales`

Google keeps **three independent language lists** for one game and never syncs them. This prints all three
side by side and names what is missing from where:

    store listing:
            en-US      default  My Game: Best Game Ever
            es-419
            uk

    play games services:
            en-US               73 achievements, 1 leaderboards

    one-time products:
            en-US               30 of 30 products

    not everywhere (store listing, play games services, one-time products):
            es-419     missing from: play games services, one-time products
            uk         missing from: play games services, one-time products

They do not even agree on the codes: `es-419` on the store page against `es-ES` in the achievements,
hebrew as `iw-IL`. Read only - it creates a draft edit to read the store listing and throws it away.

**There is no `locales add`, on purpose.** For the store listing and the products a language exists
*because* a listing for it exists, so adding a locale and writing its text are the same thing. Play Games
Services keeps its languages in the game details, which no API can touch - add those by hand, once:

> Play Games Services -> Setup and management -> **Configuration** -> Edit properties -> Manage translations

#### Exporting

    dotnet run -- locales export achievements
    dotnet run -- locales export iaps

    146 key(s) from 73 achievement(s), 42 language(s): en-US, uk, ru-RU, ...

    filled in:
            en-US       146 of 146 key(s)
            uk            0 of 146 key(s)  <- empty, ready to translate

One row per key, one column per language - the same table the iOS sibling tool writes, so one
translation pipeline covers both:

    "Key","Shared Comments","English (United States)(en-US)","Ukrainian(uk)"
    "CgkIAAAAAAAAAAAAAA.name","Play Games achievement 'Dragon Slayer' > Name. Max 30 characters.","Dragon Slayer","Вбивця Драконів"
    "CgkIAAAAAAAAAAAAAA.description","Play Games achievement 'Dragon Slayer' > Description. Max 300 characters.","Defeat the dragon...","Здолай дракона..."

- `Shared Comments` is context for the translator: which item, which field, how long it may be. It
  is never read back
- a language is identified by the **locale code in the trailing parentheses** of its column header,
  so `Ukrainian(uk)` and a plain `uk` mean the same thing on import. The name in front is only there
  because a translation service reads `id` as an identifier column and `Indonesian(id-ID)` as a language

Every item contributes two rows (`.name`/`.description` for achievements, `.title`/`.description` for
products). Achievements export from the **draft**, the copy the console edits; points, type and steps are
never exported and never change. Icons have a pair of their own, `achievement-icons` below.

`locales export iaps` is not `export-iaps`. That one is the product definitions csv `create-iaps` reads
back - prices, one language, one row per product.

#### Which columns, and in what order

Two settings, both shared by all four subcommands:

    // config.json
    "SourceLocales": ["en-US", "uk", "ru-RU"]

    // locales.json, next to it
    [ "en-US", "uk", "de-DE", { "id": "id-ID" }, "iw-IL" ]

**By default an export only produces columns for languages that already exist** - the ones something is
actually translated into. `locales.json` orders them and `SourceLocales` decides what comes first; a
translation service reads the leading columns as its context, so the order decides what it sees. The
source locales are always exported, even empty.

**`--all-locales` adds an empty column for every entry of `locales.json`.** That is how a new language is
started: it has to be written by hand because empty languages cannot be discovered - Play Games Services
hides a language until something is translated into it and offers no API for the list. Translate into the
empty column, import, and the language exists.

The object form of an entry is for when the code Google wants and the column name must differ - PGS calls
indonesian `id`, which a translation service reads as an *identifier* column, so the csv says `id-ID`
while the API still gets `id`. The alias applies whether or not the column came from the file.

Order: `SourceLocales`, then what exists in `locales.json` order (all of it with `--all-locales`), then
languages the file never mentions, sorted. Duplicates collapse. `--source-locales`, `--locales-file` and
`--locales en-US,uk` override for one run; columns named in `--locales` are always included, empty or not.

#### Importing

    dotnet run -- locales import achievements -n     # what would change, sent nowhere
    dotnet run -- locales import achievements        # for real

    41 achievement(s) to update, 32 already up to date, 0 unknown.

- **An empty cell means "not translated yet"** and is left alone. Nothing here can delete a translation.
- **A value identical to what Google has is not sent.** Re-running an unchanged csv writes nothing.
- **Column headers map back through `locales.json`**, so `Indonesian(id-ID)` reaches the API as `id`.
- Cells are trimmed, so a stray space is not a change of its own.
- Both take `-n` / `--dry-run`; `locales import iaps` also takes `--iap pack_one,pack_two`.

Achievements are written to the **draft**. Publish the games services configuration in the console to put
them in front of players.

Products go in **one batch**. Google writes a product in its own time no matter how small the change -
one at a time it took a quarter of an hour *each*. The patch is masked to `listings`, so prices, regions
and purchase options are not in the request at all.

**Three things Google is unhelpful about**, all handled:

- *Duplicate achievement names.* They must be unique per language. Google accepts a clash silently, then
  blocks publishing with "there is a problem with your achievement" and never says which. Checked before
  anything is sent, case insensitively - `Deadeye` and `Sharpshooter` came back as the same word in eight
  languages, and in Turkish they differed only by one letter's case.
- *A language it will not take.* One bad locale sinks the whole request. The import finds them and drops
  them, then says what never made it. Two kinds: **not added to the games project** (a checkbox away) and
  **not a code it knows** (`bs`, `ga` - take them out of `locales.json`). For the second kind Google
  refuses to say which locale it means, so the import halves the list until it finds it.
- *Half a product listing.* A listing needs both a title and a description, and Google caps them at 55 and
  200 characters. A language that would end up incomplete or too long is dropped with a warning rather
  than sent and rejected - a translation is routinely longer than the english it came from.

#### Release notes

    dotnet run -- locales export release-notes       # the newest release in production
    # translate the csv
    dotnet run -- locales import release-notes -n    # what would change, sent nowhere
    dotnet run -- locales import release-notes       # into the draft release

One row (`release.notes`), one column per language - the same table as the other exports, so the same
translation pipeline covers it. The comment column names the release it came from and the 500 character
per-language limit.

Which release: `--track production|beta|...` picks the track, `--release draft|latest|live|<versionCode>`
picks the release inside it. Export defaults to `latest` and is read only - the edit it opens to reach
the track is thrown away. Import defaults to `draft`, the release nobody has yet.

**A released version is never touched by accident.** A release players can already have (`inProgress`,
`halted`, `completed`) is refused unless `--live` is passed explicitly. Writing it re-publishes the very
same bundle with the new notes - safe, but always deliberate.

The languages must exist in the store listing, Google rejects the rest. The import commits one edit with
nothing else in it; on `-n`/`--dry-run`, on refusal and on every failure the edit is discarded. Committed
as a **draft** by default, like every import here - see the listing section below.

#### The store page: `listing`

    dotnet run -- locales export listing             # app name + descriptions out to a csv
    # translate the csv
    dotnet run -- locales import listing -n          # what would change, sent nowhere
    dotnet run -- locales import listing             # committed as one edit

Four rows - `listing.title`, `listing.short_description`, `listing.full_description`, `listing.video` -
one column per language, the same table as the other exports. The comment column carries the limits:
**30** characters for the app name, **80** for the short description, **4000** for the full one. A cell
over its limit is reported by the export and never sent by the import.

A store language **exists because its listing exists**, so translating into an empty `--all-locales`
column and importing is what adds the language. A new language must bring all three texts at once; one
that would arrive incomplete is dropped with a warning. The usual csv rules hold: empty cells never wipe
anything, unchanged values are not sent, headers map back through `locales.json`.

The import commits one edit with nothing else in it; on `-n`/`--dry-run` and on every failure the edit is
discarded.

**A commit is a draft by default.** The changes land in the Play Console under **Publishing overview** as
"changes not yet sent for review" and wait for a human to press *Send for review* - nothing publishes on
its own. `--review` is the old behavior: straight into Google review, live after approval. If Google
refuses to hold a particular change as a draft, the import stops with Google's own error and the flag to
re-run with - it never silently publishes what was meant to wait. The same default applies to
`import images` and `import release-notes`.

#### Dropping a language from the store page: `remove listing`

    dotnet run -- locales remove listing --locales bn-BD,hi-IN,ne-NP,sl            # the plan, nothing deleted
    dotnet run -- locales remove listing --locales bn-BD,hi-IN,ne-NP,sl --confirm  # deletes, as one draft edit

The default language is refused. An app whose changes go to review automatically cannot hold this as a draft:
Google says "changesNotSentForReview must not be set", and the same command with `--review` sends it. Play Games
Services and the products keep their languages.

#### Dropping a language from the products: `remove iaps`

    dotnet run -- locales remove iaps --locales bn-BD,hi-IN,ne-NP,sl            # the plan, nothing deleted
    dotnet run -- locales remove iaps --locales bn-BD,hi-IN,ne-NP,sl --confirm  # deletes, live

Every One-time product loses the title and description of those languages, all products in one request
(`--iap` narrows it). Product listings have no draft: the change is live at once. The request carries the
update mask `listings` only, so prices, regions and purchase options are untouched. The default language is
refused, and so is a deletion that would leave a product with no listing at all.

#### Screenshots and graphics: `images`

    dotnet run -- locales export images              # everything into ./store-images
    # replace the files in the folders you localized
    dotnet run -- locales import images -n           # what would be replaced, sent nowhere
    dotnet run -- locales import images              # committed as one edit

Layout: `store-images/<language>/<type>/01.png`, one folder per store language, one subfolder per image
type in api spelling - `phoneScreenshots`, `sevenInchScreenshots`, `tenInchScreenshots`, `tvScreenshots`,
`wearScreenshots`, `icon`, `featureGraphic`, `tvBanner`. The numbering is the order on the store page.
Up to 8 screenshots per type, exactly one of everything else; png and jpeg only.

The import **replaces whole sets**: a `<language>/<type>` folder with files replaces its online
counterpart - delete all, upload in file order - because the store shows screenshots in upload order and
there is no other way to reorder. What makes that safe to run over a full export:

- a folder that does not exist locally is never touched
- a folder that is still **byte for byte what the export wrote** is skipped - the `images.csv` manifest
  written next to the folders records the hash of every downloaded file, so only folders you actually
  changed are sent
- everything rides one edit, committed at the end; on `-n` and on any failure the edit is discarded and
  the deletions vanish with it, so players never see half an import
- the commit is a **draft** by default, waiting in Publishing overview; `--review` sends it right away

Google serves the exported images re-encoded at full resolution (`=s0`): the pixels are what is online,
the original bytes are not. To add images for a new language, import its `listing` first (that creates
the language), then create the folders by hand - `--all-locales` has no meaning for folders. After an
import, export again to refresh the folders and the manifest. `--keep` appends instead of replacing,
`--types` and `--locales` narrow a run, `--images-dir` moves the whole tree
(config: `StoreImagesDirPath`, `./store-images` next to `config.json`).

**Only screenshots are localized.** The `icon`, `featureGraphic` and `tvBanner` belong to the default
language alone: a language with no copy of its own shows the default one, so one upload changes the whole
store. A copy inside another language overrides the default there and silently goes stale the next time the
default changes (Thirty Spartans showed its old dark icon in 36 languages for three months after the icon was
colour-corrected, because a screenshot import had carried the icon folders along). So the import skips such a
folder with a warning; `--localized-graphics` uploads it anyway, for a graphic that really must differ.

#### Dropping per-language graphics: `remove images`

    dotnet run -- locales remove images                      # the plan, nothing deleted
    dotnet run -- locales remove images --confirm --review   # deletes, straight to review

Deletes the icon, feature graphic and tv banner from every listing language except the default one, as one
edit, so every language shows the default again. The default language is never touched. `--types` narrows or
widens it (screenshot types only when named), `--locales` limits the languages; a draft without `--review`.

#### Achievement icons: `achievement-icons`

    dotnet run -- locales export achievement-icons      # every icon into ./achievement-icons
    # redraw the ones you want, keep the file names
    dotnet run -- locales import achievement-icons -n   # check the files, list what would go up, sent nowhere
    dotnet run -- locales import achievement-icons      # into the draft

Not a language thing at all - one icon serves every locale - but it rides the same achievements and the
same draft, so it lives next to them. Layout: one `<achievement_id>.png` per achievement, plus an
`icons.csv` manifest with the name, the icon url and the hash of every downloaded file. Read from the
draft, falling back to the published copy, at full resolution.

The import sends only what you actually redrew:

- a file still **byte for byte what the export wrote** is skipped (the manifest knows), an achievement with
  no file keeps its icon, a file for an id the games project does not have is skipped with a warning
- every file is checked before anything is sent, and one bad file refuses the whole run: png or jpeg with
  the matching extension, exactly **512x512**, at most **1 MB**, one file per achievement and **no two
  identical icons**
- uploaded icons land in the **draft**; publish the games services configuration to show them. Google greys
  the icon out on its own for a revealed but locked achievement, so give it some colour
- after an upload the manifest records the new file, so a run that failed halfway sends only the rest when
  run again

**Google marks the image upload of the Publishing API deprecated** (`imageConfigurations.upload`, gone from
the generated client library and from the discovery document). The import calls the documented endpoint
directly, the first icon alone, five attempts on a `503`. If Google refuses it, nothing else is sent, and the
`-n` plan - id, size, name - is the checklist for the console. On 2026-10-18 the endpoint answered
`503 Service Unavailable` to every attempt over several hours, so expect the console route: Play Games Services -> Setup and management -> Achievements ->
the achievement -> Icon. The console's *Import achievements* zip only creates new achievements, it cannot
change the icon of an existing one.

`--icons-dir` moves the folder (config: `AchievementIconsDirPath`, `./achievement-icons` next to
`config.json`).

#### Creating achievements and leaderboards: `create-games`, `export-games`

    dotnet run -- export-games                           # every achievement and leaderboard with id and settings -> ./games-config.csv
    dotnet run -- create-games -n                        # check ./games-definitions.csv against the project, print the plan
    dotnet run -- create-games                           # create what is missing, in the draft; the ids go back into the csv
    dotnet run -- locales import achievements            # then the other languages, with the new ids
    dotnet run -- locales export leaderboards            # leaderboard names out to ./leaderboard-translations.csv
    dotnet run -- locales import leaderboards            # and back

`games-definitions.csv` is one row per item: `slug` (your own key, never sent), `kind` (`achievement` |
`leaderboard`), `name`, `description` (achievements only), `id` (written by the command), and

- achievement: `type` (`standard` | `incremental`), `steps` (incremental only, 2..10000; the game's
  `SetStepsAtLeast` must count to the same total), `points` (multiple of 5, 0..200, at most 1000 in the whole
  project), `initial_state` (`REVEALED` | `HIDDEN`)
- leaderboard: `score_order` (`LARGER_IS_BETTER` | `SMALLER_IS_BETTER`), `score_format` (`NUMERIC` |
  `TIME_DURATION` | `CURRENCY`), `decimals`, `score_min`, `score_max`

The whole csv is checked before the first request (types, steps, points and their sum, unique slugs and names).
Name and description go in the default language; the other languages follow with `locales import
achievements` / `locales import leaderboards`. Items are created one by one and the csv is saved after each, so
the ids of what exists are never lost; a row with an id is skipped, and a row without one whose name an existing
item already has takes over that item's id instead of creating a twin. A run that stopped half way is simply run
again. Nothing is ever updated, deleted or published: publish the games services configuration in the console.

`export-games` is read only: `kind, id, state, type, steps, points, initial_state, score_order, score_format,
decimals, score_min, score_max, name, description`, where `state` says `draft only`, `published` or
`published+draft`. `--games-project <id>` reads another project, e.g. to check where an old id lives.

A language must be added to the games project before anything can be written in it (Manage translations in
the console); both imports name the refused languages and skip them, so run them again after adding.

#### Setup

`GamesProjectId` in `config.json` - the number the console shows next to the game name - and the
**`Google Play Game Services Publishing API`** enabled in your
[Cloud Console](https://console.cloud.google.com/apis/library/gamesconfiguration.googleapis.com). No new
consent: that API uses the same `androidpublisher` scope as everything else here.

---

### Examples

1. You cloned the repository and built the program.
1. You open the command line in the project folder.
1. You downloaded and placed the `client_credentials.json` file with the `client secrets` in the folder next to the project folder.
1. you created and placed the `config.json` file in the folder next to the project folder.
1. you ran `dotnet run -- export-iaps` once, which created `product-definitions.csv` next to `config.json`, and you checked the `default_price` column in it.
1. The app for which you want to localize prices has the package name `com.MyApp.Package`.

your config.json

    {
        "PackageName": "com.MyApp.Package",
        "CredentialsFilePath": "./oauth_client_credentials.json",
        "ProductDefinitionsFilePath": "./product-definitions.csv",
        "DefaultCurrency": "USD"
    }

your product-definitions.csv

    product_id,default_price,title,description
    crystals_1,10,"Handful of crystals","A small pile of crystals."
    crystals_6,50,"Bag of crystals","A big bag of crystals."

You opened Project in visual studio code and opened terminal.
Then, your commands will likely look like this:

To see the list of all IAPs:

    dotnet run -- list -l

To reset local prices to the default prices:

    dotnet run -- restore

To localize the prices:

    dotnet run -- localize

To export all IAPs into a csv, and create the new ones you added to it:

    dotnet run -- export-iaps
    dotnet run -- create-iaps -n
    dotnet run -- create-iaps

_first extra `--` its delimiter for `dotnet run` so you can pass any parameters and they all will be passe to our program instead of `dotnet run` command._


