using EdiConsole.Tests.Support;
using EdiConsole.Validation;
using EdiFabric.Core.ErrorCodes;
using EdiFabric.Core.Model.Edi.ErrorContexts;
using EdiFabric.Templates.Hipaa5010;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EdiConsole.Tests.Validation;

/// <summary>
/// EdiFabric's <c>IsValid</c> and what we read from its result, on transaction sets built in memory: no file is read,
/// so no EdiFabric operation is spent.
/// </summary>
public sealed class EdiFabricValidatorTests
{
    private readonly EdiFabricValidator _validator = new(NullLogger<EdiFabricValidator>.Instance);

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void When_IsValid_throws_the_transaction_set_gets_one_NotValidated_issue(byte snipLevel)
    {
        var logger = new RecordingLogger<EdiFabricValidator>();

        var result = new EdiFabricValidator(logger).Validate(ClaimWithNoServiceLines(), snipLevel);

        // The issue may be sent to the submitter: it names their transaction set, not EdiFabric or the exception.
        var issue = Assert.Single(result.Issues);
        Assert.Equal(("0001", null, EdiFabricValidator.NotValidatedCode), (issue.TransactionSetControlNumber, issue.Segment, issue.Code));
        Assert.Equal("Transaction set 0001 couldn't be validated.", issue.Message);
        Assert.False(result.Validated);                                              // so our rules won't run

        // The log is ours: a Warning with the SNIP level and the exception, for its stack trace.
        var entry = Assert.Single(logger.Entries);
        Assert.Equal((LogLevel.Warning, 601), (entry.Level, entry.EventId.Id));
        Assert.Equal($"EdiFabric's IsValid failed on transaction set 0001 at SNIP {snipLevel}", entry.Message);
        Assert.IsType<NullReferenceException>(entry.Exception);
    }

    [Theory]
    [InlineData(1, false)]                                     // a missing required loop is reported only from SNIP 2
    [InlineData(2, true)]
    public void Below_SNIP_3_IsValid_reports_on_the_same_transaction_set(byte snipLevel, bool hasIssues)
    {
        var logger = new RecordingLogger<EdiFabricValidator>();

        var result = new EdiFabricValidator(logger).Validate(ClaimWithNoServiceLines(), snipLevel);

        Assert.True(result.Validated);
        Assert.Equal(hasIssues, result.Issues.Count > 0);
        Assert.DoesNotContain(result.Issues, issue => issue.Code == EdiFabricValidator.NotValidatedCode);
        Assert.Empty(logger.Entries);
    }

    [Theory]
    [MemberData(nameof(EverySegmentErrorCode))]
    public void Every_segment_error_but_a_missing_segment_is_structural(SegmentErrorCode code)
    {
        var result = new MessageErrorContext();
        result.Add(new SegmentErrorContext("PRV", 22, "2000A", null, code, "message"));

        Assert.Equal(code != SegmentErrorCode.RequiredSegmentMissing, EdiFabricValidator.HasStructuralError(result));
    }

    [Fact]
    public void Trailer_and_element_errors_are_not_structural()
    {
        var result = new MessageErrorContext();
        result.Add(MessageErrorCode.SegmentsCountNotMatching);                       // SE01: the tree is fine
        result.Add(new SegmentErrorContext("SBR", 5, "2000B", null));                // no segment code: only its elements

        Assert.False(EdiFabricValidator.HasStructuralError(result));
    }

    [Fact]
    public void A_loop_over_its_maximum_is_a_structural_error()
    {
        // The 837P allows 50 service lines per claim (2400): claim A gets 51.
        var tree = InMemory837P.TwoSubscribers();
        tree.Loop2000A[0].Loop2000B[0].Loop2300[0] = InMemory837P.Claim("A", Enumerable.Repeat("1", 51).ToArray());

        var result = _validator.Validate(tree, snipLevel: 2);

        Assert.True(result.StructuralError);
        Assert.Contains(result.Issues, issue => (issue.Code, issue.LoopId) == ("LoopExceedsMaximumUse", "2300"));
        Assert.DoesNotContain("2300 2400", result.ReportedMissing);                  // too many isn't missing
    }

    [Fact]
    public void Missing_segments_are_kept_as_labels_and_dont_make_a_structural_error()
    {
        // The in-memory tree lacks required segments (no claim has its HI) and whole loops (the subscriber's name, 2010BA,
        // the submitter's, 1000A); IsValid reports them from SNIP 2.
        var atSnip2 = _validator.Validate(InMemory837P.TwoSubscribers(), snipLevel: 2);
        var atSnip1 = _validator.Validate(InMemory837P.TwoSubscribers(), snipLevel: 1);

        Assert.False(atSnip2.StructuralError);
        Assert.Contains("2300 HI", atSnip2.ReportedMissing);                         // once, though three claims lack it
        Assert.Contains("2000B 2010BA", atSnip2.ReportedMissing);                    // a whole loop: its ID, in its parent
        Assert.Contains("BHT", atSnip2.ReportedMissing);                             // outside any loop: the name alone
        Assert.Contains("1000A", atSnip2.ReportedMissing);
        Assert.Equal((true, false), (atSnip1.Issues.Count == 0, atSnip1.StructuralError));
        Assert.Empty(atSnip1.ReportedMissing);
    }

    public static TheoryData<SegmentErrorCode> EverySegmentErrorCode() => new(Enum.GetValues<SegmentErrorCode>());

    // A claim (2300) with no service lines (2400), as the reader leaves one whose LX is missing
    // (see InterestingThingsAboutEdiFabric/IsValidThrowsTests). Each loop has the segment that opens it, as the reader
    // always gives it: with a loop that lacks it, IsValid throws at every level, somewhere else.
    private static TS837P ClaimWithNoServiceLines() => new()
    {
        ST = new() { TransactionSetIdentifierCode_01 = "837", TransactionSetControlNumber_02 = "0001", ImplementationConventionPreference_03 = "005010X222A1" },
        Loop2000A =
        [
            new()
            {
                HL_BillingProviderHierarchicalLevel = new() { HierarchicalIDNumber_01 = "1", HierarchicalLevelCode_03 = "20", HierarchicalChildCode_04 = "1" },
                Loop2000B =
                [
                    new()
                    {
                        HL_SubscriberHierarchicalLevel = new() { HierarchicalIDNumber_01 = "2", HierarchicalParentIDNumber_02 = "1", HierarchicalLevelCode_03 = "22", HierarchicalChildCode_04 = "0" },
                        Loop2300 = [new() { CLM_ClaimInformation = new() { PatientControlNumber_01 = "1000A", TotalClaimChargeAmount_02 = "140" } }],
                    },
                ],
            },
        ],
        SE = new() { NumberofIncludedSegments_01 = "5", TransactionSetControlNumber_02 = "0001" },
    };
}
