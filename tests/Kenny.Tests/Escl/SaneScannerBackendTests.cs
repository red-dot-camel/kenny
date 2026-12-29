using Kenny.Core.Configuration;
using Kenny.Core.Escl;
using Kenny.Core.Ocr;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Kenny.Tests.Escl;

public sealed class SaneScannerBackendTests : IDisposable
{
    readonly TempFolder _temp = new();

    [Fact]
    public void Adf_arguments_select_duplex_and_batch_output()
    {
        var scanner = new ScannerOptions
        {
            Name = "HP",
            Url = "http://192.0.2.10",
            EsclRoot = "/eSCL",
            SaneDevice = "escl:HP:test",
        };
        var request = new ScanRequest(InputSource.Feeder, true, ColorMode.Grayscale8, 300);

        var arguments = SaneScannerBackend.Arguments(scanner.SaneDevice!, request);

        Assert.Contains("--device-name=escl:HP:test", arguments);
        Assert.Contains("--source=ADF Duplex", arguments);
        Assert.Contains("--mode=Gray", arguments);
        Assert.Contains("--resolution=300", arguments);
        Assert.Contains("--batch=page-%03d.png", arguments);
        Assert.DoesNotContain("--batch-count=1", arguments);
    }

    [Fact]
    public async Task Completed_batch_is_delivered_in_page_order()
    {
        if (!OperatingSystem.IsLinux())
            return;
        Assert.SkipUnless(Tools.Has("sh"), "Needs sh.");
        var command = Path.Combine(_temp.Path, "scanimage");
        await File.WriteAllTextAsync(command, """
            #!/bin/sh
            if [ "$1" = "--list-devices" ]; then
                printf 'e123:kenny-scanner\n'
                exit 0
            fi
            printf first > page-001.png
            sleep 0.3
            printf second > page-002.png
            touch finished
            """, TestContext.Current.CancellationToken);
        File.SetUnixFileMode(command, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var options = new KennyOptions();
        options.Sane.Command = command;
        var backend = new SaneScannerBackend(
            new ExternalTool(NullLogger<ExternalTool>.Instance),
            new Monitor(options),
            NullLogger<SaneScannerBackend>.Instance);
        var received = new List<(string Type, byte[] Data)>();
        var firstBeforeProcessEnd = false;
        var work = Path.Combine(_temp.Path, "job");

        var outcome = await backend.RunAsync(
            new ScannerOptions { Name = "Test", Url = "http://192.0.2.10" },
            new ScanRequest(InputSource.Feeder, false, ColorMode.RGB24, 300),
            work,
            (page, _) =>
            {
                received.Add((page.ContentType!, page.Data!));
                if (received.Count == 1 && !File.Exists(Path.Combine(work, "finished")))
                    firstBeforeProcessEnd = true;
                return Task.CompletedTask;
            },
            TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded);
        Assert.Equal(2, outcome.Pages);
        Assert.Equal(["image/png", "image/png"], received.Select(page => page.Type));
        Assert.Equal(["first", "second"], received.Select(page => System.Text.Encoding.UTF8.GetString(page.Data)));
        Assert.True(firstBeforeProcessEnd);
    }

    public void Dispose() => _temp.Dispose();

    sealed class Monitor(KennyOptions value) : IOptionsMonitor<KennyOptions>
    {
        public KennyOptions CurrentValue => value;
        public KennyOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<KennyOptions, string?> listener) => null;
    }
}
