using EdiConsole.Domain.Tracking;

namespace EdiConsole.Validation.Transactions;

/// <summary>
/// Runs our rules on one 837P transaction, after <c>IsValid</c>: one walk through it, with a scope at each level and
/// the rules registered for that level (from DI).
/// </summary>
/// <remarks>
/// <code>
/// the transaction                      → TransactionScope
///  └─ each billing provider (2000A)    → BillingProviderScope
///      └─ each subscriber (2000B)      → SubscriberScope
///          └─ each claim (2300)        → ClaimScope: under the subscriber, or under a dependent (2000C)
///              └─ each line (2400)     → ServiceLineScope
/// </code>
/// <para>
/// A rule never loops over the transaction: it gets one scope, and climbs through its shortcuts (<c>scope.Claim</c>)
/// when it needs a level above. The walk visits in file order, and every rule runs on every scope of its level: all
/// issues are returned, so the sender gets the whole list at once.
/// </para>
/// <para>
/// Which rules run is decided once per transaction, before the walk: a rule's SNIP level must be reached, and the gate
/// skips the rules that compare values when <c>IsValid</c> found a structural error
/// (<see cref="IValidationRule{TScope}.SkipOnStructuralError"/>).
/// </para>
/// </remarks>
public sealed class TransactionWalk(
    IEnumerable<IValidationRule<TransactionScope>> transactionRules,
    IEnumerable<IValidationRule<BillingProviderScope>> billingProviderRules,
    IEnumerable<IValidationRule<SubscriberScope>> subscriberRules,
    IEnumerable<IValidationRule<ClaimScope>> claimRules,
    IEnumerable<IValidationRule<ServiceLineScope>> serviceLineRules)
{
    /// <summary>Runs the rules that apply, on every scope of their level, and returns their issues in walk order.</summary>
    /// <param name="transaction">The scope the walk starts from.</param>
    /// <param name="snipLevel">The run's SNIP level: a rule runs when its own level is reached.</param>
    /// <param name="structuralError">Whether <c>IsValid</c> found a structural error: closes the gate.</param>
    public IReadOnlyList<ValidationIssue> Run(TransactionScope transaction, byte snipLevel, bool structuralError)
    {
        var issues = new List<ValidationIssue>();
        var forTransaction = Active(transactionRules);              // level and gate: checked once per transaction
        var forBillingProvider = Active(billingProviderRules);
        var forSubscriber = Active(subscriberRules);
        var forClaim = Active(claimRules);
        var forServiceLine = Active(serviceLineRules);

        RunAll(forTransaction, transaction);
        foreach (var loop2000A in transaction.Loop.Loop2000A ?? [])     // a damaged tree can lack any loop
        {
            var billingProvider = new BillingProviderScope(transaction, loop2000A);
            RunAll(forBillingProvider, billingProvider);
            foreach (var loop2000B in loop2000A.Loop2000B ?? [])
            {
                var subscriber = new SubscriberScope(billingProvider, loop2000B);
                RunAll(forSubscriber, subscriber);
                foreach (var claim in ClaimsOf(subscriber))
                {
                    RunAll(forClaim, claim);
                    foreach (var loop2400 in claim.Loop.Loop2400 ?? [])
                        RunAll(forServiceLine, new ServiceLineScope(claim, loop2400));
                }
            }
        }

        return issues;

        IValidationRule<T>[] Active<T>(IEnumerable<IValidationRule<T>> rules) => rules
            .Where(rule => rule.SnipLevel is null || rule.SnipLevel <= snipLevel)          // its SNIP level is reached
            .Where(rule => !(structuralError && rule.SkipOnStructuralError))               // and the gate lets it through
            .ToArray();

        void RunAll<T>(IValidationRule<T>[] rules, T scope)
        {
            foreach (var rule in rules)
                issues.AddRange(rule.Check(scope));
        }
    }

    // A subscriber's claims, in file order: the subscriber's own (2300 under 2000B), then each dependent's (under 2000C).
    private static IEnumerable<ClaimScope> ClaimsOf(SubscriberScope subscriber)
    {
        foreach (var loop2300 in subscriber.Loop.Loop2300 ?? [])
            yield return new ClaimScope(subscriber, Patient: null, loop2300);
        foreach (var loop2000C in subscriber.Loop.Loop2000C ?? [])
            foreach (var loop2300 in loop2000C.Loop2300 ?? [])
                yield return new ClaimScope(subscriber, loop2000C, loop2300);
    }
}
