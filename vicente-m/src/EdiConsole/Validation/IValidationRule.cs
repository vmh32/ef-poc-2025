using EdiConsole.Domain.Tracking;

namespace EdiConsole.Validation;

/// <summary>
/// One of our checks. Its type argument is its scope: the level of the file it checks, such as a group
/// (<see cref="Envelope.GroupScope"/>) or a claim (<see cref="Transactions.ClaimScope"/>). A walk runs it once for each
/// scope of that type, so a rule never loops over the file itself.
/// </summary>
/// <typeparam name="TScope">The level it checks, e.g. <see cref="Transactions.SubscriberScope"/>.</typeparam>
public interface IValidationRule<in TScope>
{
    /// <summary>The SNIP level, 1–7, from which the rule runs. Null for a policy rule, which runs at every level.</summary>
    byte? SnipLevel { get; }

    /// <summary>
    /// Whether the gate skips this rule when <c>IsValid</c> found a structural error in the transaction, such as a
    /// segment out of place: the tree may then hold data under the wrong claim, and a rule comparing values would read
    /// it. True by default. A rule that checks one value against a list returns false: a code is right or wrong
    /// whatever else is broken. Envelope rules run before <c>IsValid</c>, so the gate doesn't apply to them.
    /// </summary>
    bool SkipOnStructuralError => true;

    /// <summary>Checks one scope. Returns no issues when everything is right, or when there's nothing to judge.</summary>
    IEnumerable<ValidationIssue> Check(TScope scope);
}
