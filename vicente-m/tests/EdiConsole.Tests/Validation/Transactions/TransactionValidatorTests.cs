using EdiConsole.Tests.Support;
using EdiConsole.Validation;
using EdiConsole.Validation.Transactions;
using EdiFabric.Core.Model.Edi.X12;
using EdiFabric.Templates.Hipaa5010;
using Microsoft.Extensions.Logging.Abstractions;

namespace EdiConsole.Tests.Validation.Transactions;

/// <summary>
/// EdiFabric's <c>IsValid</c>, then our rules: the real <see cref="EdiFabricValidator"/> and the real walk, with fake
/// rules, on transactions built in memory (<see cref="InMemory837P.TwoSubscribers"/>). No EdiFabric operation is spent.
/// </summary>
public sealed class TransactionValidatorTests
{
    private readonly ISA _isa = new();
    private readonly GS _gs = new();

    [Fact]
    public void EdiFabrics_issues_come_first_then_our_rules_in_walk_order()
    {
        var claims = new FakeRule<ClaimScope>(claim => $"claim {claim.PatientControlNumber}");

        var issues = Validator(claim: [claims]).Validate(InMemory837P.TwoSubscribers(), _isa, _gs, snipLevel: 4);

        var ours = issues.SkipWhile(issue => issue.Code != FakeRule<ClaimScope>.Code).ToList();
        Assert.Equal(["claim A", "claim B", "claim C"], ours.Select(issue => issue.Message));
        Assert.NotEqual(issues.Count, ours.Count);                                     // EdiFabric's are there, before ours
    }

    [Fact]
    public void A_rule_gets_the_envelope_what_IsValid_reported_missing_and_the_positions()
    {
        var transactions = new FakeRule<TransactionScope>(_ => "transaction");

        Validator(transaction: [transactions]).Validate(InMemory837P.TwoSubscribers(), _isa, _gs, snipLevel: 4);

        var scope = Assert.Single(transactions.Checked);
        Assert.Same(_isa, scope.Isa);
        Assert.Same(_gs, scope.Gs);
        Assert.Contains("2300 HI", scope.ReportedMissing);
        Assert.Equal(17, scope.Segments.Count);                                        // ST…SE, as InMemory837P lists them
    }

    [Fact]
    public void When_IsValid_throws_our_rules_dont_run()
    {
        // At SNIP 3 and 4, IsValid throws on a claim with no service lines (InterestingThingsAboutEdiFabric/IsValidThrowsTests).
        var tree = InMemory837P.TwoSubscribers();
        tree.Loop2000A[0].Loop2000B[0].Loop2300[1].Loop2400 = null;
        var claims = new FakeRule<ClaimScope>(_ => "claim", snipLevel: 1, skipOnStructuralError: false);   // would run at 3

        var issues = Validator(claim: [claims]).Validate(tree, _isa, _gs, snipLevel: 3);

        Assert.Equal(EdiFabricValidator.NotValidatedCode, Assert.Single(issues).Code);
        Assert.Empty(claims.Checked);
    }

    [Theory]
    [InlineData(50, 3)]                                                              // only missing segments: the gate stays open
    [InlineData(51, 0)]                                                              // LoopExceedsMaximumUse: it closes
    public void A_structural_error_closes_the_gate_and_a_missing_segment_doesnt(int linesInClaimA, int comparing)
    {
        var tree = InMemory837P.TwoSubscribers();
        tree.Loop2000A[0].Loop2000B[0].Loop2300[0] = InMemory837P.Claim("A", Enumerable.Repeat("1", linesInClaimA).ToArray());
        var comparingRule = new FakeRule<ClaimScope>(_ => "compares values");
        var listRule = new FakeRule<ClaimScope>(_ => "checks a list", skipOnStructuralError: false);

        Validator(claim: [comparingRule, listRule]).Validate(tree, _isa, _gs, snipLevel: 4);

        Assert.Equal((comparing, 3), (comparingRule.Checked.Count, listRule.Checked.Count));
    }

    [Fact]
    public void Above_SNIP_4_IsValid_runs_at_4_and_our_rules_at_the_run_level()
    {
        var snip5 = new FakeRule<ClaimScope>(_ => "SNIP 5", snipLevel: 5);
        var atSnip4 = Validator().Validate(InMemory837P.TwoSubscribers(), _isa, _gs, snipLevel: 4);

        var atSnip5 = Validator(claim: [snip5]).Validate(InMemory837P.TwoSubscribers(), _isa, _gs, snipLevel: 5);

        Assert.Equal(3, snip5.Checked.Count);
        Assert.Equal(atSnip4.Select(issue => issue.Message), atSnip5.Where(issue => issue.Code != FakeRule<ClaimScope>.Code).Select(issue => issue.Message));
    }

    private static TransactionValidator Validator(
        IValidationRule<TransactionScope>[]? transaction = null,
        IValidationRule<ClaimScope>[]? claim = null) =>
        new(new EdiFabricValidator(NullLogger<EdiFabricValidator>.Instance),
            new TransactionWalk(transaction ?? [], [], [], claim ?? [], []));
}
