using EdiConsole.Domain.Claims;
using EdiConsole.Domain.Tracking;
using EdiConsole.Ingestion;
using EdiConsole.Mapping;
using EdiConsole.Parsing;
using EdiConsole.Persistence;
using EdiConsole.Sourcing;
using EdiConsole.Validation;
using EdiConsole.Validation.Envelope;
using EdiFabric.Core.Model.Edi.X12;
using EdiFabric.Templates.Hipaa5010;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace EdiConsole.Tests.Ingestion;

/// <summary>
/// What <see cref="IngestionOptions.StopOnEnvelopeIssues"/> does in <see cref="IngestionService"/>: whether a bad
/// envelope stops the file before its transaction sets are validated. Every dependency is a fake, so no EDI is read
/// and no database is used.
/// </summary>
public sealed class IngestionServiceTests
{
    private static readonly ValidationIssue EnvelopeIssue = new()
    {
        Segment = "IEA", ElementPosition = 2, Code = EnvelopeCodes.InterchangeControlNumberMismatch, Message = "IEA02 …",
    };

    private static readonly ValidationIssue TransactionIssue = new()
    {
        TransactionSetControlNumber = "0001", Code = "SegmentsCountNotMatching", Message = "Transaction set 0001: …",
    };

    private readonly Mock<IEnvelopeValidator> _envelopeValidator = new();
    private readonly Mock<ITransactionValidator> _transactionValidator = new();
    private readonly List<IngestedFile> _saved = [];

    [Fact]
    public async Task A_bad_envelope_stops_the_file_before_its_transaction_sets()
    {
        EnvelopeHas(EnvelopeIssue);

        var result = await Ingest(stopOnEnvelopeIssues: true);

        Assert.Equal(IngestionOutcome.Rejected, result.Outcome);
        Assert.Equal([EnvelopeIssue], Assert.Single(_saved).Issues);
        _transactionValidator.Verify(v => v.Validate(It.IsAny<TS837P>(), It.IsAny<ISA>(), It.IsAny<GS>(), It.IsAny<byte>()), Times.Never);
    }

    [Fact]
    public async Task With_StopOnEnvelopeIssues_false_the_transaction_sets_are_validated_too()
    {
        EnvelopeHas(EnvelopeIssue);
        _transactionValidator.Setup(v => v.Validate(It.IsAny<TS837P>(), It.IsAny<ISA>(), It.IsAny<GS>(), It.IsAny<byte>())).Returns([TransactionIssue]);

        var result = await Ingest(stopOnEnvelopeIssues: false);

        Assert.Equal(IngestionOutcome.Rejected, result.Outcome);
        Assert.Equal([EnvelopeIssue, TransactionIssue], Assert.Single(_saved).Issues);
    }

    [Fact]
    public async Task A_good_envelope_goes_on_to_the_transaction_sets()
    {
        EnvelopeHas();
        _transactionValidator.Setup(v => v.Validate(It.IsAny<TS837P>(), It.IsAny<ISA>(), It.IsAny<GS>(), It.IsAny<byte>())).Returns([]);

        var result = await Ingest(stopOnEnvelopeIssues: true);

        Assert.Equal(IngestionOutcome.Accepted, result.Outcome);
        _transactionValidator.Verify(v => v.Validate(It.IsAny<TS837P>(), It.IsAny<ISA>(), It.IsAny<GS>(), 4), Times.Once);
    }

    [Fact]
    public async Task Each_transaction_set_is_validated_with_the_ISA_and_GS_it_came_in()
    {
        EnvelopeHas();
        ISA first = new(), second = new();
        GS firstGroup = new(), secondGroup = new(), thirdGroup = new();
        var file = new ParsedFile(
            [
                new ParsedInterchange(first, [GroupOf(firstGroup, "0001"), GroupOf(secondGroup, "0002")], new IEA()),
                new ParsedInterchange(second, [GroupOf(thirdGroup, "0003")], new IEA()),
            ],
            Problems: [],
            ReadToEnd: true);
        var envelopes = new List<(ISA, GS)>();
        _transactionValidator.Setup(v => v.Validate(It.IsAny<TS837P>(), It.IsAny<ISA>(), It.IsAny<GS>(), It.IsAny<byte>()))
            .Callback<TS837P, ISA, GS, byte>((_, isa, gs, _) => envelopes.Add((isa, gs)))
            .Returns([]);

        await Ingest(stopOnEnvelopeIssues: true, file);

        // ISA and GS don't override Equals, so this compares the objects themselves.
        Assert.Equal([(first, firstGroup), (first, secondGroup), (second, thirdGroup)], envelopes);
    }

    private static ParsedGroup GroupOf(GS gs, string st02) => new(gs, [new ParsedTransaction(st02, new TS837P(), null)], new GE());

    private void EnvelopeHas(params ValidationIssue[] issues) =>
        _envelopeValidator.Setup(v => v.Validate(It.IsAny<ParsedFile>(), It.IsAny<byte>())).Returns(issues);

    // A file run through the facade with fakes around it: by default, one interchange, one group and one 837P.
    private async Task<IngestionResult> Ingest(bool stopOnEnvelopeIssues, ParsedFile? parsedFile = null)
    {
        parsedFile ??= new ParsedFile(
            [new ParsedInterchange(new ISA(), [GroupOf(new GS(), "0001")], new IEA())],
            Problems: [],
            ReadToEnd: true);

        var source = new Mock<IEdiFileSource>();
        source.Setup(s => s.OpenReadAsync(It.IsAny<EdiFile>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MemoryStream([1, 2, 3]));
        var parser = new Mock<IEdiParser>();
        parser.Setup(p => p.ParseAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ReturnsAsync(parsedFile);
        var mapper = new Mock<IClaimMapper>();
        mapper.Setup(m => m.Map(It.IsAny<TS837P>())).Returns(Array.Empty<Claim>());
        var store = new Mock<IIngestionStore>();
        store.Setup(s => s.IsAlreadyIngestedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        store.Setup(s => s.SaveAsync(It.IsAny<IngestedFile>(), It.IsAny<CancellationToken>()))
            .Callback<IngestedFile, CancellationToken>((file, _) => _saved.Add(file))
            .Returns(Task.CompletedTask);

        var service = new IngestionService(
            source.Object,
            parser.Object,
            _envelopeValidator.Object,
            _transactionValidator.Object,
            mapper.Object,
            store.Object,
            Options.Create(new IngestionOptions { SnipLevel = 4, StopOnEnvelopeIssues = stopOnEnvelopeIssues }),
            TimeProvider.System,
            NullLogger<IngestionService>.Instance);

        return await service.IngestAsync(new EdiFile("a.edi", "file:///a.edi"));
    }
}
