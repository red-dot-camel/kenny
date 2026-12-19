using Kenny.Core.Configuration;

namespace Kenny.Tests.Configuration;

public sealed class KennyOptionsValidatorTests
{
    const string DevPaperless = "http://paperless-dev-webserver-1:8000";

    static KennyOptions Valid() => new()
    {
        Paperless = { Url = DevPaperless, TestTargets = { DevPaperless } },
        Presets = { new PresetOptions { Id = "page-by-page" } },
    };

    [Fact]
    public void Default_settings_with_one_preset_are_valid()
    {
        Assert.Empty(KennyOptionsValidator.Check(Valid()));
    }

    [Fact]
    public void Retention_above_a_year_and_a_daily_limit_above_1000_dollars_are_refused()
    {
        var options = Valid();
        options.Jobs.RetentionDays = 366;
        options.Mistral.DailyLimitUsd = 1001;

        var errors = KennyOptionsValidator.Check(options);

        Assert.Contains(errors, e => e.Contains("Kenny:Jobs:RetentionDays", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("Kenny:Mistral:DailyLimitUsd", StringComparison.Ordinal));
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
        options.Ocr.Engine = OcrEngine.Mistral;
        options.Ocr.TestDocumentsOnly = true;

        Assert.Contains(KennyOptionsValidator.Check(options), e => e.Contains("MistralRetentionConfirmed", StringComparison.Ordinal));

        options.Ocr.MistralRetentionConfirmed = true;
        Assert.Empty(KennyOptionsValidator.Check(options));
    }

    [Fact]
    public void Compare_without_confirmed_retention_needs_test_documents_only()
    {
        var options = Valid();
        options.Ocr.Engine = OcrEngine.Compare;

        Assert.Contains(KennyOptionsValidator.Check(options), e => e.Contains("TestDocumentsOnly=true", StringComparison.Ordinal));

        options.Ocr.TestDocumentsOnly = true;
        Assert.Empty(KennyOptionsValidator.Check(options));
    }

    [Theory]
    [InlineData("http://webserver:8000")]
    [InlineData("http://paperless-webserver-1:8000")]
    public void Test_documents_are_never_uploaded_to_a_paperless_outside_the_test_targets(string url)
    {
        var options = Valid();
        options.Ocr.Engine = OcrEngine.Compare;
        options.Ocr.TestDocumentsOnly = true;
        options.Paperless.Url = url;

        Assert.Contains(KennyOptionsValidator.Check(options), e => e.Contains("TestTargets", StringComparison.Ordinal));
    }

    [Fact]
    public void Test_target_matches_regardless_of_case_and_trailing_slash()
    {
        var options = Valid();
        options.Ocr.TestDocumentsOnly = true;
        options.Paperless.Url = "HTTP://Paperless-Dev-Webserver-1:8000/";

        Assert.Empty(KennyOptionsValidator.Check(options));
    }

    [Fact]
    public void Sign_in_group_is_required()
    {
        var options = Valid();
        options.Paperless.SignInGroup = " ";

        Assert.Contains(KennyOptionsValidator.Check(options), e => e.Contains("SignInGroup", StringComparison.Ordinal));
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
}
