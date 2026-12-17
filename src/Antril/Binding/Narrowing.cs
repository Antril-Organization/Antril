using Antril.Syntax;
using H = Larva.Hir;

namespace Antril.Binding
{
    /// <summary>
    /// Null narrowing: where a local or a parameter of type <c>T?</c> was checked (<c>x != null</c>, <c>x is T</c>,
    /// <c>x.HasValue</c>, or <c>x == null</c> then <c>return</c>), a read of it is a <c>T</c>. It follows <c>if</c>/<c>else</c>,
    /// <c>&amp;&amp;</c>, <c>||</c>, <c>!</c>, <c>?:</c>, <c>loop (condition)</c> and the arms of a <c>switch</c> after <c>null</c>.
    /// Only locals and parameters: a field or a property may change between the check and the use. A variable stops being
    /// known when it is assigned; one assigned in a loop is not known in it (the next turn comes after the assignment), and
    /// one assigned in a lambda is never known (the lambda may run between the check and the use).
    /// </summary>
    internal sealed partial class BodyBinder
    {
        /// <summary>The locals (<c>false</c>) and parameters (<c>true</c>) known not null where binding is.</summary>
        private HashSet<(bool Parameter, int Index)> notNull = [];

        /// <summary>Names assigned in a lambda of this body: never narrowed.</summary>
        private readonly HashSet<string> writtenInLambdas = new(StringComparer.Ordinal);

        /// <summary>The reads narrowed to <c>T</c>, so that what asks about null (<c>??</c>, <c>== null</c>, <c>?.</c>, <c>is</c>) sees the <c>T?</c>.</summary>
        private readonly HashSet<H.Expr> narrowedReads = new(ReferenceEqualityComparer.Instance);

        /// <summary>Above zero while a written place (<c>x = …</c>, <c>x++</c>, <c>&amp;x</c>) is bound: it is the variable, not its value.</summary>
        private int placeDepth;

        /// <summary>The variable assigned by the assignment being bound: still known while its value is (read before the write).</summary>
        private (bool Parameter, int Index)? assigning;

        /// <summary>A read of a local or a parameter: a <c>T</c> where it is known not null.</summary>
        private H.Expr Narrowed(H.Expr read, string name, (bool Parameter, int Index) key)
        {
            if (placeDepth > 0 || read.Type is not H.NullableType { Inner: var inner } || IsError(inner) || !notNull.Contains(key) || writtenInLambdas.Contains(name))
                return read;
            var narrowed = new H.ConvertExpr(read, H.ConversionKind.Unwrap, inner);
            narrowedReads.Add(narrowed);
            return narrowed;
        }

        /// <summary>The read as written (<c>T?</c>) when it was narrowed.</summary>
        private H.Expr Raw(H.Expr value) => value is H.ConvertExpr convert && narrowedReads.Contains(value) ? convert.Value : value;

        /// <summary>The local or parameter a name is (not a <c>&amp;mut</c> one, which reads through a reference).</summary>
        private (bool Parameter, int Index)? Variable(Expr expression)
        {
            if (expression is not NameExpr { Name: var name })
                return null;
            if (LookupLocal(name) is { } local)
                return locals[local].Type is H.ReferenceType ? null : (false, local);
            if (parameters.TryGetValue(name, out int parameter))
                return method.Parameters[parameter] is H.ReferenceType ? null : (true, parameter);
            return null;
        }

        /// <summary>The variables known not null when <paramref name="condition"/> is <paramref name="holds"/>.</summary>
        private HashSet<(bool, int)> Facts(Expr condition, bool holds)
        {
            var known = new HashSet<(bool, int)>();
            // A condition nested deeper than this teaches nothing (a chain of thousands of `&&` would cost its square).
            int depth = 0;
            void Add(Expr condition, bool holds)
            {
                if (++depth > 64)
                    return;
                switch (condition)
                {
                    case UnaryExpr { Operator: UnaryOperator.Not } negation:
                        Add(negation.Operand, !holds);
                        break;
                    case BinaryExpr { Operator: BinaryOperator.LogicalAnd } both when holds:
                        Add(both.Left, true);
                        Add(both.Right, true);
                        break;
                    case BinaryExpr { Operator: BinaryOperator.LogicalOr } either when !holds:
                        Add(either.Left, false);
                        Add(either.Right, false);
                        break;
                    case BinaryExpr { Operator: BinaryOperator.Equal or BinaryOperator.NotEqual } compared when (compared.Operator == BinaryOperator.NotEqual) == holds:
                        if (compared.Right is NullLiteral && Variable(compared.Left) is { } left)
                            known.Add(left);
                        else if (compared.Left is NullLiteral && Variable(compared.Right) is { } right)
                            known.Add(right);
                        break;
                    case IsExpr test when Variable(test.Value) is { } tested && NotNullWhen(test.Pattern) == holds:
                        known.Add(tested);
                        break;
                    case MemberExpr { Name: "HasValue" } member when holds && Variable(member.Target) is { } held:
                        known.Add(held);
                        break;
                }
            }
            Add(condition, holds);
            return known;
        }

        /// <summary>
        /// Whether a value is not null when it matches the pattern (<c>true</c>), when it does not (<c>false</c>: <c>null</c>,
        /// <c>not T</c>), or neither (<c>var x</c>, <c>_</c>).
        /// </summary>
        private static bool? NotNullWhen(Pattern pattern) => pattern switch
        {
            TypePattern { Type: not NullableTypeSyntax } or PositionalPattern or PropertyPattern or RelationalPattern or RangePattern => true,
            ConstantPattern { Value: NullLiteral } => false,
            ConstantPattern => true,
            NotPattern negated => !NotNullWhen(negated.Operand),
            AndPattern both => NotNullWhen(both.Left) == true || NotNullWhen(both.Right) == true ? true : null,
            OrPattern either => NotNullWhen(either.Left) is { } left && NotNullWhen(either.Right) == left ? left : null,
            _ => null,
        };

        /// <summary>Binds with <paramref name="facts"/> known, then forgets them (what the binding assigned stays forgotten).</summary>
        private T Knowing<T>(HashSet<(bool, int)> facts, Func<T> bind)
        {
            var added = facts.Where(notNull.Add).ToList();
            try
            {
                return bind();
            }
            finally
            {
                foreach (var fact in added)
                    notNull.Remove(fact);
            }
        }

        /// <summary>Forgets what is known of the variables <paramref name="node"/> assigns (a loop before its first turn, a try's handlers).</summary>
        private void Forget(Node node)
        {
            foreach (var name in Written(node))
            {
                if (Variable(new NameExpr(name, [], default)) is { } key)
                    notNull.Remove(key);
            }
        }

        /// <summary>The names <paramref name="node"/> assigns, increments or takes the address of.</summary>
        private static IEnumerable<string> Written(Node node) => AstRewriter.Descendants(node).Select(n => n switch
        {
            AssignExpr { Target: NameExpr name } => name.Name,
            UnaryExpr { Operator: UnaryOperator.PreIncrement or UnaryOperator.PreDecrement or UnaryOperator.PostIncrement or UnaryOperator.PostDecrement
                or UnaryOperator.AddressOf or UnaryOperator.BorrowMut, Operand: NameExpr name } => name.Name,
            _ => null,
        }).OfType<string>().Distinct();

        /// <summary>Whether control never reaches the end of <paramref name="statement"/> (it returns, throws, breaks or continues).</summary>
        private static bool Leaves(H.Stmt statement) => statement switch
        {
            H.BreakStmt or H.ContinueStmt => true,
            H.BlockStmt block => block.Statements.Any(Leaves),
            H.IfStmt { Else: { } otherwise } s => Leaves(s.Then) && Leaves(otherwise),
            _ => Terminates(statement),
        };

        /// <summary><c>if</c>: its condition's facts in each branch, and after it those of the branch that goes on.</summary>
        private H.Stmt If(IfStmt s)
        {
            var condition = Condition(s.Condition);
            var start = new HashSet<(bool, int)>(notNull);
            notNull.UnionWith(Facts(s.Condition, true));
            var then = Nested(s.Then);
            var afterThen = notNull;
            notNull = new(start);
            notNull.UnionWith(Facts(s.Condition, false));
            var otherwise = s.Else is { } e ? Nested(e) : null;
            var afterElse = notNull;
            if (Leaves(then))
                notNull = afterElse;
            else if (otherwise is not null && Leaves(otherwise))
                notNull = afterThen;
            else
            {
                afterThen.IntersectWith(afterElse);
                notNull = afterThen;
            }
            return new H.IfStmt(condition, then, otherwise);
        }

        /// <summary>A loop: what it assigns is not known in it, and what its body learns stays in it.</summary>
        private H.Stmt Looping(Stmt loop, Func<H.Stmt> bind)
        {
            Forget(loop);
            var entry = new HashSet<(bool, int)>(notNull);
            try
            {
                return bind();
            }
            finally
            {
                notNull = entry;
            }
        }

        /// <summary>The arms of a switch on <paramref name="subject"/>: each from what was known before it, the value not null in an arm that says so and after a <c>null</c> arm.</summary>
        private void Arms(Expr subject, SwitchArm[] arms, Action<SwitchArm> bind)
        {
            var key = Variable(subject);
            var entry = new HashSet<(bool, int)>(notNull);
            bool afterNull = false;
            foreach (var arm in arms)
            {
                notNull = new(entry);
                if (key is { } k && (afterNull || NotNullWhen(arm.Pattern) == true))
                    notNull.Add(k);
                bind(arm);
                if (arm.Guard is null && arm.Pattern is ConstantPattern { Value: NullLiteral })
                    afterNull = true;
            }
            notNull = entry;
            foreach (var arm in arms)
                Forget(arm);
        }
    }
}
