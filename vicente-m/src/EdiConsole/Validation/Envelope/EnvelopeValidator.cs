using EdiConsole.Domain.Tracking;
using EdiConsole.Parsing;

namespace EdiConsole.Validation.Envelope;

/// <summary>
/// <see cref="IEnvelopeValidator"/> as a walk: once through the file's interchanges and their groups, running at each
/// level the rules registered for it (<see cref="IValidationRule{TScope}"/> of <see cref="InterchangeScope"/> or
/// <see cref="GroupScope"/>, from DI). Every rule runs and every issue is returned, so the sender gets the whole list
/// at once.
/// </summary>
/// <remarks>
/// The reader's problems outside any transaction set (<see cref="ParsedFile.Problems"/>) are envelope issues too. When
/// the reader found no ISA at all, they become one <see cref="EnvelopeCodes.InterchangeHeaderMissing"/> instead: with
/// no interchange, there's nothing to walk.
/// </remarks>
public sealed class EnvelopeValidator(
    IEnumerable<IValidationRule<InterchangeScope>> interchangeRules,
    IEnumerable<IValidationRule<GroupScope>> groupRules) : IEnvelopeValidator
{
    public IReadOnlyList<ValidationIssue> Validate(ParsedFile file, byte snipLevel)
    {
        if (file.Interchanges.Count == 0)                      // an empty file has no problems: the facade reports it
            return file.Problems.Count == 0 ? [] : [InterchangeHeaderMissing(file.Problems)];

        var issues = file.Problems
            .Select(problem => new ValidationIssue { Code = problem.Code, Message = problem.Message })
            .ToList();

        var forInterchange = Active(interchangeRules);         // the level is checked once per file, not per scope
        var forGroup = Active(groupRules);

        // The reader stops at its first error, inside whatever is still open: the last interchange, and its last group.
        for (var i = 0; i < file.Interchanges.Count; i++)
        {
            var interchange = file.Interchanges[i];
            var stoppedInInterchange = !file.ReadToEnd && i == file.Interchanges.Count - 1;
            var interchangeScope = new InterchangeScope(
                interchange.Isa, interchange.Groups, interchange.Iea, ReaderStoppedInside: stoppedInInterchange);
            RunAll(forInterchange, interchangeScope);

            for (var g = 0; g < interchange.Groups.Count; g++)
            {
                var group = interchange.Groups[g];
                var stoppedInGroup = stoppedInInterchange && g == interchange.Groups.Count - 1;
                RunAll(forGroup, new GroupScope(
                    interchangeScope, group.Gs, group.Transactions, group.Ge, ReaderStoppedInside: stoppedInGroup));
            }
        }

        return issues;

        IValidationRule<T>[] Active<T>(IEnumerable<IValidationRule<T>> rules) => rules
            .Where(rule => rule.SnipLevel is null || rule.SnipLevel <= snipLevel)
            .ToArray();

        void RunAll<T>(IValidationRule<T>[] rules, T scope)
        {
            foreach (var rule in rules)
                issues.AddRange(rule.Check(scope));
        }
    }

    // One issue for a file with no ISA, carrying the reader's own words (e.g. "ISA was not found.").
    private static ValidationIssue InterchangeHeaderMissing(IReadOnlyList<ParseProblem> problems) => new()
    {
        Segment = "ISA",
        Code = EnvelopeCodes.InterchangeHeaderMissing,
        Message = "The reader found no ISA segment, so the file can't be read as X12. Reader: " +
                  string.Join(" ", problems.Select(problem => problem.Message)),
    };
}
