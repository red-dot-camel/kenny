using System.Globalization;
using System.Reflection;
using Bunit;
using Kenny.Core.Configuration;
using Kenny.Web;
using Kenny.Web.Components.Pages.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Localization;

namespace Kenny.Tests.Web;

[Trait("Area", "display")]
public sealed class AboutTests : BunitContext
{
    public AboutTests()
    {
        Services.AddKennyLocalization();
        Services.AddOptions<KennyOptions>();
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<DateDisplay>();
        AddAuthorization().SetAuthorized("tester");
    }

    [Fact]
    public void About_displays_the_release_version_build_date_and_full_commit()
    {
        var date = new DateTimeOffset(2026, 12, 22, 12, 34, 0, TimeSpan.Zero);
        Services.AddSingleton(new BuildInformation(date, "0123456789abcdef0123456789abcdef01234567", "0.6.0"));

        var page = Render<AboutPage>();

        Assert.Contains("Release version", page.Markup, StringComparison.Ordinal);
        Assert.Contains("0.6.0", page.Markup, StringComparison.Ordinal);
        Assert.Contains("Build date", page.Markup, StringComparison.Ordinal);
        Assert.Contains(Services.GetRequiredService<DateDisplay>().DateTime(date), page.Markup, StringComparison.Ordinal);
        Assert.Contains("0123456789abcdef0123456789abcdef01234567", page.Markup, StringComparison.Ordinal);
        Assert.Contains("href=\"settings/about\"", page.Markup, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("nav #administration, nav a[href='settings/accounts']"));
    }

    [Fact]
    public void About_marks_missing_metadata_as_unavailable()
    {
        Services.AddSingleton(new BuildInformation(null, null, null));

        var page = Render<AboutPage>();

        Assert.Equal(3, page.FindAll("dd").Count(element => element.TextContent == "Unavailable"));
    }

    [Fact]
    public void About_uses_the_German_catalog()
    {
        Services.RemoveAll<IStringLocalizer<Messages>>();
        Services.AddLocalization(options => options.ResourcesPath = "Resources");
        Services.AddSingleton(new BuildInformation(null, null, null));
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de");

            var page = Render<AboutPage>();

            Assert.Equal("Über Kenny", page.Find("h2").TextContent);
            Assert.Equal(["Release-Version", "Erstellungsdatum", "Quellcode-Commit"], page.FindAll("dt").Select(element => element.TextContent));
            Assert.Equal(3, page.FindAll("dd").Count(element => element.TextContent == "Nicht verfügbar"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void Metadata_is_read_as_utc_and_missing_or_invalid_values_are_unavailable()
    {
        var information = BuildInformation.FromMetadata([
            new AssemblyMetadataAttribute("BuildDateUtc", "2026-12-22T12:34:56Z"),
            new AssemblyMetadataAttribute("SourceRevision", "abc123"),
            new AssemblyMetadataAttribute("ReleaseVersion", " 0.6.0\n"),
        ]);
        var missing = BuildInformation.FromMetadata([new AssemblyMetadataAttribute("BuildDateUtc", "invalid")]);

        Assert.Equal(new DateTimeOffset(2026, 12, 22, 12, 34, 56, TimeSpan.Zero), information.BuiltAt);
        Assert.Equal("abc123", information.Commit);
        Assert.Equal("0.6.0", information.Version);
        Assert.Null(missing.BuiltAt);
        Assert.Null(missing.Commit);
        Assert.Null(missing.Version);
    }

    [Fact]
    public void Build_embeds_a_valid_timestamp()
    {
        Assert.NotNull(BuildInformation.Current.BuiltAt);
        Assert.Equal(TimeSpan.Zero, BuildInformation.Current.BuiltAt.Value.Offset);
    }
}
