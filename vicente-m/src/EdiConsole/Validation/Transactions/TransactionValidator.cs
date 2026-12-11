using EdiConsole.Domain.Tracking;
using EdiFabric.Core.Model.Edi.X12;
using EdiFabric.Templates.Hipaa5010;

namespace EdiConsole.Validation.Transactions;

/// <summary>
/// Validates one 837P transaction set: EdiFabric's <c>IsValid</c> first, then our rules, in one walk through it.
/// </summary>
/// <remarks>
/// <para>
/// <c>IsValid</c>'s result decides how our rules run:
/// </para>
/// <list type="bullet">
/// <item>if it threw, our rules don't run: the transaction set has its one NotValidated issue, and its tree can't be
/// trusted;</item>
/// <item>a structural error closes the gate (<see cref="IValidationRule{TScope}.SkipOnStructuralError"/>);</item>
/// <item>the segments it reported missing reach the rules through <see cref="TransactionScope.ReportedMissing"/>.</item>
/// </list>
/// <para>
/// EdiFabric validates SNIP 1–4, so above 4 <c>IsValid</c> runs at 4 and our rules take the run's level. The issues
/// come back in that order: EdiFabric's, then ours, in walk order.
/// </para>
/// </remarks>
public sealed class TransactionValidator(EdiFabricValidator ediFabric, TransactionWalk walk) : ITransactionValidator
{
    private const byte HighestEdiFabricLevel = 4;

    public IReadOnlyList<ValidationIssue> Validate(TS837P transaction, ISA isa, GS gs, byte snipLevel)
    {
        var result = ediFabric.Validate(transaction, Math.Min(snipLevel, HighestEdiFabricLevel));
        if (!result.Validated)
            return result.Issues;

        var scope = new TransactionScope(transaction, isa, gs, result.ReportedMissing, new SegmentIndex(transaction));
        return [.. result.Issues, .. walk.Run(scope, snipLevel, result.StructuralError)];
    }
}
