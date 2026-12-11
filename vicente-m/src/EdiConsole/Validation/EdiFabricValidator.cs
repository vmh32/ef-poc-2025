using EdiConsole.Domain.Tracking;
using EdiFabric.Core.ErrorCodes;
using EdiFabric.Core.Model.Edi;
using EdiFabric.Core.Model.Edi.ErrorContexts;
using EdiFabric.Templates.Hipaa5010;
using Microsoft.Extensions.Logging;

namespace EdiConsole.Validation;

/// <summary>
/// Runs EdiFabric's <c>IsValid</c> on one 837P transaction set, which covers SNIP levels 1–4, and reads its result for
/// <see cref="Transactions.TransactionValidator"/>: the issues, and what our rules need before they run.
/// </summary>
/// <remarks>
/// <para>
/// EdiFabric reports a tree: the transaction (message-level codes, e.g. SegmentsCountNotMatching), its segments
/// (e.g. PRV at position 22: UnexpectedSegment) and their data elements (e.g. SBR08: InvalidCodeValue).
/// It is flattened into one <see cref="ValidationIssue"/> row per error, keeping the segment, position and loop.
/// </para>
/// <para>
/// The same errors tell our rules how to run. A segment error other than RequiredSegmentMissing is a structural error
/// (<see cref="HasStructuralError"/>), which closes the gate. The missing segments are passed on as labels such as
/// "2300 HI", so a rule doesn't report what <c>IsValid</c> already has.
/// </para>
/// <para>
/// Parse errors found while reading (an 837P with <c>HasErrors</c>) are reported here too: <c>IsValid</c> includes them.
/// </para>
/// <para>
/// Scope: one transaction, ST through SE (including SE01 and SE02 = ST02). It never sees the envelope around it
/// (ISA, GS, GE, IEA): <see cref="Envelope.EnvelopeValidator"/> judges that, before any transaction set.
/// </para>
/// <para>
/// <c>IsValid</c> can throw instead of reporting errors: at SNIP 3 and 4, on a claim with no service lines
/// (see the tests' <c>InterestingThingsAboutEdiFabric/IsValidThrowsTests</c>). The transaction set then gets one
/// <see cref="NotValidatedCode"/> issue, so its file is rejected instead of failing, and a Warning carries the stack
/// trace. The issue may be sent to the submitter, so it says only what happened to their transaction set; what
/// failed inside EdiFabric stays in the log.
/// </para>
/// </remarks>
public sealed class EdiFabricValidator(ILogger<EdiFabricValidator> logger)
{
    /// <summary>The code of the issue stored when <c>IsValid</c> throws.</summary>
    public const string NotValidatedCode = "NotValidated";

    private static readonly IReadOnlySet<string> NoneMissing = new HashSet<string>();

    /// <summary>Runs <c>IsValid</c> at <paramref name="snipLevel"/>, 1–4.</summary>
    public EdiFabricResult Validate(TS837P transaction, byte snipLevel)
    {
        var settings = new ValidationSettings { ValidationLevel = ToValidationLevel(snipLevel) };
        var st02 = transaction.ST?.TransactionSetControlNumber_02;

        bool valid;
        MessageErrorContext result;
        try
        {
            valid = transaction.IsValid(out result, settings);
        }
        catch (Exception ex)                                    // EdiFabric's own failure, not a finding about the data
        {
            logger.ValidatorFailed(ex, st02, snipLevel);
            return new EdiFabricResult([NotValidated(st02)], Validated: false, StructuralError: false, ReportedMissing: NoneMissing);
        }

        if (valid)
            return new EdiFabricResult([], Validated: true, StructuralError: false, ReportedMissing: NoneMissing);

        return new EdiFabricResult(ToIssues(result, st02 ?? result.ControlNumber), Validated: true,
            HasStructuralError(result), ReportedMissing(result));
    }

    /// <summary>
    /// Whether <c>IsValid</c> found a structural error: any segment error but RequiredSegmentMissing, such as
    /// UnexpectedSegment or LoopExceedsMaximumUse. Element errors (a wrong value) and the trailer's (SE01, SE02) leave
    /// the tree as it should be, so they don't count.
    /// </summary>
    /// <remarks>
    /// A missing segment, or a whole loop missing (also reported as RequiredSegmentMissing), doesn't count either: the
    /// rules check <see cref="EdiFabricResult.ReportedMissing"/> instead, so every other claim is still checked. Any segment
    /// code a later EdiFabric adds closes the gate, the cautious side: the transaction set is rejected for it anyway.
    /// </remarks>
    public static bool HasStructuralError(MessageErrorContext result) =>
        result.Errors.Any(segment => segment.Codes.Any(code => code != SegmentErrorCode.RequiredSegmentMissing));

    // What IsValid reported missing, from SNIP 2 (the tests' InterestingThingsAboutEdiFabric/MissingSegmentTests), as
    // labels: its errors name the loop, not the claim. A whole loop missing comes as the loop's ID in its parent's loop.
    private static IReadOnlySet<string> ReportedMissing(MessageErrorContext result) => result.Errors
        .Where(segment => segment.Codes.Contains(SegmentErrorCode.RequiredSegmentMissing))
        .Select(segment => string.IsNullOrEmpty(segment.LoopId) ? segment.Name : $"{segment.LoopId} {segment.Name}")
        .ToHashSet();

    private static ValidationIssue NotValidated(string? st02) => new()
    {
        TransactionSetControlNumber = st02,
        Code = NotValidatedCode,
        Message = $"Transaction set {st02} couldn't be validated.",
    };

    private static ValidationLevel ToValidationLevel(byte snipLevel) => snipLevel switch
    {
        1 => ValidationLevel.SyntaxOnly_SNIP1,          // integrity: valid X12 (structure, data types, lengths)
        2 => ValidationLevel.LimitsAndCodes_SNIP2,      // requirements: the 837P guide's usage, code values, repeats
        3 => ValidationLevel.Balancing_SNIP3,           // balancing: totals add up (e.g. CLM02 = Σ SV102)
        4 => ValidationLevel.InterSegment_SNIP4,        // situational: "required when..." rules across segments
        _ => throw new ArgumentOutOfRangeException(nameof(snipLevel), snipLevel,
            "EdiFabric validates SNIP levels 1–4; levels 5–7 are our own rules (Phase 3)."),
    };

    private static List<ValidationIssue> ToIssues(MessageErrorContext result, string? controlNumber)
    {
        var issues = new List<ValidationIssue>();

        // Transaction level. 
        // MessageWithErrors is only EdiFabric's "this message has errors" summary:
        // storing it would duplicate the real rows below.
        foreach (var code in result.Codes.Where(c => c != MessageErrorCode.MessageWithErrors))
        {
            issues.Add(new ValidationIssue
            {
                TransactionSetControlNumber = controlNumber,
                Code = code.ToString(),
                Message = $"Transaction set {controlNumber}: {code}.",
            });
        }

        // Segment level.
        foreach (var segment in result.Errors)
        {
            // An unexpected segment belongs to no loop: EdiFabric gives "", but we store it as null to standardize.
            var loopId = string.IsNullOrEmpty(segment.LoopId) ? null : segment.LoopId;

            // Segment level, e.g. PRV at position 22: UnexpectedSegment.
            foreach (var code in segment.Codes)
            {
                issues.Add(new ValidationIssue
                {
                    TransactionSetControlNumber = controlNumber,
                    Segment = segment.Name,
                    SegmentPosition = segment.Position,
                    LoopId = loopId,
                    Code = code.ToString(),
                    // EdiFabric's message can be null OR empty: both get our fallback (?? would only catch null).
                    Message = string.IsNullOrWhiteSpace(segment.Message) ? $"{segment.Name}: {code}." : segment.Message,
                });
            }

            // Element level, e.g. SBR08: InvalidCodeValue. ValidationIssue has no component column,
            // so the full X12 location (with the component, e.g. CLM05-3) goes in the message.
            foreach (var element in segment.Errors)
            {
                var location = element.ComponentPosition > 0
                    ? $"{segment.Name}{element.Position:00}-{element.ComponentPosition}"
                    : $"{segment.Name}{element.Position:00}";
                var detail = string.IsNullOrWhiteSpace(element.Message) ? element.Code.ToString() : element.Message.Trim();

                issues.Add(new ValidationIssue
                {
                    TransactionSetControlNumber = controlNumber,
                    Segment = segment.Name,
                    SegmentPosition = segment.Position,
                    LoopId = loopId,
                    ElementPosition = element.Position,
                    Code = element.Code.ToString(),
                    Message = $"{location} (data element {element.Name}): {detail}",
                });
            }
        }

        return issues;
    }
}
