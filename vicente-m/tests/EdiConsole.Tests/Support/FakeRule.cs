using EdiConsole.Domain.Tracking;
using EdiConsole.Validation;

namespace EdiConsole.Tests.Support;

/// <summary>A rule that records every scope it's given and returns one issue describing it, with the code "Fake".</summary>
public sealed class FakeRule<TScope>(Func<TScope, string> describe, byte? snipLevel = 4, bool skipOnStructuralError = true)
    : IValidationRule<TScope>
{
    public const string Code = "Fake";

    public List<TScope> Checked { get; } = [];

    public byte? SnipLevel => snipLevel;

    public bool SkipOnStructuralError => skipOnStructuralError;

    public IEnumerable<ValidationIssue> Check(TScope scope)
    {
        Checked.Add(scope);
        return [new ValidationIssue { Code = Code, Message = describe(scope) }];
    }
}
