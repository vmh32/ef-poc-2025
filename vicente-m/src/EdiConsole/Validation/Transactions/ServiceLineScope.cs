using EdiFabric.Templates.Hipaa5010;

namespace EdiConsole.Validation.Transactions;

/// <summary>One service line (loop 2400) of a claim.</summary>
/// <param name="Parent">The claim it belongs to.</param>
/// <param name="Loop">The 2400 loop.</param>
public sealed record ServiceLineScope(ClaimScope Parent, Loop_2400_837P Loop) : IScope
{
    /// <summary>The claim it belongs to: a shortcut to <see cref="Parent"/>.</summary>
    public ClaimScope Claim => Parent;

    /// <summary>The subscriber the claim is under.</summary>
    public SubscriberScope Subscriber => Parent.Subscriber;

    /// <summary>The transaction it's in.</summary>
    public TransactionScope Transaction => Parent.Transaction;

    /// <summary>Its claim's CLM01.</summary>
    public string? PatientControlNumber => Parent.PatientControlNumber;
}
