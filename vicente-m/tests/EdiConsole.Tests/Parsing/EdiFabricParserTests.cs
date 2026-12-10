using EdiConsole.Parsing;
using EdiFabric.Core.ErrorCodes;
using EdiFabric.Core.Model.Edi.ErrorContexts;

namespace EdiConsole.Tests.Parsing;

/// <summary>
/// The parser's choice for each reader error, on errors built in memory: no reader is created, so no EdiFabric
/// operation is spent. Reading a file through the parser is covered by the end-to-end tests.
/// </summary>
public sealed class EdiFabricParserTests
{
    // A reader error that says the file is wrong becomes an Unreadable issue (the builder's job), so the file is
    // rejected. One that doesn't fails the file instead: nothing is saved, and the next run tries it again.
    [Theory]
    [InlineData(ReaderErrorCode.InvalidSpecOrAssembly, false)]
    [InlineData(ReaderErrorCode.InvalidControlStructure, false)]
    [InlineData(ReaderErrorCode.ImproperEndOfFile, false)]
    [InlineData(ReaderErrorCode.InvalidInterchangeContent, false)]
    [InlineData(ReaderErrorCode.DemoVersion, true)]
    [InlineData(ReaderErrorCode.Canceled, true)]
    [InlineData(ReaderErrorCode.Unknown, true)]
    public void A_reader_error_that_doesnt_say_the_file_is_wrong_fails_the_file(ReaderErrorCode code, bool fails)
    {
        var readersOwn = new Exception("The reader's own words.");
        var error = new ReaderErrorContext(readersOwn, code, 0, null);

        var thrown = Record.Exception(() => EdiFabricParser.ThrowIfNotAboutTheFile(error, CancellationToken.None));

        if (!fails)
        {
            Assert.Null(thrown);
            return;
        }

        var failure = Assert.IsType<InvalidOperationException>(thrown);
        Assert.Contains(code.ToString(), failure.Message);
        Assert.Same(readersOwn, failure.InnerException);             // the FileFailed log (203) keeps its stack trace
    }

    [Fact]
    public void A_reader_error_during_Ctrl_C_stops_the_run_as_cancelled()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var error = new ReaderErrorContext(new Exception("Canceled."), ReaderErrorCode.Canceled, 0, null);

        Assert.Throws<OperationCanceledException>(() => EdiFabricParser.ThrowIfNotAboutTheFile(error, cancellation.Token));
    }
}
