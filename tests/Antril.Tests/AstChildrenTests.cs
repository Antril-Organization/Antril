using System.Reflection;
using System.Runtime.CompilerServices;
using Antril.Syntax;

namespace Antril.Tests;

/// <summary>
/// What each node of the syntax tree says it holds (AstChildren.cs), against its properties: one left out would not be
/// rewritten in templates, derived members or static loops, and nothing else would say so.
/// </summary>
public sealed class AstChildrenTests : CheckedTest
{
    private static readonly Type[] nodes = [.. typeof(Node).Assembly.GetTypes().Where(t => typeof(Node).IsAssignableFrom(t) && !t.IsAbstract)];

    /// <summary>A node a property of <paramref name="type"/> takes (with nothing in it).</summary>
    private static Node Any(Type type) => (Node)RuntimeHelpers.GetUninitializedObject(type.IsAbstract ? nodes.First(type.IsAssignableFrom) : type);

    private static PropertyInfo[] Held(Type type) => [.. type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
        .Where(p => p.SetMethod is not null && typeof(Node).IsAssignableFrom(p.PropertyType.IsArray ? p.PropertyType.GetElementType() : p.PropertyType))];

    [Fact]
    public void Every_node_gives_and_rebuilds_all_it_holds()
    {
        Check("the nodes are found", nodes.Length > 80 && nodes.Sum(n => Held(n).Length) > 120, $"{nodes.Length}");
        foreach (var type in nodes)
        {
            var node = Any(type);
            var held = Held(type);
            Check($"{type.Name}: nothing in it", AstRewriter.Children(node).Count == 0 && ReferenceEquals(AstRewriter.Rewrite(node, _ => null), node));
            var expected = new List<Node>();
            foreach (var property in held)
            {
                if (property.PropertyType.IsArray)
                {
                    var list = Array.CreateInstance(property.PropertyType.GetElementType()!, 2);
                    for (int i = 0; i < 2; i++)
                    {
                        expected.Add(Any(property.PropertyType.GetElementType()!));
                        list.SetValue(expected[^1], i);
                    }
                    property.SetValue(node, list);
                }
                else
                {
                    expected.Add(Any(property.PropertyType));
                    property.SetValue(node, expected[^1]);
                }
            }
            var children = AstRewriter.Children(node);
            Check($"{type.Name}: its children", children.Count == expected.Count && children.Zip(expected).All(c => ReferenceEquals(c.First, c.Second)),
                $"{children.Count} of {expected.Count}: {string.Join(", ", held.Select(p => p.Name))}");
            Check($"{type.Name}: the same node when nothing changes", ReferenceEquals(AstRewriter.Rewrite(node, _ => null), node));
            foreach (var replaced in expected)
            {
                var made = Any(replaced.GetType());
                var copy = AstRewriter.Rewrite(node, n => ReferenceEquals(n, replaced) ? made : null);
                var now = AstRewriter.Children(copy);
                Check($"{type.Name}: one replaced, the rest as they were", copy.GetType() == type && !ReferenceEquals(copy, node)
                    && now.Count == expected.Count && now.Zip(expected).All(c => ReferenceEquals(c.First, ReferenceEquals(c.Second, replaced) ? made : c.Second))
                    && AstRewriter.Children(node).Zip(expected).All(c => ReferenceEquals(c.First, c.Second)));
            }
        }
    }
}
