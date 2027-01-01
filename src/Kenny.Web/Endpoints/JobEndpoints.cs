using Kenny.Core.Jobs;
using Kenny.Web.Access;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Diagnostics;

namespace Kenny.Web.Endpoints;

/// <summary>
/// HTTP endpoints for jobs: starting one from the home page, and serving page images to the job page.
/// All need a signed-in user (the fallback policy in Program.cs); the job records the Paperless username.
/// </summary>
public static class JobEndpoints
{
    public static IEndpointRouteBuilder MapJobEndpoints(this IEndpointRouteBuilder app)
    {
        // A plain form post keeps the home page static. The antiforgery middleware validates the token; a bad one
        // is answered here with 400, because reading the form afterwards would throw and become a 500.
        // Status-code pages stay off: their re-execution would run the failed antiforgery check again and throw.
        app.MapPost("/jobs", async (HttpContext context, JobRunner runner, CancellationToken cancellationToken) =>
        {
            if (context.Features.Get<IAntiforgeryValidationFeature>() is { IsValid: false } || !context.Request.HasFormContentType)
            {
                if (context.Features.Get<IStatusCodePagesFeature>() is { } statusCodePages)
                    statusCodePages.Enabled = false;
                return Results.BadRequest();
            }
            if (context.User.Identity?.Name is not { Length: > 0 } user)
                return Results.Unauthorized();
            var form = await context.Request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
            var start = await runner.StartAsync(user, form["scanner"].ToString(), form["preset"].ToString(), cancellationToken).ConfigureAwait(false);
            return start.JobId is { } id
                ? Results.Redirect($"/jobs/{id}")
                : Results.Redirect($"/home?problem={start.Result}");
        }).WithMetadata(new RequireAntiforgeryTokenAttribute());

        app.MapGet("/continue", async (JobInbox inbox, JobAccess access, HttpContext context, CancellationToken cancellationToken) =>
        {
            var snapshot = await access.FilterAsync(await inbox.GetAsync(cancellationToken).ConfigureAwait(false),
                KennyClaims.SignedIn(context.User), cancellationToken).ConfigureAwait(false);
            return Results.Redirect(snapshot.Next is { } next
                ? $"/jobs/{next.Id}"
                : "/inbox/needs-you");
        });

        app.MapGet("/jobs/{id}/pages/{number:int}", (string id, int number, JobFolders folders,
            JobAccess access, HttpContext context, CancellationToken cancellationToken) =>
            SendJobFileAsync(access, context, id,
                () => OpenFile(folders.Page(id, number)), cancellationToken));

        app.MapGet("/jobs/{id}/thumbnails/{number:int}", (string id, int number, CapturePreviews previews,
            JobAccess access, HttpContext context, CancellationToken cancellationToken) =>
            SendJobFileAsync(access, context, id,
                () => previews.Thumbnail(id, number) is { } image
                    ? (new MemoryStream(image, writable: false), "image/jpeg") : null, cancellationToken));

        app.MapGet("/jobs/{id}/enhanced/{number:int}", (string id, int number, JobFolders folders, JobAccess access,
            HttpContext context, CancellationToken cancellationToken) =>
            JobFileAsync(folders, access, context, id, JobFolders.EnhancedPage(number), cancellationToken));

        app.MapGet("/jobs/{id}/document.pdf", (string id, JobFolders folders, JobAccess access,
            HttpContext context, CancellationToken cancellationToken) =>
            JobFileAsync(folders, access, context, id, JobFolders.DocumentPdf, cancellationToken));

        return app;
    }

    static Task JobFileAsync(JobFolders folders, JobAccess access, HttpContext context, string id, string name,
        CancellationToken cancellationToken) =>
        SendJobFileAsync(access, context, id, () => OpenFile(folders.File(id, name)), cancellationToken);

    static async Task SendJobFileAsync(
        JobAccess access, HttpContext context, string id, Func<(Stream Content, string MediaType)?> file, CancellationToken cancellationToken)
    {
        (Stream Content, string MediaType)? opened = null;
        try
        {
            if (JobFolders.IsValidId(id) && await access.ReadWhileVisibleAsync(id, KennyClaims.SignedIn(context.User), () =>
            {
                opened = file();
                return Task.CompletedTask;
            }, cancellationToken).ConfigureAwait(false) && opened is { } result)
            {
                context.Response.Headers.CacheControl = "private, no-store";
                await Results.Stream(result.Content, result.MediaType).ExecuteAsync(context).ConfigureAwait(false);
                return;
            }
            await Results.NotFound().ExecuteAsync(context).ConfigureAwait(false);
        }
        finally
        {
            if (opened is { } result)
                await result.Content.DisposeAsync().ConfigureAwait(false);
        }
    }

    static (Stream Content, string MediaType)? OpenFile(string? path)
    {
        if (path is null)
            return null;
        try
        {
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            return (stream, ContentType(path));
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    static string ContentType(string file) => Path.GetExtension(file) switch
    {
        ".jpg" => "image/jpeg",
        ".png" => "image/png",
        ".pdf" => "application/pdf",
        _ => "application/octet-stream",
    };
}
