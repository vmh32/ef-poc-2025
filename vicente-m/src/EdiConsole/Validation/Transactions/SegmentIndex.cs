using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using EdiFabric.Core.Annotations.Edi;
using EdiFabric.Core.Model.Edi;

namespace EdiConsole.Validation.Transactions;

/// <summary>
/// Every segment of one transaction, numbered from ST = 1 in template order, with its ID and loop. It's the count
/// <c>IsValid</c> uses for its errors, so the positions in our rules' issues and in EdiFabric's agree. Built once per
/// transaction, before the walk.
/// </summary>
/// <remarks>
/// <para>
/// It visits the tree as <c>IsValid</c> numbers it: the <c>[Pos]</c> properties in order, depth first, counting every
/// segment object it meets. A segment's ID comes from its class's <c>[Segment]</c> attribute ("NM1"); its loop from the
/// nearest loop class above it, or "" outside any loop, as for ST and SE.
/// </para>
/// <para>
/// A loop's ID comes from its class's <c>[Group]</c> attribute, as <c>IsValid</c> names loops:
/// <c>[Group(typeof(CLM_ClaimInformation_3), "2300")]</c> gives "2300". Without that second argument, as in the
/// templates' older versions, it's the ID of the segment that opens the loop ("NM1"). The class name isn't used: the
/// 834's <c>Loop_2310_834</c> is loop "2310A".
/// </para>
/// <para>
/// Nothing here is specific to the 837P. The test checks every transaction in the HIPAA templates (837P, 837I, 837D,
/// 835, 834, 820, 270, 271, 276, 277, 278, in each version EdiFabric ships).
/// </para>
/// <para>
/// It counts the tree, not the file. The two differ for an <c>All</c> group sent in another order, and after a segment
/// the reader dropped (docs/Segment-Positions.md, section 3). A missing segment has no object, so no position.
/// </para>
/// </remarks>
public sealed class SegmentIndex
{
    /// <summary>
    /// What the visit needs from a template class, read once per class: its segment ID if it's a segment, its loop ID if
    /// it's a loop, and otherwise its [Pos] properties in order.
    /// Think it as a node of a tree:
    /// - Segment: a leaf, with an ID and no children.
    /// - Loop: a node with a loop ID and children.
    /// - All group: a node with no ID and children.
    /// </summary>
    /// <param name="SegmentId">Populated from the class's own [Segment]</param>
    /// <param name="LoopId">Populated from the class's own [Group]</param>
    /// <param name="Children">Populated from the class's own [Pos] properties</param>
    /// <remarks>
    /// A class can fill many slots of the tree: one N3 class is the address in 15 loops (2010AA, 2010AB...), and
    /// Loop_2300_837P sits under both 2000B and 2000C. So a Shape holds only what the class says about itself, the same in
    /// every slot (See each parameter description). What depends on the slot, a segment's position and its loop, comes from the visit.
    /// </remarks>
    private sealed record Shape(string? SegmentId, string? LoopId, PropertyInfo[] Children);

    private static readonly ConcurrentDictionary<Type, Shape> Shapes = new();

    /// <summary>
    /// Represents a segment of a transaction, with its ID, its position and its loop. 
    /// The position is the count <c>IsValid</c> uses for its errors, so the positions 
    /// in our rules' issues and in EdiFabric's agree. The loop is "" outside any loop, 
    /// as for ST and SE.
    /// </summary>
    /// <remarks>
    /// The key is the segment object, compared by reference (<see cref="ReferenceEqualityComparer"/>): "is it the same
    /// object?", not "does it hold the same values?". Two segments often hold the same values, for example two service
    /// lines that both send <c>DTP*472*D8*20241201</c>. They're still two segments, at two positions. Compared by
    /// value, they'd be one key: the second would overwrite the first, and an issue about the first line's DTP would
    /// point at the second line. EdiFabric's template classes don't override <c>Equals</c> today, so the default would
    /// already compare by reference; the comparer keeps it that way if a later version changes that.
    /// </remarks>
    private readonly Dictionary<object, (string Id, int Position, string Loop)> _bySegment =
        new(ReferenceEqualityComparer.Instance);
    private readonly List<(string Id, int Position, string Loop)> _byPosition = [];

    public SegmentIndex(EdiMessage transaction) => Visit(transaction, loop: "");

    /// <summary>
    /// How many segments the transaction has, ST and SE included. 
    /// </summary>
    /// <remarks>
    /// Positions run from 1 to <see cref="Count"/>: ST, which opens the transaction, is first, 
    /// and SE, which closes it, is last. So <see cref="Count"/> is also SE's position.
    /// </remarks>
    public int Count => _byPosition.Count;

    /// <summary>A segment object of this transaction: its ID, its position and its loop.</summary>
    /// <exception cref="ArgumentException">The object isn't a segment of this transaction.</exception>
    public (string Id, int Position, string Loop) this[object segment] =>
        _bySegment.TryGetValue(segment, out var entry)
            ? entry
            : throw new ArgumentException($"This {segment.GetType().Name} isn't a segment of the transaction.", nameof(segment));

    /// <summary>The segment at a position, numbered as <c>IsValid</c> numbers its errors (ST = 1).</summary>
    public (string Id, int Position, string Loop) AtPosition(int position) => _byPosition[position - 1];

    private void Visit(object node, string loop)
    {
        var shape = Shapes.GetOrAdd(node.GetType(), ShapeOf);            // ensure the class's shape is cached, so we don't reflect on it again
        if (shape.SegmentId is { } id)                                   // a segment: register it as a leaf.
        {
            var entry = (id, _byPosition.Count + 1, loop);
            _bySegment[node] = entry;
            _byPosition.Add(entry);
            return;
        }

        loop = shape.LoopId ?? loop;                                     // an All group stays in its parent's loop
        foreach (var property in shape.Children)
        {
            switch (property.GetValue(node))                             // a segment, a loop or an All group, or a list
            {
                case IList list:
                    foreach (var item in list)
                        if (item is not null)
                            Visit(item, loop);
                    break;
                case { } child:
                    Visit(child, loop);
                    break;
            }
        }
    }

    private static Shape ShapeOf(Type type)
    {
        // The ID is the attribute's constructor argument: [Segment("NM1")].
        var segment = type.GetCustomAttributesData().FirstOrDefault(a => a.AttributeType == typeof(SegmentAttribute));
        if (segment is not null)
            return new Shape(segment.ConstructorArguments.FirstOrDefault().Value as string ?? type.Name, null, []);

        // A loop: [Group(typeof(CLM_ClaimInformation_3), "2300")]. Without the ID, the opening segment's ID ("CLM").
        var group = type.GetCustomAttributesData().FirstOrDefault(a => a.AttributeType == typeof(GroupAttribute));
        var loopId = group is null
            ? null
            : group.ConstructorArguments.Skip(1).FirstOrDefault().Value as string
              ?? ShapeOf((Type)group.ConstructorArguments[0].Value!).SegmentId;
        var children = type.GetProperties()
            .Where(property => property.GetCustomAttribute<PosAttribute>() is not null)
            .OrderBy(property => property.GetCustomAttribute<PosAttribute>()!.Pos)
            .ToArray();
        return new Shape(null, loopId, children);
    }
}
