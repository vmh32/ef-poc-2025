namespace EdiConsole.Validation.Transactions;

/// <summary>
/// What every scope inside a transaction gives <see cref="ScopeIssues"/>: the transaction it's in, and the claim, if
/// it's in one. So an issue names its transaction set (ST02) and its claim (CLM01) without the rule passing them.
/// </summary>
public interface IScope
{
    /// <summary>The transaction the scope is in: its ST02, and the positions of its segments.</summary>
    TransactionScope Transaction { get; }

    /// <summary>CLM01 of the claim the scope is in. Null above the claim, as for a subscriber.</summary>
    string? PatientControlNumber => null;
}
