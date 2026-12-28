using ImageMagick;
using Kenny.Core.Configuration;
using Kenny.Core.Escl;
using Kenny.FakeScanner;

namespace Kenny.Tests.Escl;

public sealed class EsclClientTests
{
    [Fact]
    public void Parser_rejects_responses_that_are_not_escl_documents()
    {
        const string wrongRoot = """<scan:Other xmlns:scan="http://schemas.hp.com/imaging/escl/2011/05/03"><scan:Platen><scan:PlatenInputCaps /></scan:Platen></scan:Other>""";

        Assert.Throws<FormatException>(() => EsclParser.ParseCapabilities(wrongRoot));
        Assert.Throws<FormatException>(() => EsclParser.ParseStatus(wrongRoot));
    }

    [Fact]
    public async Task Reads_capabilities_of_a_scanner_with_glass_and_duplex_feeder()
    {
        await using var scanner = new FakeScannerFactory();
        var client = new EsclClient(scanner.CreateClient());

        var caps = await client.GetCapabilitiesAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Kenny Fake Scanner", caps.MakeAndModel);
        Assert.NotNull(caps.Platen);
        Assert.NotNull(caps.AdfSimplex);
        Assert.NotNull(caps.AdfDuplex);
        Assert.Contains(300, caps.Platen.Resolutions);
        Assert.Contains(ColorMode.RGB24, caps.Platen.ColorModes);
        Assert.Contains("image/jpeg", caps.Platen.DocumentFormats);
    }

    [Fact]
    public async Task Duplex_announced_as_feeder_option_uses_the_simplex_capabilities()
    {
        await using var scanner = new FakeScannerFactory(new Dictionary<string, string?> { ["DuplexAsOption"] = "true" });
        var client = new EsclClient(scanner.CreateClient());

        var caps = await client.GetCapabilitiesAsync(TestContext.Current.CancellationToken);

        Assert.Same(caps.AdfSimplex, caps.AdfDuplex);
    }

    [Fact]
    public async Task Scanner_without_glass_has_no_platen()
    {
        await using var scanner = new FakeScannerFactory(new Dictionary<string, string?> { ["Platen"] = "false" });
        var client = new EsclClient(scanner.CreateClient());

        var caps = await client.GetCapabilitiesAsync(TestContext.Current.CancellationToken);

        Assert.Null(caps.Platen);
    }

    [Theory]
    [InlineData("Idle", "ScannerAdfLoaded", ScannerState.Idle, AdfState.Loaded)]
    [InlineData("Processing", "ScannerAdfEmpty", ScannerState.Processing, AdfState.Empty)]
    [InlineData("Stopped", "ScannerAdfJam", ScannerState.Stopped, AdfState.Jam)]
    [InlineData("Idle", "ScannerAdfHatchOpen", ScannerState.Idle, AdfState.DoorOpen)]
    [InlineData("Weird", "SomethingElse", ScannerState.Unknown, AdfState.Other)]
    public async Task Reads_scanner_and_feeder_state(string state, string adf, ScannerState expectedState, AdfState expectedAdf)
    {
        await using var scanner = new FakeScannerFactory(new Dictionary<string, string?> { ["State"] = state, ["AdfState"] = adf });
        var client = new EsclClient(scanner.CreateClient());

        var status = await client.GetStatusAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new ScannerStatus(expectedState, expectedAdf), status);
    }

    [Fact]
    public void Parser_ignores_unknown_colour_modes_and_elements()
    {
        const string xml = """
            <scan:ScannerCapabilities xmlns:scan="http://schemas.hp.com/imaging/escl/2011/05/03" xmlns:pwg="http://www.pwg.org/schemas/2010/12/sm">
              <pwg:MakeAndModel> Vendor X </pwg:MakeAndModel>
              <scan:VendorExtension>ignored</scan:VendorExtension>
              <scan:Platen><scan:PlatenInputCaps><scan:SettingProfiles><scan:SettingProfile>
                <scan:ColorModes><scan:ColorMode>RGB48</scan:ColorMode><scan:ColorMode>Grayscale8</scan:ColorMode></scan:ColorModes>
                <scan:DocumentFormats><pwg:DocumentFormat>application/pdf</pwg:DocumentFormat></scan:DocumentFormats>
                <scan:SupportedResolutions><scan:DiscreteResolutions>
                  <scan:DiscreteResolution><scan:XResolution>600</scan:XResolution><scan:YResolution>600</scan:YResolution></scan:DiscreteResolution>
                  <scan:DiscreteResolution><scan:XResolution>300</scan:XResolution><scan:YResolution>300</scan:YResolution></scan:DiscreteResolution>
                </scan:DiscreteResolutions></scan:SupportedResolutions>
              </scan:SettingProfile></scan:SettingProfiles></scan:PlatenInputCaps></scan:Platen>
            </scan:ScannerCapabilities>
            """;

        var caps = EsclParser.ParseCapabilities(xml);

        Assert.Equal("Vendor X", caps.MakeAndModel);
        Assert.NotNull(caps.Platen);
        Assert.Equal([ColorMode.Grayscale8], caps.Platen.ColorModes);
        Assert.Equal([300, 600], caps.Platen.Resolutions);
        Assert.Null(caps.AdfSimplex);
        Assert.Null(caps.AdfDuplex);
    }

    [Fact]
    public async Task Page_type_is_read_from_the_document_when_the_scanner_sends_a_generic_type()
    {
        using var http = new HttpClient(new PageAnswer([0xff, 0xd8, 0xff, 0x00], "application/octet-stream"))
        {
            BaseAddress = new Uri("http://scanner/"),
        };
        var client = new EsclClient(http);

        var page = await client.NextDocumentAsync(new Uri("http://scanner/eSCL/ScanJobs/123"), TestContext.Current.CancellationToken);

        Assert.Equal(NextDocumentKind.Page, page.Kind);
        Assert.Equal("image/jpeg", page.ContentType);
    }

    [Fact]
    public async Task Unreadable_page_data_is_an_invalid_response_even_when_the_type_claims_jpeg()
    {
        using var http = new HttpClient(new PageAnswer("not an image"u8.ToArray(), "image/jpeg"))
        {
            BaseAddress = new Uri("http://scanner/"),
        };
        var client = new EsclClient(http);

        var page = await client.NextDocumentAsync(new Uri("http://scanner/eSCL/ScanJobs/123"), TestContext.Current.CancellationToken);

        Assert.Equal(NextDocumentKind.Failed, page.Kind);
        Assert.Null(page.Data);
    }

    [Fact]
    public async Task Jpeg_height_from_a_dnl_marker_is_normalized_for_image_consumers()
    {
        var jpeg = FakePages.Jpeg(1, 300, "RGB24");
        var frame = FindMarker(jpeg, 0xc0);
        var height = frame + 5;
        jpeg[height] = 0;
        jpeg[height + 1] = 0;
        var dnl = (byte[])[0xff, 0xdc, 0x00, 0x04, 0x0d, 0xb4];
        var hpJpeg = jpeg[..^2].Concat(dnl).Concat(jpeg[^2..]).ToArray();
        using var http = new HttpClient(new PageAnswer(hpJpeg, "image/jpeg"))
        {
            BaseAddress = new Uri("http://scanner/"),
        };
        var client = new EsclClient(http);

        var page = await client.NextDocumentAsync(new Uri("http://scanner/eSCL/ScanJobs/123"), TestContext.Current.CancellationToken);

        using var image = new MagickImage(page.Data!);
        Assert.Equal(2480u, image.Width);
        Assert.Equal(3508u, image.Height);
    }

    static int FindMarker(byte[] data, byte marker)
    {
        for (var i = 2; i < data.Length - 1; i++)
        {
            if (data[i] == 0xff && data[i + 1] == marker)
                return i;
        }
        throw new InvalidOperationException("JPEG marker not found.");
    }

    sealed class PageAnswer(byte[] data, string contentType) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = new ByteArrayContent(data);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = content });
        }
    }
}
