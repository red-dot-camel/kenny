using Kenny.Core.Configuration;
using Microsoft.Extensions.AI;

namespace Kenny.Core.Ai;

static class AiChatOptions
{
    public static ChatOptions Prepare(ChatOptions? requested, AiOptions settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var options = requested?.Clone() ?? new ChatOptions();
        if (settings.SupportsTemperature)
            options.Temperature ??= (float)settings.Temperature;
        else
            options.Temperature = null;
        if (!settings.SupportsJsonObject && options.ResponseFormat is ChatResponseFormatJson)
            options.ResponseFormat = null;
        if (settings.SupportsReasoningEffort)
            options.Reasoning = new ReasoningOptions { Effort = ReasoningEffort.High };
        else
            options.Reasoning = null;
        return options;
    }
}
