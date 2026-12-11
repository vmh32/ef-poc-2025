using EdiConsole.Domain.Tracking;
using EdiFabric.Core.Model.Edi.X12;
using EdiFabric.Templates.Hipaa5010;

namespace EdiConsole.Validation;

/// <summary>
/// Checks one 837P transaction at a given SNIP level.
/// </summary>
public interface ITransactionValidator
{
    /// <summary>
    /// Validates the whole transaction at <paramref name="snipLevel"/>. An empty list means the transaction is valid.
    /// </summary>
    /// <param name="transaction">The transaction set, ST…SE.</param>
    /// <param name="isa">The interchange it came in, for the rules that check who sent it.</param>
    /// <param name="gs">Its functional group.</param>
    /// <param name="snipLevel">The run's SNIP level.</param>
    IReadOnlyList<ValidationIssue> Validate(TS837P transaction, ISA isa, GS gs, byte snipLevel);
}
