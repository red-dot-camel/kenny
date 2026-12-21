using Kenny.Core.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Kenny.Tests.Configuration;

public sealed class LoggingConfigurationTests
{
    [Theory]
    [InlineData("Trace", LogLevel.Trace)]
    [InlineData("debug", LogLevel.Debug)]
    [InlineData("Information", LogLevel.Information)]
    [InlineData("WARNING", LogLevel.Warning)]
    [InlineData("Error", LogLevel.Error)]
    [InlineData("Critical", LogLevel.Critical)]
    [InlineData("None", LogLevel.None)]
    public void Resolve_accepts_supported_logging_levels(string value, LogLevel expected)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Kenny:Logging:Level"] = value,
            })
            .Build();

        Assert.Equal(expected, LoggingConfiguration.Resolve(configuration));
    }

    [Fact]
    public void Resolve_rejects_unknown_logging_level()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Kenny:Logging:Level"] = "Verbose",
            })
            .Build();

        var error = Assert.Throws<InvalidOperationException>(() => LoggingConfiguration.Resolve(configuration));

        Assert.Contains("Kenny__Logging__Level", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_uses_information_when_level_is_missing()
    {
        var configuration = new ConfigurationBuilder().Build();

        Assert.Equal(LogLevel.Information, LoggingConfiguration.Resolve(configuration));
    }

    [Fact]
    public void Resolve_reads_logging_level_from_environment_variable()
    {
        var previous = Environment.GetEnvironmentVariable(LoggingConfiguration.VariableName);
        Environment.SetEnvironmentVariable(LoggingConfiguration.VariableName, "Warning");
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddEnvironmentVariables()
                .Build();

            Assert.Equal(LogLevel.Warning, LoggingConfiguration.Resolve(configuration));
        }
        finally
        {
            Environment.SetEnvironmentVariable(LoggingConfiguration.VariableName, previous);
        }
    }
}
