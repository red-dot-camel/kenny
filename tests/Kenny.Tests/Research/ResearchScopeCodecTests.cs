using Kenny.Core.Documents;
using Kenny.Core.Research;
using Kenny.Web.Research;

namespace Kenny.Tests.Research;

public sealed class ResearchScopeCodecTests
{
    [Fact]
    public void Url_scope_round_trips_filters_selection_and_sort_without_content()
    {
        var selected = Guid.NewGuid();
        var scope = new ResearchScope(
            new DocumentSearchRequest
            {
                Text = "synthetic invoice",
                CorrespondentId = 4,
                TypeId = 8,
                TagIds = [2, 9],
                FromDate = new(2026, 1, 1),
                ThroughDate = new(2026, 12, 31),
                NumericRanges = [new(3, 10.5m, 20m, "EUR")],
                Sort = DocumentSearchSort.Oldest,
                Limit = 25,
            },
            [selected]);

        var encoded = ResearchScopeCodec.Encode(scope);
        var decoded = ResearchScopeCodec.Decode(encoded);

        Assert.Equal(scope.Search.Text, decoded.Search.Text);
        Assert.Equal(scope.Search.CorrespondentId, decoded.Search.CorrespondentId);
        Assert.Equal(scope.Search.TypeId, decoded.Search.TypeId);
        Assert.Equal(scope.Search.TagIds, decoded.Search.TagIds);
        Assert.Equal(scope.Search.FromDate, decoded.Search.FromDate);
        Assert.Equal(scope.Search.ThroughDate, decoded.Search.ThroughDate);
        Assert.Equal(scope.Search.NumericRanges, decoded.Search.NumericRanges);
        Assert.Equal(scope.Search.Sort, decoded.Search.Sort);
        Assert.Equal(scope.SelectedDocumentIds, decoded.SelectedDocumentIds);
        Assert.DoesNotContain("synthetic invoice", encoded, StringComparison.Ordinal);
        Assert.DoesNotContain("EUR 10.5", encoded, StringComparison.Ordinal);
    }
}
