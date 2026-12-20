namespace Antril.Syntax
{
    /// <summary>
    /// Walks and rebuilds syntax trees, whatever nodes they have: each says what it holds (AstChildren.cs).
    /// </summary>
    public static class AstRewriter
    {
        /// <summary>
        /// The tree with some nodes replaced: <paramref name="map"/> sees every node before its children and returns its
        /// replacement (used as it is), or null to keep the node and rewrite its children.
        /// </summary>
        public static T Rewrite<T>(T node, Func<Node, Node?> map) where T : Node => (T)(map(node) ?? node.Rewritten(map));

        /// <summary>Every node under (and including) <paramref name="root"/>.</summary>
        public static IEnumerable<Node> Descendants(Node root)
        {
            var stack = new Stack<Node>();
            stack.Push(root);
            Func<Node, Node?> push = child =>
            {
                stack.Push(child);
                return child;
            };
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                yield return node;
                node.Rewritten(push);
            }
        }

        /// <summary>
        /// The nodes right under <paramref name="node"/>, in the order <see cref="Descendants"/> pushes them (so it visits
        /// them last to first, each one's descendants together).
        /// </summary>
        public static List<Node> Children(Node node)
        {
            var children = new List<Node>();
            node.Rewritten(child =>
            {
                children.Add(child);
                return child;
            });
            return children;
        }
    }
}
