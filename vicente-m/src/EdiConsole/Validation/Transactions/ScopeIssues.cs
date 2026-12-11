using EdiConsole.Domain.Tracking;

namespace EdiConsole.Validation.Transactions;

/// <summary>
/// How a rule builds its issues. An issue points at its segment the way <c>IsValid</c> points at its errors: the
/// segment's ID, its position in the transaction (ST = 1), its loop and the element. It also names its transaction set
/// (ST02) and, in a claim or one of its lines, the claim (CLM01). The rule passes the segment object; the rest comes
/// from the scope.
/// </summary>
/// <remarks>
/// The message may be sent to the submitter, so a rule writes it in X12 terms (docs/ValidationIssue-Design.md).
/// </remarks>
public static class ScopeIssues
{
    /// <summary>
    /// An issue about a segment that is there, such as "SV107-2: points to diagnosis 3, which the claim doesn't have.".
    /// </summary>
    /// <param name="scope">Where the rule found it.</param>
    /// <param name="segment">The segment object, from the scope's tree: its ID, position and loop come from the index.</param>
    /// <param name="element">The element's position in the segment, e.g. 7 for SV107.</param>
    /// <param name="code">The issue's code, e.g. InvalidDiagnosisPointer.</param>
    /// <param name="message">What's wrong; the location ("SV107-2") is put in front of it.</param>
    /// <param name="component">The component's position in a composite element, e.g. 2 for SV107-2; 0 for none.</param>
    public static ValidationIssue Issue(this IScope scope, object segment, int element, string code, string message,
        int component = 0)
    {
        var (id, position, loop) = scope.Transaction.Segments[segment];
        var location = component > 0 ? $"{id}{element:00}-{component}" : $"{id}{element:00}";
        return new ValidationIssue
        {
            TransactionSetControlNumber = TransactionSetControlNumber(scope),
            PatientControlNumber = scope.PatientControlNumber,
            Segment = id,
            SegmentPosition = position,
            LoopId = loop.Length > 0 ? loop : null,
            ElementPosition = element,
            Code = code,
            Message = $"{location}: {message}",
        };
    }

    /// <summary>
    /// An issue about a segment that isn't there. Its position is the one right after the segment it follows, as
    /// <c>IsValid</c> gives a missing segment: a claim's HI is 22 when its CLM is 21.
    /// </summary>
    /// <param name="scope">Where the rule found it.</param>
    /// <param name="segmentId">The missing segment's ID, e.g. DMG.</param>
    /// <param name="loopId">The loop it's missing from, e.g. 2010BA.</param>
    /// <param name="after">The last segment there before it, e.g. the subscriber's N4, N3 or NM1 for a DMG.</param>
    /// <param name="code">The issue's code.</param>
    /// <param name="message">What's wrong.</param>
    public static ValidationIssue Missing(this IScope scope, string segmentId, string loopId, object after,
        string code, string message) => new()
    {
        TransactionSetControlNumber = TransactionSetControlNumber(scope),
        PatientControlNumber = scope.PatientControlNumber,
        Segment = segmentId,
        SegmentPosition = scope.Transaction.Segments[after].Position + 1,
        LoopId = loopId,
        Code = code,
        Message = message,
    };

    private static string? TransactionSetControlNumber(IScope scope) =>
        scope.Transaction.Loop.ST?.TransactionSetControlNumber_02;
}
