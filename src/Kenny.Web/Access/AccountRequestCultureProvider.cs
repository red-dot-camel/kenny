using Kenny.Core.Access;
using Microsoft.AspNetCore.Localization;

namespace Kenny.Web.Access;

/// <summary>Uses the language stored in the signed-in account; anonymous requests keep the default English culture.</summary>
public sealed class AccountRequestCultureProvider : RequestCultureProvider
{
    public override Task<ProviderCultureResult?> DetermineProviderCultureResult(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var language = KennyClaims.Language(httpContext.User);
        return Task.FromResult(language is null
            ? null
            : new ProviderCultureResult(language, language));
    }
}
