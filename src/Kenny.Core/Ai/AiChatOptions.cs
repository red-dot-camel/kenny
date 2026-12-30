using Kenny.Core.Configuration;
using Microsoft.Extensions.AI;

namespace Kenny.Core.Ai;

static class AiChatOptions
{
    public static ChatOptions Prepare(ChatOptions? requested, AiOptions settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var options = requested?.Clone() ?? new ChatOptions();
        var local = settings.Provider == AiProvider.Local;
        if (local)
            options.ModelId = settings.Local.Model;
        if (!local && settings.SupportsTemperature)
            options.Temperature ??= (float)settings.Temperature;
        else
            options.Temperature = null;
        if ((local || !settings.SupportsJsonObject) && options.ResponseFormat is ChatResponseFormatJson)
            options.ResponseFormat = null;
        if (!local && settings.SupportsReasoningEffort)
            options.Reasoning = new ReasoningOptions { Effort = ReasoningEffort.High };
        else
            options.Reasoning = null;
        return options;
    }
}
