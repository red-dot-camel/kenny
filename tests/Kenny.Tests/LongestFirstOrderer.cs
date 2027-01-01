using Xunit.Sdk;
using Xunit.v3;

[assembly: TestCollectionOrderer(typeof(Kenny.Tests.LongestFirstOrderer))]

namespace Kenny.Tests;

/// <summary>
/// Starts the test classes that take longest first. Classes run in parallel but their tests run one after another,
/// so a long class that starts late decides the run time. The list only affects speed, never which tests run.
/// </summary>
public sealed class LongestFirstOrderer : ITestCollectionOrderer
{
    // Roughly the classes that take longest; see docs/testing/verification.md#test-profiles before adding one.
    static readonly string[] s_longest =
    [
        "JobProcessingTests", "JobProcessingAnalysisTests", "JobProcessingFeederTests", "ArchiveRestoreTests", "PageEnhancerTests",
        "JobFlowTests", "HouseholdSearchTests", "JobRunnerTests", "ArchiveExportTests", "ArchiveRoundTripTests",
        "PaperlessImportEnricherTests", "AccessTests", "DevelopmentResetTests",
    ];

    public IReadOnlyCollection<TTestCollection> OrderTestCollections<TTestCollection>(IReadOnlyCollection<TTestCollection> testCollections)
        where TTestCollection : ITestCollection =>
        [.. testCollections.OrderBy(collection => Rank(collection.TestCollectionDisplayName))];

    static int Rank(string displayName)
    {
        var index = Array.FindIndex(s_longest, name => displayName.EndsWith("." + name, StringComparison.Ordinal));
        return index < 0 ? int.MaxValue : index;
    }
}
