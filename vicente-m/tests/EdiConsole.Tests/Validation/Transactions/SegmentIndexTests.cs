using System.Collections;
using System.Reflection;
using EdiConsole.Validation.Transactions;
using EdiFabric.Core.Annotations.Edi;
using EdiFabric.Core.Model.Edi;
using EdiFabric.Core.Model.Edi.ErrorContexts;
using EdiFabric.Templates.Hipaa5010;

namespace EdiConsole.Tests.Validation.Transactions;

/// <summary>
/// The index against <c>IsValid</c>'s own positions, on transactions built in memory: no file is read, so no EdiFabric
/// operation is spent.
/// </summary>
public sealed class SegmentIndexTests
{
    // Every slot of the 837P template filled, twice for each list (8,705 segments), with every element left empty.
    // Built once: the tests only read it.
    private static readonly TS837P FullTemplate = (TS837P)Skeleton(typeof(TS837P), itemsPerList: 2)!;
    private static readonly SegmentIndex Index = new(FullTemplate);

    [Fact]
    public void Numbers_every_segment_as_IsValid_does()
    {
        // Empty segments lack the guide's required elements, so from SNIP 2 IsValid reports nearly every one (8,653 of
        // 8,705), each with its position, ID and loop. The index must give the same three for each. (At SNIP 1 it
        // reports only 14: required elements are checked from SNIP 2.)
        FullTemplate.IsValid(out MessageErrorContext result, new ValidationSettings { ValidationLevel = ValidationLevel.LimitsAndCodes_SNIP2 });

        Assert.All(result.Errors, error =>
            Assert.Equal((error.Name, error.Position, error.LoopId ?? ""), Index.AtPosition(error.Position)));

        // Not a check of a few: the errors span nearly every position, and every loop the template has.
        Assert.True(result.Errors.Count > Index.Count * 0.99, $"IsValid reported {result.Errors.Count} of {Index.Count} segments.");
        Assert.Equal(
            AllPositions().Select(entry => entry.Loop).ToHashSet(),
            result.Errors.Select(error => error.LoopId ?? "").ToHashSet());
        Assert.Equal(("ST", 1, ""), Index.AtPosition(1));
        Assert.Equal(("SE", Index.Count, ""), Index.AtPosition(Index.Count));
    }

    // Nothing in the index is specific to the 837P: the same holds for every transaction in the HIPAA templates, in each
    // version, loops included. Loop IDs come from [Group], not from the class name: the 834's Loop_2310_834 is loop
    // "2310A", and the older versions name a loop after its first segment ("NM1"). One item per list keeps it quick.
    [Theory]
    [MemberData(nameof(EveryHipaaTransaction))]
    public void Numbers_every_HIPAA_transaction_as_IsValid_does(Type transactionType)
    {
        var transaction = (EdiMessage)Skeleton(transactionType, itemsPerList: 1)!;
        var index = new SegmentIndex(transaction);

        transaction.IsValid(out MessageErrorContext result, new ValidationSettings { ValidationLevel = ValidationLevel.LimitsAndCodes_SNIP2 });

        Assert.All(result.Errors, error =>
            Assert.Equal((error.Name, error.Position, error.LoopId ?? ""), index.AtPosition(error.Position)));
        Assert.True(result.Errors.Count > index.Count * 0.85, $"IsValid reported {result.Errors.Count} of {index.Count} segments.");
    }

    public static TheoryData<Type> EveryHipaaTransaction() =>
    [
        .. typeof(TS837P).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(EdiMessage).IsAssignableFrom(type) && type.Name.StartsWith("TS"))
            .OrderBy(type => type.FullName),
    ];

    [Fact]
    public void Finds_a_segment_by_the_object_not_by_its_values()
    {
        // The first and the last claim's CLM: both empty, so equal in value, yet two segments.
        var firstClaim = FullTemplate.Loop2000A[0].Loop2000B[0].Loop2300[0].CLM_ClaimInformation;
        var lastClaim = FullTemplate.Loop2000A[^1].Loop2000B[^1].Loop2300[^1].CLM_ClaimInformation;

        var first = Index[firstClaim];
        var last = Index[lastClaim];

        Assert.Equal(("CLM", "2300"), (first.Id, first.Loop));
        Assert.Equal(("CLM", "2300"), (last.Id, last.Loop));
        Assert.True(first.Position < last.Position);
        Assert.Equal(first, Index.AtPosition(first.Position));
    }

    [Fact]
    public void A_segment_from_elsewhere_is_refused_by_name()
    {
        var exception = Assert.Throws<ArgumentException>(() => Index[new CLM_ClaimInformation()]);

        Assert.StartsWith("This CLM_ClaimInformation isn't a segment of the transaction.", exception.Message);
    }

    private static IEnumerable<(string Id, int Position, string Loop)> AllPositions() =>
        Enumerable.Range(1, Index.Count).Select(Index.AtPosition);

    // A template class with every [Pos] slot filled: a segment is created empty, a list gets itemsPerList items. The
    // depth limit is only a guard; the templates have no cycle.
    private static object? Skeleton(Type type, int itemsPerList, int depth = 0)
    {
        //
        if (depth > 15 || type.IsAbstract || type.GetConstructor(Type.EmptyTypes) is null)
            return null;

        var node = Activator.CreateInstance(type)!;
        if (type.GetCustomAttribute<SegmentAttribute>() is not null)
            return node;

        foreach (var property in type.GetProperties().Where(p => p.CanWrite && p.GetCustomAttribute<PosAttribute>() is not null))
        {
            var propertyType = property.PropertyType;
            if (propertyType.IsGenericType && propertyType.GetGenericTypeDefinition() == typeof(List<>))
            {
                var list = (IList)Activator.CreateInstance(propertyType)!;
                for (var i = 0; i < itemsPerList; i++)
                    if (Skeleton(propertyType.GetGenericArguments()[0], itemsPerList, depth + 1) is { } item)
                        list.Add(item);
                property.SetValue(node, list);
            }
            else if (propertyType.IsClass && propertyType != typeof(string))
            {
                property.SetValue(node, Skeleton(propertyType, itemsPerList, depth + 1));
            }
        }

        return node;
    }
}
