using Kenny.Core.Configuration;
using Microsoft.Extensions.Configuration;

namespace Kenny.Tests.Configuration;

public sealed class KennyOptionsValidatorTests
{
    const string DevPaperless = "http://paperless-dev-webserver-1:8000";

    static KennyOptions Valid() => new()
    {
        Paperless = { Url = DevPaperless },
        Presets = { new PresetOptions { Id = "page-by-page" } },
    };

    [Fact]
    public void Default_settings_with_one_preset_are_valid()
    {
        Assert.Empty(KennyOptionsValidator.Check(Valid()));
    }

    [Fact]
    public void No_ai_mode_needs_no_provider_configuration()
    {
        var options = Valid();
        options.Ai.Provider = AiProvider.None;
        options.Ai.KeyFile = "";
        options.Ai.Url = "";
        options.Ai.Model = "";
        options.Ai.DailyLimitUsd = -1;
        options.Ai.Embeddings.Provider = "";
        options.Ai.Embeddings.Model = "";
        options.Ai.Embeddings.Dimensions = 0;
        options.Ai.Embeddings.PricePerMillionUsd = 0;

        Assert.Empty(KennyOptionsValidator.Check(options));
    }

    [Fact]
    public void Open_ai_compatible_local_endpoints_need_no_metering_or_embeddings()
    {
        var options = Valid();
        options.Ai.Provider = AiProvider.OpenAiCompatible;
        options.Ai.Url = "http://127.0.0.1:11434/v1/";
        options.Ai.Model = "local-model";
        options.Ai.KeyFile = "";
        options.Ai.DailyLimitUsd = -1;
        options.Ai.ChatInputPricePerMillionUsd = 0;
        options.Ai.ChatOutputPricePerMillionUsd = 0;
        options.Ai.Embeddings.Provider = AiProvider.None;
        options.Ai.Embeddings.Model = "";
        options.Ai.Embeddings.Dimensions = 0;
        options.Ai.Embeddings.PricePerMillionUsd = 0;
        options.Ai.SupportsTemperature = false;
        options.Ai.SupportsJsonObject = false;
        options.Ai.SupportsReasoningEffort = false;

        Assert.Empty(KennyOptionsValidator.Check(options));
    }

    [Theory]
    [InlineData("http://127.0.0.1:11434/v1/", true)]
    [InlineData("http://192.168.10.11:8080/v1", true)]
    [InlineData("http://[fd12::20]:8080/v1/", true)]
    [InlineData("https://example.test/v1/", false)]
    [InlineData("http://252.1.1.1/v1/", false)]
    [InlineData("http://172.32.0.1/v1/", false)]
    [InlineData("http://192.168.10.11/admin", false)]
    [InlineData("http://user:secret@192.168.10.11/v1/", false)]
    public void Ui_local_mode_accepts_only_private_ip_api_bases(string endpoint, bool valid)
    {
        var options = Valid();
        options.Ai.Provider = AiProvider.Local;
        options.Ai.Local = new LocalAiOptions { Endpoint = endpoint, Model = "local-model" };

        var errors = KennyOptionsValidator.Check(options);

        if (valid)
            Assert.Empty(errors);
        else
            Assert.Contains(errors, error => error.Contains("Kenny:Ai:Local:Endpoint", StringComparison.Ordinal));
    }

    [Fact]
    public void Open_ai_compatible_remote_endpoints_use_the_daily_limit()
    {
        var options = Valid();
        options.Ai.Provider = AiProvider.OpenAiCompatible;
        options.Ai.Url = "https://openai.example/v1/";
        options.Ai.DailyLimitUsd = -1;
        options.Ai.ChatInputPricePerMillionUsd = -1;

        var errors = KennyOptionsValidator.Check(options);

        Assert.Contains(errors, e => e.Contains("DailyLimitUsd", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("ChatInputPricePerMillionUsd", StringComparison.Ordinal));
    }

    [Fact]
    public void Retention_above_a_year_and_a_daily_limit_above_1000_dollars_are_refused()
    {
        var options = Valid();
        options.Jobs.RetentionDays = 366;
        options.Ai.DailyLimitUsd = 1001;
        options.Archive.Folder = "";

        var errors = KennyOptionsValidator.Check(options);

        Assert.Contains(errors, e => e.Contains("Kenny:Jobs:RetentionDays", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("Kenny:Ai:DailyLimitUsd", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("Kenny:Archive:Folder", StringComparison.Ordinal));
    }

    [Fact]
    public void The_private_archive_folder_is_required()
    {
        var options = Valid();
        options.Archive.Folder = "";

        Assert.Contains(KennyOptionsValidator.Check(options), e => e.Contains("Kenny:Archive:Folder", StringComparison.Ordinal));
    }

    [Fact]
    public void A_watched_folder_needs_an_account_and_separate_storage()
    {
        var options = Valid();
        options.Intake.Folder = options.Jobs.Folder;

        var errors = KennyOptionsValidator.Check(options);

        Assert.Contains(errors, e => e.Contains("Kenny:Intake:DefaultAccount", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("must be separate", StringComparison.Ordinal));
    }

    [Fact]
    public void A_disabled_watched_folder_ignores_poll_defaults()
    {
        var options = Valid();
        options.Intake.PollSeconds = 0;
        options.Intake.SettleSeconds = 0;

        Assert.Empty(KennyOptionsValidator.Check(options));
    }

    [Fact]
    public void Embedding_configuration_must_match_the_pgvector_column_and_have_a_price()
    {
        var options = Valid();
        options.Ai.Embeddings.Model = "";
        options.Ai.Embeddings.Dimensions = 768;
        options.Ai.Embeddings.PricePerMillionUsd = 0;

        var errors = KennyOptionsValidator.Check(options);

        Assert.Contains(errors, e => e.Contains("Embeddings:Model", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("Embeddings:Dimensions", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("PricePerMillionUsd", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("dd.MM.yyyy")]
    [InlineData("yyyy-MM-dd")]
    [InlineData("d. MMMM yyyy")]
    public void Date_formats_that_show_day_month_and_year_are_accepted(string format)
    {
        var options = Valid();
        options.Display.DateFormat = format;

        Assert.Empty(KennyOptionsValidator.Check(options));
    }

    [Theory]
    [InlineData("")]
    [InlineData("MM.yyyy")]
    [InlineData("dd.MM.")]
    [InlineData("%")]
    public void Date_formats_that_lose_part_of_the_date_are_refused(string format)
    {
        var options = Valid();
        options.Display.DateFormat = format;

        Assert.Contains(KennyOptionsValidator.Check(options), e => e.Contains("Kenny:Display:DateFormat", StringComparison.Ordinal));
    }

    [Fact]
    public void Mistral_ocr_alone_is_refused_until_retention_is_confirmed()
    {
        var options = Valid();
        options.Ocr.Provider = OcrEngine.Mistral;
        options.Ocr.TestDocumentsOnly = true;

        Assert.Contains(KennyOptionsValidator.Check(options), e => e.Contains("RetentionConfirmed", StringComparison.Ordinal));

        options.Ocr.RetentionConfirmed = true;
        Assert.Empty(KennyOptionsValidator.Check(options));
    }

    [Fact]
    public void Test_documents_only_does_not_tie_kenny_to_a_development_paperless()
    {
        // Kenny no longer uploads (decision 24), so any Paperless address is fine for the sign-in.
        var options = Valid();
        options.Ocr.Provider = OcrEngine.Compare;
        options.Ocr.TestDocumentsOnly = true;
        options.Paperless.Url = "http://webserver:8000";

        Assert.Empty(KennyOptionsValidator.Check(options));
    }

    [Fact]
    public void Compare_without_confirmed_retention_needs_test_documents_only()
    {
        var options = Valid();
        options.Ocr.Provider = OcrEngine.Compare;

        Assert.Contains(KennyOptionsValidator.Check(options), e => e.Contains("TestDocumentsOnly=true", StringComparison.Ordinal));

        options.Ocr.TestDocumentsOnly = true;
        Assert.Empty(KennyOptionsValidator.Check(options));
    }

    [Fact]
    public void Local_ocr_endpoints_are_exempt_from_the_remote_retention_guard()
    {
        var options = Valid();
        options.Ocr.Provider = "LocalVision";
        options.Ocr.Url = "http://127.0.0.1:11434";

        Assert.Contains(KennyOptionsValidator.Check(options), e => e.Contains("not registered", StringComparison.Ordinal));

        options.Ocr.Provider = OcrEngine.Mistral;
        Assert.Empty(KennyOptionsValidator.Check(options));
    }

    [Fact]
    public void Legacy_provider_keys_are_migrated_to_generic_options()
    {
        var options = Valid();
        options.Ocr.Engine = OcrEngine.Compare;
        options.Mistral.KeyFile = "/tmp/provider-key";
        options.Mistral.Url = "https://legacy.example/";
        options.Mistral.Model = "legacy-chat";
        options.Mistral.OcrModel = "legacy-ocr";
        options.Mistral.EmbeddingModel = "legacy-embedding";
        options.Mistral.DailyLimitUsd = 7;
        options.Ocr.MistralRetentionConfirmed = true;

        new KennyOptionsMigration().PostConfigure(null, options);

        Assert.Equal(OcrEngine.Compare, options.Ocr.Provider);
        Assert.Equal("/tmp/provider-key", options.Ai.KeyFile);
        Assert.Equal("/tmp/provider-key", options.Ocr.KeyFile);
        Assert.Equal("https://legacy.example/", options.Ai.Url);
        Assert.Equal("https://legacy.example/", options.Ocr.Url);
        Assert.Equal("legacy-chat", options.Ai.Model);
        Assert.Equal("legacy-ocr", options.Ocr.Model);
        Assert.Equal("legacy-embedding", options.Ai.Embeddings.Model);
        Assert.Equal(7, options.Ai.DailyLimitUsd);
        Assert.True(options.Ocr.RetentionConfirmed);
    }

    [Fact]
    public void Higher_priority_generic_provider_keys_win_over_legacy_aliases()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Kenny:Mistral:KeyFile"] = "/legacy/key",
                ["Kenny:Mistral:Url"] = "https://legacy.example/",
                ["Kenny:Mistral:DailyLimitUsd"] = "9",
                ["Kenny:Ocr:Engine"] = "Compare",
                ["Kenny:Ocr:MistralRetentionConfirmed"] = "true",
            })
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Kenny:Ai:KeyFile"] = "/current/ai-key",
                ["Kenny:Ai:Url"] = "https://current.example/",
                ["Kenny:Ai:DailyLimitUsd"] = "2",
                ["Kenny:Ocr:KeyFile"] = "/current/ocr-key",
                ["Kenny:Ocr:Url"] = "https://current-ocr.example/",
                ["Kenny:Ocr:Provider"] = OcrEngine.Tesseract,
                ["Kenny:Ocr:RetentionConfirmed"] = "false",
            })
            .Build();
        var options = configuration.GetSection(KennyOptions.Section).Get<KennyOptions>()!;

        new KennyOptionsMigration(configuration).PostConfigure(null, options);

        Assert.Equal("/current/ai-key", options.Ai.KeyFile);
        Assert.Equal("/current/ocr-key", options.Ocr.KeyFile);
        Assert.Equal("https://current.example/", options.Ai.Url);
        Assert.Equal("https://current-ocr.example/", options.Ocr.Url);
        Assert.Equal(2, options.Ai.DailyLimitUsd);
        Assert.Equal(OcrEngine.Tesseract, options.Ocr.Provider);
        Assert.False(options.Ocr.RetentionConfirmed);
    }

    [Fact]
    public void Higher_priority_legacy_provider_keys_override_generic_defaults()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Kenny:Ai:KeyFile"] = "/default/ai-key",
                ["Kenny:Ocr:Provider"] = OcrEngine.Tesseract,
            })
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Kenny:Mistral:KeyFile"] = "/legacy/key",
                ["Kenny:Ocr:Engine"] = OcrEngine.Compare,
            })
            .Build();
        var options = configuration.GetSection(KennyOptions.Section).Get<KennyOptions>()!;

        new KennyOptionsMigration(configuration).PostConfigure(null, options);

        Assert.Equal("/legacy/key", options.Ai.KeyFile);
        Assert.Equal("/legacy/key", options.Ocr.KeyFile);
        Assert.Equal(OcrEngine.Compare, options.Ocr.Provider);
    }

    [Fact]
    public void Kenny_starts_without_a_paperless_token_or_sign_in_group()
    {
        var options = Valid();
        options.Paperless.TokenFile = "";

        Assert.Empty(KennyOptionsValidator.Check(options));
    }

    [Fact]
    public void Scanners_and_presets_are_checked()
    {
        var options = Valid();
        options.Scanners.Add(new ScannerOptions { Name = "HP", Url = "192.168.178.20" });
        options.Scanners.Add(new ScannerOptions { Name = "hp", Url = "http://192.168.178.21" });
        options.Presets.Add(new PresetOptions { Id = "letter", Size = "Letter", Resolution = 50 });

        var errors = KennyOptionsValidator.Check(options);

        Assert.Contains(errors, e => e.Contains("Scanner 'HP': Url", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("used more than once", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("only the size A4", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("outside 75–1200 dpi", StringComparison.Ordinal));
    }

    [Fact]
    public void At_least_one_preset_is_required()
    {
        var options = Valid();
        options.Presets.Clear();

        Assert.Contains(KennyOptionsValidator.Check(options), e => e.Contains("at least one preset", StringComparison.Ordinal));
    }

    [Fact]
    public void Archive_and_job_folders_must_be_separate()
    {
        var options = Valid();
        options.Jobs.Folder = "/data/kenny";
        options.Archive.Folder = "/data/kenny/archive";

        Assert.Contains(KennyOptionsValidator.Check(options), e => e.Contains("Archive:Folder", StringComparison.Ordinal));
    }
}
