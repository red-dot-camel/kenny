using Kenny.Core.Access;
using Kenny.Core.Archive;
using Kenny.Core.Documents;
using Kenny.Web.Access;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Kenny.Web.Endpoints;

/// <summary>Serves archive files only after the same document access check used by the archive reader.</summary>
public static class ArchiveEndpoints
{
    public static IEndpointRouteBuilder MapArchiveEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/archive/{id:guid}/assets/{assetId:guid}",
            async Task<IResult> (Guid id, Guid assetId, HttpContext context, DocumentReader reader,
                ArchiveBlobStore blobs, CancellationToken cancellationToken) =>
            {
                var caller = KennyClaims.SignedIn(context.User);
                if (caller is null)
                    return Results.NotFound();
                var document = await reader.GetAsync(id, caller, cancellationToken).ConfigureAwait(false);
                var asset = document?.Assets.SingleOrDefault(a => a.Id == assetId);
                if (asset is null)
                    return Results.NotFound();
                var stream = asset.Kind switch
                {
                    DocumentAssetKind.Original => await blobs.OpenOriginalAsync(asset.Sha256, cancellationToken).ConfigureAwait(false),
                    DocumentAssetKind.ArchivePdf or DocumentAssetKind.Preview =>
                        await blobs.OpenDerivativeAsync(asset.Sha256, cancellationToken).ConfigureAwait(false),
                    _ => throw new InvalidDataException("Unknown archive asset kind."),
                };
                context.Response.Headers.CacheControl = "private, no-store";
                return Results.Stream(stream, asset.MediaType, enableRangeProcessing: true);
            });
        return app;
    }
}
