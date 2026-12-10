using EdiConsole.Tests.Support;
using EdiConsole.Validation;
using EdiFabric.Templates.Hipaa5010;
using Microsoft.Extensions.Logging;

namespace EdiConsole.Tests.Validation;

/// <summary>
/// The transaction validator, on transaction sets built in memory: no file is read, so no EdiFabric operation is spent.
/// </summary>
public sealed class EdiFabricValidatorTests
{
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void When_IsValid_throws_the_transaction_set_gets_one_NotValidated_issue(byte snipLevel)
    {
        var logger = new RecordingLogger<EdiFabricValidator>();

        var issues = new EdiFabricValidator(logger).Validate(ClaimWithNoServiceLines(), snipLevel);

        // The issue may be sent to the submitter: it names their transaction set, not EdiFabric or the exception.
        var issue = Assert.Single(issues);
        Assert.Equal(("0001", null, EdiFabricValidator.NotValidatedCode), (issue.TransactionSetControlNumber, issue.Segment, issue.Code));
        Assert.Equal("Transaction set 0001 couldn't be validated.", issue.Message);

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

        var issues = new EdiFabricValidator(logger).Validate(ClaimWithNoServiceLines(), snipLevel);

        Assert.Equal(hasIssues, issues.Count > 0);
        Assert.DoesNotContain(issues, issue => issue.Code == EdiFabricValidator.NotValidatedCode);
        Assert.Empty(logger.Entries);
    }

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
