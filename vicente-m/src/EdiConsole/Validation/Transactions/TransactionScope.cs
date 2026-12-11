using EdiFabric.Core.Model.Edi.X12;
using EdiFabric.Templates.Hipaa5010;

namespace EdiConsole.Validation.Transactions;

/// <summary>
/// One 837P transaction set (ST…SE), where the walk starts. It also carries what every rule below may need about the
/// whole transaction.
/// </summary>
/// <param name="Loop">The transaction.</param>
/// <param name="Isa">The header of the interchange it's in, for rules about who sent it.</param>
/// <param name="Gs">The header of its functional group.</param>
/// <param name="ReportedMissing">
/// What <c>IsValid</c> reported missing in this transaction, as labels: the loop, then what's missing in it. A segment
/// gives "2300 HI" (a claim's HI). A whole loop gives one label, its ID in its parent loop, such as "2000B 2010BA" (the
/// subscriber's name loop), and none for its segments. Outside any loop, the name alone: "BHT", "1000A". A rule that
/// compares against a segment checks here, for the segment and for its loop, before reporting what its absence causes.
/// Empty at SNIP 1, where <c>IsValid</c> reports nothing missing.
/// </param>
/// <param name="Segments">Every segment of the transaction, numbered as <c>IsValid</c> numbers them.</param>
public sealed record TransactionScope(
    TS837P Loop,
    ISA Isa,
    GS Gs,
    IReadOnlySet<string> ReportedMissing,
    SegmentIndex Segments) : IScope
{
    /// <summary>Itself: the transaction scope is the top.</summary>
    public TransactionScope Transaction => this;
}
