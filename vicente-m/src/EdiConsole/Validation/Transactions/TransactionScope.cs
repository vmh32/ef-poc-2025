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
/// The segments <c>IsValid</c> reported missing in this transaction, as labels such as "2300 HI": the loop, then the
/// segment ID. A rule that compares against a segment checks here before reporting what its absence causes. Empty at
/// SNIP 1, where <c>IsValid</c> reports no missing segment.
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
