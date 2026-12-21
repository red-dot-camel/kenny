using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Kenny.Core.Configuration;

/// <summary>
/// Applies Kenny's startup logging level to every logging category.
/// </summary>
public static class LoggingConfiguration
{
    public const string Section = "Kenny:Logging";
    public const string VariableName = "Kenny__Logging__Level";

    public static LogLevel Resolve(IConfiguration configuration)
    {
        var value = configuration[$"{Section}:Level"];
        if (string.IsNullOrWhiteSpace(value))
            return LogLevel.Information;

        if (value.Equals("Trace", StringComparison.OrdinalIgnoreCase))
            return LogLevel.Trace;
        if (value.Equals("Debug", StringComparison.OrdinalIgnoreCase))
            return LogLevel.Debug;
        if (value.Equals("Information", StringComparison.OrdinalIgnoreCase))
            return LogLevel.Information;
        if (value.Equals("Warning", StringComparison.OrdinalIgnoreCase))
            return LogLevel.Warning;
        if (value.Equals("Error", StringComparison.OrdinalIgnoreCase))
            return LogLevel.Error;
        if (value.Equals("Critical", StringComparison.OrdinalIgnoreCase))
            return LogLevel.Critical;
        if (value.Equals("None", StringComparison.OrdinalIgnoreCase))
            return LogLevel.None;

        throw new InvalidOperationException(
            $"Invalid Kenny logging level '{value}'. Use Trace, Debug, Information, Warning, Error, Critical or None. The environment variable is {VariableName}.");
    }

    public static void Apply(ILoggingBuilder logging, IConfiguration configuration)
    {
        var level = Resolve(configuration);
        logging.SetMinimumLevel(level);
        logging.AddFilter((_, eventLevel) => eventLevel >= level);
    }
}
