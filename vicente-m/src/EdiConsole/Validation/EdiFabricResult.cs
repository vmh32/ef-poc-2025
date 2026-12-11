using EdiConsole.Domain.Tracking;

namespace EdiConsole.Validation;

/// <summary>
/// What EdiFabric's <c>IsValid</c> said about one transaction set: its issues, and what our rules need to know before
/// they run on it.
/// </summary>
/// <param name="Issues">One row per error <c>IsValid</c> reported; or, when it threw, the one NotValidated issue.</param>
/// <param name="Validated">False when <c>IsValid</c> threw instead of reporting: our rules don't run then.</param>
/// <param name="StructuralError">
/// Whether <c>IsValid</c> found a segment or loop out of place, other than a missing one: the tree may then hold data
/// under the wrong claim, so the gate skips the rules that compare values.
/// </param>
/// <param name="ReportedMissing">
/// What <c>IsValid</c> reported missing, as labels: the loop, then what's missing in it. A segment, such as "2300 HI"
/// (a claim's HI); a whole loop, by its ID, such as "2000B 2010BA" (the subscriber's name loop); or, outside any loop,
/// the name alone, such as "BHT" or "1000A".
/// </param>
public sealed record EdiFabricResult(
    IReadOnlyList<ValidationIssue> Issues,
    bool Validated,
    bool StructuralError,
    IReadOnlySet<string> ReportedMissing);
