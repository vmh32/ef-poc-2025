using EdiFabric.Templates.Hipaa5010;

namespace EdiConsole.Validation.Transactions;

/// <summary>One subscriber (loop 2000B), with their claims and their dependents' claims.</summary>
/// <param name="Parent">The billing provider it's under.</param>
/// <param name="Loop">The 2000B loop.</param>
public sealed record SubscriberScope(BillingProviderScope Parent, Loop_2000B_837P Loop) : IScope
{
    /// <summary>The billing provider it's under: a shortcut to <see cref="Parent"/>.</summary>
    public BillingProviderScope BillingProvider => Parent;

    /// <summary>The transaction it's in.</summary>
    public TransactionScope Transaction => Parent.Transaction;
}
