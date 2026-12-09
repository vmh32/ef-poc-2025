using EdiConsole.Domain.Tracking;
using EdiConsole.Parsing;
using EdiConsole.Validation;
using EdiConsole.Validation.Envelope;
using EdiFabric.Core.ErrorCodes;
using EdiFabric.Core.Model.Edi.ErrorContexts;
using EdiFabric.Core.Model.Edi.X12;
using EdiFabric.Templates.Hipaa5010;

namespace EdiConsole.Tests.Validation;

/// <summary>
/// The envelope checks, with the rules the app registers, on files built in memory: the reader's items go through
/// <see cref="ParsedFileBuilder"/> as they would after a real read. No file is read and no EdiFabric operation is spent.
/// </summary>
public sealed class EnvelopeValidatorTests
{
    private const byte Snip1 = 1;

    [Fact]
    public void A_clean_envelope_has_no_issues()
    {
        var file = Build(Isa("000000101"), Gs("101"), Ts837P("0001"), Ts837P("0002"), Ge("2", "101"), Iea("1", "000000101"));

        Assert.Empty(Validate(file));
    }

    [Fact]
    public void A_file_with_no_ISA_gets_one_InterchangeHeaderMissing_with_the_readers_words()
    {
        // As for a CSV: the reader returns one error about the file, and nothing else.
        var file = Build(ReaderError(ReaderErrorCode.ImproperEndOfFile, "did not find a valid X12 document."));

        var issue = Assert.Single(Validate(file));
        Assert.Equal(("ISA", null, EnvelopeCodes.InterchangeHeaderMissing), (issue.Segment, issue.ElementPosition, issue.Code));
        Assert.Equal(
            "The reader found no ISA segment, so the file can't be read as X12. Reader: ImproperEndOfFile: did not find a valid X12 document.",
            issue.Message);
    }

    [Fact]
    public void An_empty_file_has_no_envelope_issue()
    {
        Assert.Empty(Validate(Build()));                       // the facade reports it as EmptyFile
    }

    [Fact]
    public void A_readers_problem_inside_an_interchange_is_an_envelope_issue_as_it_is()
    {
        // As for an ISA followed by ST: the reader returns the ISA, then this, and stops.
        var file = Build(Isa("000000101"), ReaderError(ReaderErrorCode.InvalidInterchangeContent, "GS was not found."));

        var issue = Assert.Single(Validate(file));
        Assert.Equal(ParseProblem.Unreadable, issue.Code);
        Assert.Equal("InvalidInterchangeContent: GS was not found.", issue.Message);
    }

    [Fact]
    public void IEA02_must_repeat_ISA13_and_IEA01_must_count_the_groups()
    {
        var file = Build(Isa("000000101"), Gs("101"), Ts837P("0001"), Ge("1", "101"), Iea("2", "000000099"));

        Assert.Equal(
            [
                ("IEA", 2, EnvelopeCodes.InterchangeControlNumberMismatch, "IEA02 000000099 doesn't match ISA13 000000101."),
                ("IEA", 1, EnvelopeCodes.GroupCountMismatch, "IEA01 says 2 functional group(s); interchange 000000101 has 1."),
            ],
            Rows(Validate(file)));
    }

    [Fact]
    public void GE02_must_repeat_GS06_and_GE01_must_count_the_transaction_sets()
    {
        var file = Build(Isa("000000101"), Gs("101"), Ts837P("0001"), Ge("2", "999"), Iea("1", "000000101"));

        Assert.Equal(
            [
                ("GE", 2, EnvelopeCodes.GroupControlNumberMismatch, "GE02 999 doesn't match GS06 101. Interchange 000000101."),
                ("GE", 1, EnvelopeCodes.TransactionCountMismatch,
                    "GE01 says 2 transaction set(s); group 101 has 1. Interchange 000000101."),
            ],
            Rows(Validate(file)));
    }

    [Fact]
    public void A_count_that_isnt_a_number_isnt_compared()
    {
        var file = Build(Isa("000000101"), Gs("101"), Ts837P("0001"), Ge("A", "101"), Iea("B", "000000101"));

        Assert.Empty(Validate(file));                          // a syntax error in GE01 and IEA01, not a wrong count
    }

    [Fact]
    public void A_file_that_ends_before_its_trailers_is_missing_both()
    {
        var file = Build(Isa("000000101"), Gs("101"), Ts837P("0001"));          // cut off after the transaction set

        Assert.Equal(
            [
                ("IEA", null, EnvelopeCodes.InterchangeTrailerMissing, "Interchange 000000101 has no IEA: the file may be cut off."),
                ("GE", null, EnvelopeCodes.GroupTrailerMissing, "Group 101 has no GE. Interchange 000000101."),
            ],
            Rows(Validate(file)));
    }

    [Fact]
    public void A_trailer_the_reader_never_reached_isnt_missing()
    {
        // As for the 275 sample: ISA, GS, an error about its transaction set, then nothing. Its GE and IEA are in the
        // file, but the reader stopped before them.
        var file = Build(Isa("000000001"), Gs("1"), ReaderError(ReaderErrorCode.InvalidSpecOrAssembly, "No template.", st02: "0001"));

        Assert.Empty(Validate(file));                          // the 275's own problem is a transaction issue, not ours
    }

    [Fact]
    public void But_a_GE_skipped_before_the_reader_stopped_is_missing()
    {
        // Group 1 is closed by the next GS, so its GE is missing from the file. The reader stops inside group 2.
        var file = Build(
            Isa("000000101"), Gs("1"), Ts837P("0001"),
            Gs("2"), ReaderError(ReaderErrorCode.InvalidSpecOrAssembly, "No template.", st02: "0002"));

        var issue = Assert.Single(Validate(file));
        Assert.Equal(("GE", EnvelopeCodes.GroupTrailerMissing, "Group 1 has no GE. Interchange 000000101."), (issue.Segment, issue.Code, issue.Message));
    }

    [Fact]
    public void ST02_must_be_unique_in_its_group_but_not_across_groups()
    {
        var file = Build(
            Isa("000000101"),
            Gs("1"), Ts837P("0001"), Ts837P("0002"), Ts837P("0001"), Ge("3", "1"),
            Gs("2"), Ts837P("0001"), Ge("1", "2"),               // 0001 again, in another group: allowed
            Iea("2", "000000101"));

        var issue = Assert.Single(Validate(file));
        Assert.Equal(
            ("0001", "GS", (int?)null, EnvelopeCodes.DuplicateMessageControlNumber),
            (issue.TransactionSetControlNumber, issue.Segment, issue.ElementPosition, issue.Code));
        Assert.Equal("ST02 0001 appears 2 times in group 1. Interchange 000000101.", issue.Message);
    }

    [Fact]
    public void Each_rule_runs_only_from_its_SNIP_level()
    {
        var rule = new CountingRule(snipLevel: 2);
        var validator = new EnvelopeValidator([], [rule]);
        var file = Build(Isa("000000101"), Gs("101"), Ge("0", "101"), Iea("1", "000000101"));

        validator.Validate(file, snipLevel: 1);
        Assert.Equal(0, rule.Calls);

        validator.Validate(file, snipLevel: 2);
        Assert.Equal(1, rule.Calls);                           // once per group
    }

    // The validator with the rules the app registers (see ValidationServiceExtensions).
    private static IReadOnlyList<ValidationIssue> Validate(ParsedFile file) =>
        new EnvelopeValidator(
                [new InterchangeTrailerRule()],
                [new GroupTrailerRule(), new UniqueTransactionControlNumberRule()])
            .Validate(file, Snip1);

    private static IEnumerable<(string?, int?, string, string)> Rows(IEnumerable<ValidationIssue> issues) =>
        issues.Select(issue => (issue.Segment, issue.ElementPosition, issue.Code, issue.Message));

    private static ParsedFile Build(params object[] items)
    {
        var builder = new ParsedFileBuilder();
        foreach (var item in items)
            builder.Add(item);
        return builder.Build();
    }

    private static ISA Isa(string isa13) => new() { InterchangeControlNumber_13 = isa13 };

    private static GS Gs(string gs06) => new() { GroupControlNumber_6 = gs06 };

    private static TS837P Ts837P(string st02) => new() { ST = new ST { TransactionSetControlNumber_02 = st02 } };

    private static GE Ge(string ge01, string ge02) => new() { NumberOfIncludedSets_1 = ge01, GroupControlNumber_2 = ge02 };

    private static IEA Iea(string iea01, string iea02) => new() { NumberOfIncludedGroups_1 = iea01, InterchangeControlNumber_2 = iea02 };

    private static ReaderErrorContext ReaderError(ReaderErrorCode code, string message, string? st02 = null) =>
        new(new Exception(message), code, 0, st02 is null ? null : new MessageErrorContext("275", st02, "005010", "X215", ""));

    private sealed class CountingRule(byte snipLevel) : IValidationRule<GroupScope>
    {
        public int Calls { get; private set; }

        public byte? SnipLevel => snipLevel;

        public IEnumerable<ValidationIssue> Check(GroupScope scope)
        {
            Calls++;
            return [];
        }
    }
}
