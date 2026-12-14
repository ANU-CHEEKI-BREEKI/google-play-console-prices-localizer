public class Config
{
    public string PackageName { get; set; } = "";
    public string CredentialsFilePath { get; set; } = "";

    public string LocalizedPricesTemplateFilePath { get; set; } = "";
    public string RoundPricesForFilePath { get; set; } = "";

    /// <summary>
    /// csv with the product definitions the 'export-iaps' and 'create-iaps' commands read and write.
    /// the default must not be empty: Program.cs combines it with the config directory, and
    /// Path.Combine(directory, "") gives back the directory itself, which is not a file to write to
    /// </summary>
    public string ProductDefinitionsFilePath { get; set; } = "./product-definitions.csv";

    /// <summary>
    /// csv with the achievement translations the 'locales export achievements' command writes.
    /// like ProductDefinitionsFilePath the default must not be empty, Program.cs combines it
    /// with the config directory
    /// </summary>
    public string AchievementTranslationsFilePath { get; set; } = "./achievement-translations.csv";

    /// <summary>
    /// csv with the one-time product title and description translations the
    /// 'locales export iaps' command writes. Like the other paths, must not be empty
    /// </summary>
    public string IapTranslationsFilePath { get; set; } = "./iap-translations.csv";

    /// <summary>
    /// csv with the release notes translations the 'locales export release-notes' command writes.
    /// Like the other paths, must not be empty
    /// </summary>
    public string ReleaseNotesFilePath { get; set; } = "./release-notes.csv";

    /// <summary>
    /// csv with the store listing translations the 'locales export listing' command writes.
    /// Like the other paths, must not be empty
    /// </summary>
    public string ListingTranslationsFilePath { get; set; } = "./listing-translations.csv";

    /// <summary>
    /// directory the 'locales export images' command writes the store images into, one folder per
    /// language, and 'locales import images' reads back. Like the other paths, must not be empty
    /// </summary>
    public string StoreImagesDirPath { get; set; } = "./store-images";

    public string AchievementIconsDirPath { get; set; } = "./achievement-icons";

    public string LeaderboardTranslationsFilePath { get; set; } = "./leaderboard-translations.csv";

    public string GamesConfigFilePath { get; set; } = "./games-config.csv";

    public string GamesDefinitionsFilePath { get; set; } = "./games-definitions.csv";

    /// <summary>language of the store listing the 'export-iaps' and 'create-iaps' commands read and write</summary>
    public string DefaultLanguageCode { get; set; } = "en-US";

    /// <summary>
    /// locales that lead the exported columns, in exactly this order, and that are always exported
    /// even when nothing is translated into them yet.
    /// A translation service reads the leading columns as the context it translates from, and one
    /// source is rarely enough - "en-US", "uk", "ru" means english is the source, ukrainian is the
    /// second opinion and russian is filled by copying from the ukrainian one.
    /// Everything else is appended after these, sorted. Empty falls back to DefaultLanguageCode alone
    /// </summary>
    public List<string> SourceLocales { get; set; } = [];

    /// <summary>
    /// json file that orders the exported columns, a plain array of codes in the order you want them.
    /// By default it only orders and aliases what already exists; with --all-locales every entry
    /// becomes a column even when nothing is translated into it yet.
    /// The file has to be maintained by hand because empty languages cannot be discovered: Play Games
    /// Services hides a language until something is actually translated into it, and its api has no
    /// resource for the language list at all. A missing file is fine, it just means the columns come
    /// out sorted instead of in a chosen order
    /// </summary>
    public string LocalesFilePath { get; set; } = "./locales.json";

    /// <summary>
    /// the --locales option, a one run override of whatever LocalesFilePath holds.
    /// deliberately not read from config.json: the list belongs in its own file
    /// </summary>
    [Newtonsoft.Json.JsonIgnore]
    public List<string> Locales { get; set; } = [];

    /// <summary>
    /// numeric id of the Play Games Services project, the one the console shows next to the game name
    /// as "Project ID". Not the package name: one games project can be shared by several apps,
    /// and the games configuration API addresses games by this id only
    /// </summary>
    public string GamesProjectId { get; set; } = "";
    
    public string DefaultRegion { get; set; } = "US";
    public string DefaultCurrency { get; set; } = "USD";

    public string VitalsOutputPath { get; set; } = "./vitals-export";
}

/// <summary>
/// one exported language: the locale code Google wants, and the column name the csv carries it under.
/// They are usually the same, and have to be separable when they are not - Play Games Services calls
/// indonesian "id", which a translation service reads as an identifier column rather than a language,
/// so the csv says "id-ID" while the api still gets "id"
/// </summary>
public record LocaleColumn(string Locale, string Column)
{
    public override string ToString() => Locale == Column ? Locale : $"{Locale} as {Column}";
}

public class ProductConfigs : Dictionary<string, decimal> { }
public class LocalizedPricesPercentagesConfigs : Dictionary<string, decimal> { }
