namespace TinyVoice.Core.Models;

/// <summary>
/// Built-in catalog of all official TinyASR models hosted on Hugging Face
/// (https://huggingface.co/TelegramMessenger/TinyASR).
/// Can be refreshed dynamically from the Hugging Face tree API.
/// </summary>
public static class LanguageCatalog
{
    public const string RepoId = "TelegramMessenger/TinyASR";
    public const string HuggingFaceBaseUrl = $"https://huggingface.co/{RepoId}/resolve/main/models/";
    public const string HuggingFaceTreeApiUrl = $"https://huggingface.co/api/models/{RepoId}/tree/main/models";

    public const string VadModelId = "silero_vad";
    public const string TinyParModelId = "tinypar";
    public const string TinyLidModelId = "tinylid";

    private static readonly Dictionary<string, string> KnownLanguageNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["af"] = "Afrikaans",
        ["am"] = "Amharic",
        ["ar"] = "Arabic",
        ["as"] = "Assamese",
        ["az"] = "Azerbaijani",
        ["ba"] = "Bashkir",
        ["be"] = "Belarusian",
        ["bg"] = "Bulgarian",
        ["bn"] = "Bengali",
        ["bs"] = "Bosnian",
        ["cs"] = "Czech",
        ["da"] = "Danish",
        ["de"] = "German",
        ["el"] = "Greek",
        ["en"] = "English",
        ["es"] = "Spanish",
        ["et"] = "Estonian",
        ["fa"] = "Persian",
        ["fi"] = "Finnish",
        ["fr"] = "French",
        ["gu"] = "Gujarati",
        ["he"] = "Hebrew",
        ["hi"] = "Hindi",
        ["hr"] = "Croatian",
        ["hu"] = "Hungarian",
        ["hy"] = "Armenian",
        ["id"] = "Indonesian",
        ["is"] = "Icelandic",
        ["it"] = "Italian",
        ["ja"] = "Japanese",
        ["ka"] = "Georgian",
        ["kk"] = "Kazakh",
        ["km"] = "Khmer",
        ["kn"] = "Kannada",
        ["ko"] = "Korean",
        ["ku"] = "Kurdish",
        ["ku-kurmanji"] = "Kurdish (Kurmanji)",
        ["ku-sorani"] = "Kurdish (Sorani)",
        ["ky"] = "Kyrgyz",
        ["lo"] = "Lao",
        ["lt"] = "Lithuanian",
        ["lv"] = "Latvian",
        ["mk"] = "Macedonian",
        ["ml"] = "Malayalam",
        ["mn"] = "Mongolian",
        ["mr"] = "Marathi",
        ["ms"] = "Malay",
        ["my"] = "Burmese",
        ["nb"] = "Norwegian Bokmål",
        ["nl"] = "Dutch",
        ["nn"] = "Norwegian Nynorsk",
        ["no"] = "Norwegian",
        ["or"] = "Odia",
        ["pa"] = "Punjabi",
        ["pl"] = "Polish",
        ["pt"] = "Portuguese",
        ["ro"] = "Romanian",
        ["ru"] = "Russian",
        ["si"] = "Sinhala",
        ["sk"] = "Slovak",
        ["sl"] = "Slovenian",
        ["sq"] = "Albanian",
        ["sr"] = "Serbian",
        ["sv"] = "Swedish",
        ["ta"] = "Tamil",
        ["te"] = "Telugu",
        ["tg"] = "Tajik",
        ["th"] = "Thai",
        ["tk"] = "Turkmen",
        ["tr"] = "Turkish",
        ["tt"] = "Tatar",
        ["uk"] = "Ukrainian",
        ["ur"] = "Urdu",
        ["uz"] = "Uzbek",
        ["uz_cyrillic"] = "Uzbek (Cyrillic)",
        ["uz_latin"] = "Uzbek (Latin)",
        ["vi"] = "Vietnamese",
        ["yue"] = "Cantonese",
        ["zh"] = "Chinese"
    };

    public static string GetLanguageDisplayName(string code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            return "Auto-detect";
        }
        if (KnownLanguageNames.TryGetValue(code, out var name))
        {
            return name;
        }
        var baseCode = code.Split('-', '_')[0];
        if (KnownLanguageNames.TryGetValue(baseCode, out var baseName))
        {
            return $"{baseName} ({code})";
        }
        return code.ToUpperInvariant();
    }

    public static IReadOnlyList<ModelCatalogEntry> GetBuiltInCatalog() => BuiltInModels;

    private static ModelCatalogEntry Speech(
        string id,
        string displayName,
        string description,
        string[] languages,
        string arch,
        long sizeBytes,
        string sha256,
        bool rtl = false) =>
        new()
        {
            Id = id,
            FileName = $"{id}.tzf.gz",
            DisplayName = displayName,
            Description = description,
            Kind = ModelArtifactKind.SpeechModel,
            Languages = languages,
            LanguageNames = languages.Select(GetLanguageDisplayName).ToArray(),
            Architecture = arch,
            DownloadSizeBytes = sizeBytes,
            DownloadUrl = $"{HuggingFaceBaseUrl}{id}.tzf.gz",
            ExpectedCompressedSha256 = sha256,
            ContainsRightToLeft = rtl
        };

    private static readonly ModelCatalogEntry[] BuiltInModels =
    [
        // Required & optional shared components
        new()
        {
            Id = VadModelId,
            FileName = "silero_vad.onnx.gz",
            DisplayName = "Silero VAD (Voice Detection)",
            Description = "Required component that separates speech from silence and background noise.",
            Kind = ModelArtifactKind.VoiceActivityDetector,
            Languages = [],
            LanguageNames = [],
            Architecture = "onnx",
            DownloadSizeBytes = 1936861,
            DownloadUrl = $"{HuggingFaceBaseUrl}silero_vad.onnx.gz",
            IsRequired = true
        },
        new()
        {
            Id = TinyParModelId,
            FileName = "tinypar.tpar.gz",
            DisplayName = "TinyPar (Smart Paragraphs)",
            Description = "Optional 700 KB model that inserts automatic line and paragraph breaks for long dictation.",
            Kind = ModelArtifactKind.ParagraphSegmenter,
            Languages = [],
            LanguageNames = [],
            Architecture = "tinypar",
            DownloadSizeBytes = 714826,
            DownloadUrl = $"{HuggingFaceBaseUrl}tinypar.tpar.gz",
            ExpectedCompressedSha256 = "cc84c450dd4e4fd84932e09f1e4154cced22ce2026a2e949d26ceeca072a4d50"
        },
        new()
        {
            Id = TinyLidModelId,
            FileName = "tinylid.bin.gz",
            DisplayName = "TinyLID (Language ID)",
            Description = "Optional 78-language spoken language detector for faster switching in multilingual packs.",
            Kind = ModelArtifactKind.LanguageIdentifier,
            Languages = [],
            LanguageNames = [],
            Architecture = "tinylid",
            DownloadSizeBytes = 3877996,
            DownloadUrl = $"{HuggingFaceBaseUrl}tinylid.bin.gz",
            ExpectedCompressedSha256 = "40237963d6012b31ac8a62a3efe887f0a1a1a07ed6dd99bf0b3e48b739029876"
        },

        // Popular multilingual packs first
        Speech("en-es-it-pt", "English · Spanish · Italian · Portuguese", "Compact multilingual pack covering Western European & American languages.", ["en", "es", "it", "pt"], "zipformer", 32201841, "7f2dcfcf16abd076769291aff538afa48ae08697c1ec69b90c7b9896f28b2e20"),
        Speech("en-ru-uk", "English · Russian · Ukrainian", "High-accuracy multilingual pack for English, Russian, and Ukrainian.", ["en", "ru", "uk"], "zipformer", 33400935, "5215d4e6c90b9c119f1267862d83833ba5b6ea9c28c5df4ebefe4265e26f2f53"),
        Speech("fr-de", "French · German", "Dedicated bilingual pack for French and German.", ["fr", "de"], "zipformer", 32274593, "bad824503ae2250abab9004e36e863746e540209e01200a2294314e185a6b226"),
        Speech("en-fa", "English · Persian", "Bilingual pack for seamless English and Persian (Farsi) dictation.", ["en", "fa"], "zipformer", 30111631, "026ec5da9f9eede7619f2c18e1fe2766a389dd6368f998572d2edc7cb9e36411", rtl: true),
        Speech("en-km", "English · Khmer", "Bilingual pack for English and Khmer.", ["en", "km"], "zipformer", 30127841, "3c967ecf85208ef859f8610084df306b844f01a82f072aeda1413f960774d590"),
        Speech("nl-sv-no-da-is-af", "Dutch · Nordic · Afrikaans", "Dutch, Swedish, Norwegian, Danish, Icelandic, and Afrikaans.", ["nl", "sv", "no", "da", "is", "af"], "zapformer", 38278216, "f3953e13b986071c11fc333ae6d9ca973fc0a67e9364fb5203e4ac7082e8d234"),
        Speech("pl-cs-sk", "Polish · Czech · Slovak", "West Slavic language pack.", ["pl", "cs", "sk"], "zipformer", 31813763, "66ecf9a7b787e9dc77e8b1eb56357e38f309101ea8c531825b34961f8da891fd"),
        Speech("bg-sr-hr-bs-sl-mk", "South Slavic Languages", "Bulgarian, Serbian, Croatian, Bosnian, Slovenian, and Macedonian.", ["bg", "sr", "hr", "bs", "sl", "mk"], "zapformer", 36792910, "5a0818f88129b4ca15a6e5684901329a056661d9b8b8025d69ac8bb242d9d189"),
        Speech("hu-fi-et", "Hungarian · Finnish · Estonian", "Uralic language pack.", ["hu", "fi", "et"], "zapformer", 37774766, "1a9748a89206e1dd0d34111d36e9c26e6ce81118da9258287601adcaaebca353"),
        Speech("tr-az", "Turkish · Azerbaijani", "Turkish and Azerbaijani bilingual pack.", ["tr", "az"], "zipformer", 31313496, "8c24de3262e4615cb0734a32be7ebf9e48eaddf60d9a9bfd4f95d16bb0691a78"),
        Speech("hi-mr-ur", "Hindi · Marathi · Urdu", "Major Indo-Aryan languages pack.", ["hi", "mr", "ur"], "zipformer", 31845582, "e3e961db0dfb0fc7508b70015280a1e7aae97d5a458840ca08b7d475e59a94ed", rtl: true),
        Speech("gu-bn-pa-si-or-as", "South Asian Languages", "Gujarati, Bengali, Punjabi, Sinhala, Odia, and Assamese.", ["gu", "bn", "pa", "si", "or", "as"], "zapformer", 38290793, "5199fb8981ed019731d7baa1b078043607814b9c10ee76f0ef741a4583d9c83d"),
        Speech("ta-te-kn-ml", "Tamil · Telugu · Kannada · Malayalam", "Dravidian language family pack.", ["ta", "te", "kn", "ml"], "zapformer", 38749394, "650a602c38c3472f0edc7aed79419fa059dc1b8887dc2e49e2333503add04853"),
        Speech("id-ms", "Indonesian · Malay", "Indonesian and Malay bilingual pack.", ["id", "ms"], "zipformer", 31307736, "5f4dc3a9a59b4ffbac3dfcef3cbd487c1859cb3967f38c1400e7a85230ae7eac"),
        Speech("th-lo", "Thai · Lao", "Thai and Lao bilingual pack.", ["th", "lo"], "zapformer", 36804870, "0293cfe94a3a344c308365e348570427d6436f7bcc737da961d69eedc4c2b7d8"),
        Speech("ro-sq", "Romanian · Albanian", "Romanian and Albanian bilingual pack.", ["ro", "sq"], "zapformer", 36809390, "3ded1e7a2330cf38ebabbf1521d90f91ab6f3c32fbf01be009910fc190546d91"),
        Speech("lt-lv", "Lithuanian · Latvian", "Baltic language pack.", ["lt", "lv"], "zapformer", 36807639, "908d833e27a77289c20ff114b9567e45836d33eb7b79af037df649906b7d6991"),
        Speech("ka-hy", "Georgian · Armenian", "South Caucasus language pack.", ["ka", "hy"], "zapformer", 36813389, "28977ea8f4dae34968e1bc8f717dc8c34773fdbad97e5991c4fa369e22e5d73b"),
        Speech("kk-ky", "Kazakh · Kyrgyz", "Kazakh and Kyrgyz bilingual pack.", ["kk", "ky"], "zapformer", 37766858, "9af0bc3bb49824d7c5e02a9f81118b19d5d8984af75479a8ab18e8e0ccc7bd12"),
        Speech("tt-ba", "Tatar · Bashkir", "Tatar and Bashkir bilingual pack.", ["tt", "ba"], "zapformer", 37754681, "3417ec872ce7cd9fff0935534a01d788d05b66d5c3e1b6c84f2b46d020442052"),

        // Single-language & dialect packs
        Speech("ar", "Arabic", "Dedicated Arabic speech recognition model.", ["ar"], "zipformer", 31288180, "ab77dcb6a17fd2b4b0d0ecf1534f6b1147ab28dbabcd6e5a4c4340bdd5eeb4e3", rtl: true),
        Speech("zh", "Chinese (Mandarin)", "Simplified and Traditional Chinese speech recognition.", ["zh"], "zipformer", 37248428, "533cd1ccf30fc6f4e0308dfa81f80f0323bacc51a927c1850a24e7a8e176bb59"),
        Speech("yue", "Cantonese", "Dedicated Cantonese (Yue) speech recognition model.", ["yue"], "zapformer", 39728127, "8e7cce5aed5c546930259bb7f0eb5073b72194c2a403775b5b30e00c32fec29e"),
        Speech("ja", "Japanese", "Dedicated Japanese speech recognition model.", ["ja"], "zapformer", 38764152, "a45ae9ceefd835f445129186d305162ee40a2c7603b2c8bd762e4a51cbb303d7"),
        Speech("ko", "Korean", "Dedicated Korean speech recognition model.", ["ko"], "zapformer", 37771646, "90628502ceb88b0d06f7d47a0d01f2a2c5be7ff5df940050c8a58837396a24f0"),
        Speech("vi", "Vietnamese", "Dedicated Vietnamese speech recognition model.", ["vi"], "zapformer", 36794068, "57435cb0ccc03aabd571b15fe550dcb5474f7abc75d4e7f541aaa7d5cf6d25fe"),
        Speech("fa", "Persian (Farsi)", "Dedicated Persian speech recognition model (Zapformer).", ["fa"], "zapformer", 35815690, "88dce8f9af55e337f325834222808017fe5764a35e5a8ac52375b4779808e71f", rtl: true),
        Speech("he", "Hebrew", "Dedicated Hebrew speech recognition model.", ["he"], "zapformer", 37799563, "dcda824d137c690816796803af6dfccaab82beb3a1d9387e446803b12aa2d365", rtl: true),
        Speech("el", "Greek", "Dedicated Greek speech recognition model.", ["el"], "zapformer", 35845004, "d3f8672c1908d2bcc34c92ee33b32ea89deea0c0e94559b923d5b4a7f3cc2361"),
        Speech("bn", "Bengali", "Dedicated Bengali speech recognition model.", ["bn"], "zapformer", 35834382, "acf676cdf33b97072f83224a5af7af105f1a4d86d7e448b6a4afc5d387cba791"),
        Speech("am", "Amharic", "Dedicated Amharic speech recognition model.", ["am"], "zapformer", 36730123, "51a75b6df8bdc1b1d220015c5a9849499dfe63b8e1c59b7e9d4fa5777f6bb827"),
        Speech("be", "Belarusian", "Dedicated Belarusian speech recognition model.", ["be"], "zapformer", 36771925, "550c75a2e67f7d9a8f9a294a30d174ea3d4e6823035ce7905581f034c406f744"),
        Speech("ku", "Kurdish (Kurmanji · Sorani)", "Supports both Kurmanji and Sorani Kurdish.", ["ku"], "zapformer", 36787158, "142e1985f19571e75761fecd7d40d27d67f6c21090e4245cdebbb28205b08ae", rtl: true),
        Speech("mn", "Mongolian", "Dedicated Mongolian speech recognition model.", ["mn"], "zapformer", 36715471, "4ad0c074a4996f2e7de27a96504b5967fb53dc218b1c701c7c7b34d87f50f295"),
        Speech("my", "Burmese", "Dedicated Burmese (Myanmar) speech recognition model.", ["my"], "zapformer", 35838550, "d0deec7b8c745e5f66424c3b98e745d300b0c5f881372a040216dfcbdffda7ce"),
        Speech("tg", "Tajik", "Dedicated Tajik speech recognition model.", ["tg"], "zapformer", 36742394, "362f72d70df36b7c7dfeb78b440165d2c3035468dcb39eed0997aa371ebe2f69"),
        Speech("tk", "Turkmen", "Dedicated Turkmen speech recognition model.", ["tk"], "zapformer", 36778359, "17c8a03f92f6a80f3d20536fea81b685b8fe801f7b2226c767cf0f27fb27c967"),
        Speech("uz", "Uzbek", "Dedicated Uzbek speech recognition model.", ["uz"], "zipformer", 34192838, "28593eb4d94907077162a508c3953913e25ee1ae7e1c49888812e86e4a955546")
    ];

    /// <summary>
    /// Creates a fallback catalog entry for a newly published model discovered via the Hugging Face API.
    /// </summary>
    public static ModelCatalogEntry CreateDynamicEntry(string fileName, long sizeBytes)
    {
        var id = fileName.EndsWith(".tzf.gz", StringComparison.OrdinalIgnoreCase)
            ? fileName[..^7]
            : fileName.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
                ? fileName[..^3]
                : fileName;

        var langs = id.Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var names = langs.Select(GetLanguageDisplayName).ToArray();
        return new ModelCatalogEntry
        {
            Id = id,
            FileName = fileName,
            DisplayName = string.Join(" · ", names),
            Description = "Model pack discovered from Hugging Face.",
            Kind = ModelArtifactKind.SpeechModel,
            Languages = langs,
            LanguageNames = names,
            Architecture = "tinyasr",
            DownloadSizeBytes = sizeBytes,
            DownloadUrl = $"{HuggingFaceBaseUrl}{fileName}",
            ContainsRightToLeft = langs.Any(Services.TextFormatter.IsRightToLeftLanguage)
        };
    }
}
