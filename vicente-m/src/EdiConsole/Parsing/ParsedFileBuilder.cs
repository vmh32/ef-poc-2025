using EdiFabric.Core.ErrorCodes;
using EdiFabric.Core.Model.Edi;
using EdiFabric.Core.Model.Edi.ErrorContexts;
using EdiFabric.Core.Model.Edi.X12;
using EdiFabric.Templates.Hipaa5010;

namespace EdiConsole.Parsing;

/// <summary>
/// Builds a <see cref="ParsedFile"/> from the items EdiFabric's reader returns, one at a time, in file order: ISA, GS,
/// the transaction sets, GE, IEA. Each item goes into the interchange or group that is open when it arrives.
/// </summary>
/// <remarks>
/// <para>
/// It judges nothing. A trailer the reader didn't return is left null: the next header, or the end of the file, closes
/// whatever is still open. An item with nowhere to go, such as a GE with no GS before it, becomes a problem instead
/// of being dropped.
/// </para>
/// <para>
/// It's separate from <see cref="EdiFabricParser"/> so that tests can feed it items built in memory: reading a file
/// costs an EdiFabric operation, building one from items doesn't.
/// </para>
/// </remarks>
public sealed class ParsedFileBuilder
{
    private readonly List<ParsedInterchange> _interchanges = [];
    private readonly List<ParseProblem> _problems = [];
    private bool _readToEnd = true;

    // The interchange and the group open right now, with what each holds so far. Null when none is open.
    private ISA? _isa;
    private List<ParsedGroup> _groups = [];
    private GS? _gs;
    private List<ParsedTransaction> _transactions = [];

    /// <summary>
    /// Adds the reader's next item. Returns false for a type of item it has no case for; that item is kept as an
    /// <see cref="ParseProblem.UnexpectedItem"/> problem.
    /// </summary>
    public bool Add(object? item)
    {
        // Order matters: a switch takes the first matching case, and a TS837P is also an EdiMessage,
        // so the specific case must come before the general one (the compiler rejects it otherwise).
        switch (item)
        {
            case ISA isa:                                   // a new interchange: one still open has no IEA
                CloseInterchange(iea: null);
                _isa = isa;
                break;

            case GS gs when _isa is null:
                NowhereToGo($"GS {gs.GroupControlNumber_6} has no ISA before it.");
                break;

            case GS gs:                                     // a new group: one still open has no GE
                CloseGroup(ge: null);
                _gs = gs;
                break;

            case TS837P transaction:                        // what we support, with or without parse errors
                AddTransaction(new ParsedTransaction(
                    transaction.ST?.TransactionSetControlNumber_02,
                    transaction,
                    Problem: null));
                break;

            case EdiMessage other:                          // any other transaction set, e.g. an 837I
                AddTransaction(new ParsedTransaction(
                    other.ErrorContext?.ControlNumber,
                    Transaction: null,
                    new ParseProblem(
                        ParseProblem.UnsupportedTransaction,
                        $"{TransactionSet(other.ErrorContext)} isn't supported: {OnlyOurs}")));
                break;

            case ReaderErrorContext error:                  // the reader returns nothing after its first error
                _readToEnd = false;
                var unreadable = new ParseProblem(ParseProblem.Unreadable, Unreadable(error));
                if (error.MessageErrorContext is { } message)       // about one transaction set, e.g. a 275 (no template)
                    AddTransaction(new ParsedTransaction(message.ControlNumber, Transaction: null, unreadable));
                else                                                // about the file, e.g. "ISA was not found."
                    _problems.Add(unreadable);
                break;

            case GE ge when _gs is null:
                NowhereToGo($"GE {ge.GroupControlNumber_2} has no GS before it.");
                break;

            case GE ge:
                CloseGroup(ge);
                break;

            case IEA iea when _isa is null:
                NowhereToGo($"IEA {iea.InterchangeControlNumber_2} has no ISA before it.");
                break;

            case IEA iea:
                CloseInterchange(iea);
                break;

            default:                                        // anything else: kept visibly, never ignored silently
                _problems.Add(new ParseProblem(
                    ParseProblem.UnexpectedItem,
                    "The file has content that couldn't be processed."));   // the item's type is logged (event 402)
                return false;
        }

        return true;
    }

    private const string OnlyOurs = "only 837P (005010X222A1) is accepted.";

    // A problem's message may be sent to the submitter, so it's written in X12 terms, by the reader's code. The reader's
    // own code and words name EdiFabric's internals (e.g. "Type with attribute ... was not found in assembly
    // EdiFabric.Templates.Hipaa"), so the parser logs them instead (event 403).
    private static string Unreadable(ReaderErrorContext error)
    {
        var what = error.MessageErrorContext is { } message ? TransactionSet(message) : "The file";
        return error.ReaderErrorCode switch
        {
            ReaderErrorCode.InvalidSpecOrAssembly => $"{what} isn't supported: {OnlyOurs}",   // e.g. a 275: no template
            ReaderErrorCode.InvalidControlStructure =>                                         // e.g. a GS with no ISA
                $"{what} can't be read: its ISA, GS, GE and IEA segments aren't in the order X12 requires.",
            ReaderErrorCode.InvalidInterchangeContent =>                                       // e.g. an ST with no GS
                $"{what} can't be read: an interchange holds content outside a functional group (GS…GE).",
            ReaderErrorCode.ImproperEndOfFile => $"{what} can't be read: it ends before it's complete.",
            _ => $"{what} can't be read.",                 // a new code; the parser fails the file for the codes about us
        };
    }

    // "Transaction set 987654 (837, 005010X223A2)": its ST02, ST01 and guide, as the reader found them.
    private static string TransactionSet(MessageErrorContext? message) =>
        $"Transaction set {message?.ControlNumber} ({message?.Name}, {message?.Edition}{message?.Release})";

    /// <summary>The file, once the reader has returned its last item. Whatever is still open is closed without its trailer.</summary>
    public ParsedFile Build()
    {
        CloseInterchange(iea: null);
        return new ParsedFile([.. _interchanges], [.. _problems], _readToEnd);
    }

    private void AddTransaction(ParsedTransaction transaction)
    {
        if (_gs is not null)
        {
            _transactions.Add(transaction);
            return;
        }

        // A safety net: the reader itself refuses a transaction set with no GS before it ("GS was not found.").
        NowhereToGo($"Transaction set {transaction.TransactionSetControlNumber} has no GS before it.");
        if (transaction.Problem is { } problem)
            _problems.Add(problem);
    }

    private void NowhereToGo(string message) => _problems.Add(new ParseProblem(ParseProblem.UnexpectedItem, message));

    private void CloseGroup(GE? ge)
    {
        if (_gs is null)
            return;
        _groups.Add(new ParsedGroup(_gs, _transactions, ge));
        _gs = null;
        _transactions = [];
    }

    private void CloseInterchange(IEA? iea)
    {
        if (_isa is null)
            return;
        CloseGroup(ge: null);                               // a group still open has no GE
        _interchanges.Add(new ParsedInterchange(_isa, _groups, iea));
        _isa = null;
        _groups = [];
    }
}
