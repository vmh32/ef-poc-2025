using EdiConsole.Domain.Tracking;
using EdiConsole.Tests.Support;
using EdiConsole.Validation;
using EdiConsole.Validation.Transactions;
using EdiFabric.Core.Model.Edi.X12;
using EdiFabric.Templates.Hipaa5010;

namespace EdiConsole.Tests.Validation.Transactions;

/// <summary>
/// The walk, with fake rules on a transaction built in memory (<see cref="InMemory837P.TwoSubscribers"/>): no EdiFabric
/// operation is spent.
/// </summary>
public sealed class TransactionWalkTests
{
    [Fact]
    public void Runs_each_rule_once_per_scope_of_its_level_in_file_order()
    {
        var walk = Walk(
            transaction: [new FakeRule<TransactionScope>(_ => "transaction")],
            billingProvider: [new FakeRule<BillingProviderScope>(_ => "billing provider")],
            subscriber: [new FakeRule<SubscriberScope>(s => $"subscriber {s.Loop.HL_SubscriberHierarchicalLevel.HierarchicalIDNumber_01}")],
            claim: [new FakeRule<ClaimScope>(c => $"claim {c.PatientControlNumber}{(c.Patient is null ? "" : ", for a dependent")}")],
            serviceLine: [new FakeRule<ServiceLineScope>(l => $"line {l.PatientControlNumber}{l.Loop.LX_ServiceLineNumber.AssignedNumber_01}")]);

        var issues = walk.Run(ScopeOf(InMemory837P.TwoSubscribers()), snipLevel: 4, structuralError: false);

        Assert.Equal(
            [
                "transaction", "billing provider",
                "subscriber 2", "claim A", "line A1", "line A2", "claim B", "line B1",
                "subscriber 3", "claim C, for a dependent", "line C1",
            ],
            issues.Select(issue => issue.Message));
    }

    [Fact]
    public void A_subscribers_own_claims_come_before_a_dependents_as_in_the_file()
    {
        // Subscriber 3 gets a claim of their own, D, besides their dependent's C: the subscriber's 2300 comes before the 2000C.
        var tree = InMemory837P.TwoSubscribers();
        tree.Loop2000A[0].Loop2000B[1].Loop2300 = [InMemory837P.Claim("D", "10")];
        var transaction = ScopeOf(tree);
        var claims = new FakeRule<ClaimScope>(c => c.PatientControlNumber!);

        var issues = Walk(claim: [claims]).Run(transaction, snipLevel: 4, structuralError: false);

        Assert.Equal(["A", "B", "D", "C"], issues.Select(issue => issue.Message));
        var positions = claims.Checked.Select(c => transaction.Segments[c.Loop.CLM_ClaimInformation].Position).ToList();
        Assert.Equal(positions.Order(), positions);                                   // the walk's order is the file's
    }

    [Fact]
    public void A_scope_reaches_the_levels_above_it_and_names_its_claim()
    {
        var lines = new FakeRule<ServiceLineScope>(_ => "line");
        var subscribers = new FakeRule<SubscriberScope>(_ => "subscriber");
        var transaction = ScopeOf(InMemory837P.TwoSubscribers());

        Walk(subscriber: [subscribers], serviceLine: [lines]).Run(transaction, snipLevel: 4, structuralError: false);

        var lineC1 = lines.Checked[^1];
        Assert.Same(transaction, lineC1.Transaction);
        Assert.Same(subscribers.Checked[^1], lineC1.Subscriber);                     // subscriber 3, through the dependent
        Assert.Equal("C", lineC1.Claim.Loop.CLM_ClaimInformation.PatientControlNumber_01);
        Assert.Equal("C", ((IScope)lineC1).PatientControlNumber);                    // CLM01, for the issue helpers
        Assert.Null(((IScope)subscribers.Checked[0]).PatientControlNumber);           // above the claim: no CLM01
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(4, true)]
    public void A_rule_runs_from_its_SNIP_level_and_a_policy_rule_at_every_level(byte snipLevel, bool snip4RuleRuns)
    {
        var snip4 = new FakeRule<ClaimScope>(_ => "SNIP 4", snipLevel: 4);
        var policy = new FakeRule<ClaimScope>(_ => "policy", snipLevel: null);

        Walk(claim: [snip4, policy]).Run(ScopeOf(InMemory837P.TwoSubscribers()), snipLevel, structuralError: false);

        Assert.Equal(snip4RuleRuns ? 3 : 0, snip4.Checked.Count);                       // once per claim, or never
        Assert.Equal(3, policy.Checked.Count);
    }

    [Theory]
    [InlineData(false, 3, 3)]
    [InlineData(true, 0, 3)]                                                        // the gate: only the list rule runs
    public void A_structural_error_skips_the_rules_that_compare_values(bool structuralError, int comparing, int againstAList)
    {
        var comparingRule = new FakeRule<ClaimScope>(_ => "compares values");                           // gated, the default
        var listRule = new FakeRule<ClaimScope>(_ => "checks a list", skipOnStructuralError: false);    // not gated

        Walk(claim: [comparingRule, listRule]).Run(ScopeOf(InMemory837P.TwoSubscribers()), snipLevel: 4, structuralError);

        Assert.Equal((comparing, againstAList), (comparingRule.Checked.Count, listRule.Checked.Count));
    }

    [Fact]
    public void A_tree_missing_its_loops_is_walked_as_far_as_it_goes()
    {
        // A damaged tree can lack any loop: here, a billing provider with no subscriber list, and a claim with no lines.
        var tree = InMemory837P.TwoSubscribers();
        tree.Loop2000A.Add(new Loop_2000A_837P { Loop2000B = null });
        tree.Loop2000A[0].Loop2000B[0].Loop2300[1].Loop2400 = null;
        var billingProviders = new FakeRule<BillingProviderScope>(_ => "billing provider");
        var lines = new FakeRule<ServiceLineScope>(_ => "line");

        Walk(billingProvider: [billingProviders], serviceLine: [lines]).Run(ScopeOf(tree), snipLevel: 4, structuralError: false);

        Assert.Equal(2, billingProviders.Checked.Count);
        Assert.Equal(3, lines.Checked.Count);                                         // A1, A2 and C1: claim B has none
    }

    private static TransactionScope ScopeOf(TS837P transaction) =>
        new(transaction, new ISA(), new GS(), new HashSet<string>(), new SegmentIndex(transaction));

    private static TransactionWalk Walk(
        IValidationRule<TransactionScope>[]? transaction = null,
        IValidationRule<BillingProviderScope>[]? billingProvider = null,
        IValidationRule<SubscriberScope>[]? subscriber = null,
        IValidationRule<ClaimScope>[]? claim = null,
        IValidationRule<ServiceLineScope>[]? serviceLine = null) =>
        new(transaction ?? [], billingProvider ?? [], subscriber ?? [], claim ?? [], serviceLine ?? []);

    // A rule that records every scope it's given and returns one issue describing it.
    private sealed class FakeRule<TScope>(Func<TScope, string> describe, byte? snipLevel = 4, bool skipOnStructuralError = true)
        : IValidationRule<TScope>
    {
        public List<TScope> Checked { get; } = [];

        public byte? SnipLevel => snipLevel;

        public bool SkipOnStructuralError => skipOnStructuralError;

        public IEnumerable<ValidationIssue> Check(TScope scope)
        {
            Checked.Add(scope);
            return [new ValidationIssue { Code = "Fake", Message = describe(scope) }];
        }
    }
}
