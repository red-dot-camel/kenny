using System.Globalization;
using Kenny.Core.Help;

namespace Kenny.Web.Endpoints;

static class HelpEndpoints
{
    /// <summary>The body of a help topic as an HTML fragment for the contextual help dialog. Signed-in users only.</summary>
    public static void MapHelpEndpoints(this IEndpointRouteBuilder app) =>
        app.MapGet("/help-content/{id}", (string id, HelpCatalog catalog, HttpContext http) =>
        {
            var topic = catalog.Find(id, CultureInfo.CurrentUICulture);
            if (topic is null)
            {
                return Results.NotFound();
            }

            http.Response.Headers.CacheControl = "no-store";
            return Results.Content(HelpMarkdown.ToHtml(topic.Body), "text/html; charset=utf-8");
        });
}
