using EdiFabric.Templates.Hipaa5010;

namespace EdiConsole.Validation.Transactions;

/// <summary>
/// One claim (loop 2300). A claim sits under its subscriber (2000B) when the subscriber is the patient, or under a
/// dependent (2000C) otherwise; the walk visits both, and <see cref="Patient"/> tells them apart.
/// </summary>
/// <param name="Parent">The subscriber it's under, directly or through a dependent.</param>
/// <param name="Patient">The dependent (2000C) the claim is for; null when the subscriber is the patient.</param>
/// <param name="Loop">The 2300 loop.</param>
public sealed record ClaimScope(SubscriberScope Parent, Loop_2000C_837P? Patient, Loop_2300_837P Loop) : IScope
{
    /// <summary>The subscriber it's under: a shortcut to <see cref="Parent"/>.</summary>
    public SubscriberScope Subscriber => Parent;

    /// <summary>The transaction it's in.</summary>
    public TransactionScope Transaction => Parent.Transaction;

    /// <summary>Its CLM01, which every issue found in the claim or its lines carries.</summary>
    public string? PatientControlNumber => Loop.CLM_ClaimInformation?.PatientControlNumber_01;
}
