using EdiConsole.Tests.Support;
using EdiConsole.Validation.Transactions;
using EdiFabric.Core.ErrorCodes;
using EdiFabric.Core.Model.Edi;
using EdiFabric.Core.Model.Edi.ErrorContexts;
using EdiFabric.Core.Model.Edi.X12;
using EdiFabric.Templates.Hipaa5010;

namespace EdiConsole.Tests.Validation.Transactions;

/// <summary>
/// Where our rules' issues point, on a transaction built in memory (<see cref="InMemory837P.TwoSubscribers"/>, whose
/// positions are listed there): no EdiFabric operation is spent.
/// </summary>
public sealed class ScopeIssuesTests
{
    private readonly TS837P _tree = InMemory837P.TwoSubscribers();
    private readonly TransactionScope _transaction;
    private readonly SubscriberScope _subscriber;
    private readonly ClaimScope _claimA;

    public ScopeIssuesTests()
    {
        _transaction = new TransactionScope(_tree, new ISA(), new GS(), new HashSet<string>(), new SegmentIndex(_tree));
        _subscriber = new SubscriberScope(new BillingProviderScope(_transaction, _tree.Loop2000A[0]), _tree.Loop2000A[0].Loop2000B[0]);
        _claimA = new ClaimScope(_subscriber, Patient: null, _subscriber.Loop.Loop2300[0]);
    }

    [Fact]
    public void An_issue_points_at_its_segment_element_and_component_and_names_its_claim()
    {
        var lineA2 = new ServiceLineScope(_claimA, _claimA.Loop.Loop2400[1]);

        var issue = lineA2.Issue(lineA2.Loop.SV1_ProfessionalService, 7, "InvalidDiagnosisPointer",
            "points to diagnosis 3, which the claim doesn't have.", component: 2);

        Assert.Equal(("0001", "A"), (issue.TransactionSetControlNumber, issue.PatientControlNumber));
        Assert.Equal(("SV1", 8, "2400", 7), (issue.Segment, issue.SegmentPosition, issue.LoopId, issue.ElementPosition));
        Assert.Equal(("InvalidDiagnosisPointer", "SV107-2: points to diagnosis 3, which the claim doesn't have."), (issue.Code, issue.Message));
    }

    [Fact]
    public void Above_the_claim_an_issue_has_no_CLM01_and_outside_any_loop_no_loop()
    {
        var aboutTheSubscriber = _subscriber.Issue(_subscriber.Loop.HL_SubscriberHierarchicalLevel, 4, "Code", "the message.");
        var aboutTheTransaction = _transaction.Issue(_tree.ST, 3, "Code", "the message.");

        Assert.Equal((null, "HL", 3, "2000B", "HL04: the message."),
            (aboutTheSubscriber.PatientControlNumber, aboutTheSubscriber.Segment, aboutTheSubscriber.SegmentPosition, aboutTheSubscriber.LoopId, aboutTheSubscriber.Message));
        Assert.Equal((null, "ST", 1, null, "ST03: the message."),
            (aboutTheTransaction.PatientControlNumber, aboutTheTransaction.Segment, aboutTheTransaction.SegmentPosition, aboutTheTransaction.LoopId, aboutTheTransaction.Message));
    }

    [Fact]
    public void A_missing_segment_gets_the_position_IsValid_gives_it()
    {
        // No claim in the tree has its HI. From SNIP 2, IsValid reports each one missing, right after its claim's CLM.
        _tree.IsValid(out MessageErrorContext result, new ValidationSettings { ValidationLevel = ValidationLevel.LimitsAndCodes_SNIP2 });
        var reported = result.Errors
            .Where(error => error.Name == "HI" && error.Codes.Contains(SegmentErrorCode.RequiredSegmentMissing))
            .Select(error => (error.Name, (int?)error.Position, error.LoopId));

        var claims = new[] { _claimA, new ClaimScope(_subscriber, null, _subscriber.Loop.Loop2300[1]) }
            .Append(new ClaimScope(_subscriber, _tree.Loop2000A[0].Loop2000B[1].Loop2000C[0], _tree.Loop2000A[0].Loop2000B[1].Loop2000C[0].Loop2300[0]));
        var ours = claims
            .Select(claim => claim.Missing("HI", "2300", after: claim.Loop.CLM_ClaimInformation, "DiagnosisMissing", "the claim has no diagnosis."))
            .ToList();

        Assert.Equal(reported, ours.Select(issue => (issue.Segment!, issue.SegmentPosition, issue.LoopId!)));
        Assert.Equal([5, 10, 15], ours.Select(issue => issue.SegmentPosition));          // CLM at 4, 9 and 14
        Assert.Equal((("A", null), "the claim has no diagnosis."),
            ((ours[0].PatientControlNumber, ours[0].ElementPosition), ours[0].Message));
    }
}
