using EdiFabric.Templates.Hipaa5010;

namespace EdiConsole.Validation.Transactions;

/// <summary>One billing provider (loop 2000A) and everything under it.</summary>
/// <param name="Parent">The transaction it's in.</param>
/// <param name="Loop">The 2000A loop.</param>
public sealed record BillingProviderScope(TransactionScope Parent, Loop_2000A_837P Loop) : IScope
{
    /// <summary>The transaction it's in: a shortcut to <see cref="Parent"/>.</summary>
    public TransactionScope Transaction => Parent;
}
