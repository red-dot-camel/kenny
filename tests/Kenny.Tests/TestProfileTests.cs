using System.Reflection;

namespace Kenny.Tests;

/// <summary>
/// The Full profile runs everything except <c>Run=Manual</c>, and the Essential profile everything except <c>Profile=Extended</c>.
/// A test can therefore fall outside both only by being manual or explicit, and this list makes that a reviewed decision.
/// </summary>
public sealed class TestProfileTests
{
    static readonly string[] s_manual =
    [
        "Kenny.Tests.Data.CorrespondentPerformanceTests.Several_thousand_correspondents_keep_resolution_and_detection_bounded",
        "Kenny.Tests.Live.LiveMistralTests",
        "Kenny.Tests.Live.LiveOpenAiCompatibleTests",
        "Kenny.Tests.Search.ResearchBenchmarkData.Fill",
        "Kenny.Tests.Search.SearchBenchmark.Measure",
        "Kenny.Tests.Transfer.ArchiveCompatibilityTests.Write_a_reference_archive",
    ];

    static IEnumerable<MethodInfo> TestMethods() =>
        typeof(TestProfileTests).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.GetCustomAttributes<FactAttribute>(inherit: true).Any());

    static bool IsManual(ICustomAttributeProvider member) =>
        member.GetCustomAttributes(typeof(TraitAttribute), inherit: true).Cast<TraitAttribute>()
            .Any(trait => trait is { Name: "Run", Value: "Manual" });

    [Fact]
    public void Only_manual_and_explicit_tests_are_outside_the_full_profile()
    {
        var outside = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var method in TestMethods())
        {
            var type = method.DeclaringType!;
            var explicitOnly = method.GetCustomAttributes<FactAttribute>(inherit: true).Any(fact => fact.Explicit);
            if (IsManual(type))
                outside.Add(type.FullName!);
            else if (IsManual(method) || explicitOnly)
                outside.Add($"{type.FullName}.{method.Name}");
        }

        Assert.Equal(s_manual, outside);
    }

    [Fact]
    public void Profile_is_set_only_through_the_extended_attribute()
    {
        var misused = typeof(TestProfileTests).Assembly.GetTypes()
            .SelectMany(type => type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Append(type))
            .Where(member => member.GetCustomAttributes<TraitAttribute>(inherit: true).Any(trait => trait.Name == ExtendedAttribute.Name))
            .Select(member => $"{member.DeclaringType?.FullName}.{member.Name}")
            .ToList();

        Assert.Empty(misused);
    }
}
