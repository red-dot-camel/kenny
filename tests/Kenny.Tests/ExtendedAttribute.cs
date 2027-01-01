using Xunit.v3;

namespace Kenny.Tests;

/// <summary>
/// Moves a test class or method from the Essential to the Full test profile (<c>Profile=Extended</c>).
/// A test without it is Essential, so a new test is in both profiles unless someone deliberately classifies it.
/// Keep a cheap representative of the guarantee Essential; extend only what is slow and adds breadth,
/// and state why. See <c>docs/testing/verification.md#test-profiles</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class ExtendedAttribute : Attribute, ITraitAttribute
{
    public const string Name = "Profile";
    public const string Value = "Extended";

    /// <param name="reason">Why this is not in the Essential profile, for example "real OCR per test; the smoke test covers the pipeline".</param>
    public ExtendedAttribute(string reason) =>
        Reason = string.IsNullOrWhiteSpace(reason) ? throw new ArgumentException("A reason is required.", nameof(reason)) : reason;

    public string Reason { get; }

    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new(Name, Value)];
}
