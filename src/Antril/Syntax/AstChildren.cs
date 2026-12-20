using System.Diagnostics.CodeAnalysis;

namespace Antril.Syntax
{
    // What each node of the syntax tree holds: how it is rebuilt with other nodes in it, and so which its children are
    // (AstRewriter). A node that holds others needs its own here; a test looks at every type of node for what is missing.

    public abstract partial record Node
    {
        /// <summary>
        /// The node with each of its children replaced by what <paramref name="map"/> gives for it, or rebuilt in turn where
        /// that gives null; the same node when nothing changes.
        /// </summary>
        internal virtual Node Rewritten(Func<Node, Node?> map) => this;

        /// <summary>One child (see <see cref="Rewritten"/>): whether it changed.</summary>
        private protected static bool Visit<T>(T node, Func<Node, Node?> map, [NotNullIfNotNull(nameof(node))] out T result) where T : Node?
        {
            result = node;
            if (node is not null)
                result = (T)(map(node) ?? node.Rewritten(map));
            return !ReferenceEquals(result, node);
        }

        /// <summary>A list of children: a new one when any changed.</summary>
        private protected static bool Visit<T>(T[]? nodes, Func<Node, Node?> map, [NotNullIfNotNull(nameof(nodes))] out T[]? result) where T : Node
        {
            result = nodes;
            for (int i = 0; i < (nodes?.Length ?? 0); i++)
            {
                if (!Visit(nodes![i], map, out var changed))
                    continue;
                if (ReferenceEquals(result, nodes))
                    result = (T[])nodes.Clone();
                result![i] = changed;
            }
            return !ReferenceEquals(result, nodes);
        }
    }

    partial record CompilationUnit
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Imports, map, out var imports) | Visit(Members, map, out var members)
            ? this with { Imports = imports, Members = members } : this;
    }

    partial record ImportDirective
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Name, map, out var name) | Visit(Picked, map, out var picked)
            ? this with { Name = name, Picked = picked } : this;
    }

    partial record AttributeSyntax
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Name, map, out var name) | Visit(Arguments, map, out var arguments)
            ? this with { Name = name, Arguments = arguments } : this;
    }

    partial record NamespaceDecl
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Name, map, out var name) | Visit(Members, map, out var members) | Visit(Attributes, map, out var attributes)
            ? this with { Name = name, Members = members, Attributes = attributes } : this;
    }

    partial record TypeDecl
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Generics, map, out var generics) | Visit(Bases, map, out var bases) | Visit(Members, map, out var members)
            | Visit(ExtensionTarget, map, out var extensionTarget) | Visit(Attributes, map, out var attributes)
            ? this with { Generics = generics, Bases = bases, Members = members, ExtensionTarget = extensionTarget, Attributes = attributes } : this;
    }

    partial record GenericParamSyntax
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Constraints, map, out var constraints)
            ? this with { Constraints = constraints } : this;
    }

    partial record StaticLoopDecl
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Members, map, out var members) | Visit(Attributes, map, out var attributes)
            ? this with { Members = members, Attributes = attributes } : this;
    }

    partial record ConstraintSyntax
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type) | Visit(OneOf, map, out var oneOf) | Visit(ConvertsTo, map, out var convertsTo)
            | Visit(Constructor, map, out var constructor) | Visit(Operator, map, out var @operator)
            ? this with { Type = type, OneOf = oneOf, ConvertsTo = convertsTo, Constructor = constructor, Operator = @operator } : this;
    }

    partial record OperatorConstraintSyntax
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Operands, map, out var operands) | Visit(Result, map, out var result)
            ? this with { Operands = operands, Result = result } : this;
    }

    partial record OperatorExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Operands, map, out var operands)
            ? this with { Operands = operands } : this;
    }

    partial record PropertyDecl
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type) | Visit(Accessors, map, out var accessors) | Visit(Attributes, map, out var attributes)
            ? this with { Type = type, Accessors = accessors, Attributes = attributes } : this;
    }

    partial record AccessorSyntax
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Body, map, out var body)
            ? this with { Body = body } : this;
    }

    partial record ParameterSyntax
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type) | Visit(Attributes, map, out var attributes)
            ? this with { Type = type, Attributes = attributes } : this;
    }

    partial record FunctionDecl
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(ReturnType, map, out var returnType) | Visit(Generics, map, out var generics)
            | Visit(Parameters, map, out var parameters) | Visit(Body, map, out var body)
            | Visit(Precedence, map, out var precedence) | Visit(Associativity, map, out var associativity)
            | Visit(ConversionTarget, map, out var conversionTarget) | Visit(Attributes, map, out var attributes)
            ? this with { ReturnType = returnType, Generics = generics, Parameters = parameters, Body = body, Precedence = precedence, Associativity = associativity, ConversionTarget = conversionTarget, Attributes = attributes } : this;
    }

    partial record FieldDecl
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type) | Visit(Initializer, map, out var initializer)
            | Visit(Attributes, map, out var attributes)
            ? this with { Type = type, Initializer = initializer, Attributes = attributes } : this;
    }

    partial record ConstructorDecl
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Parameters, map, out var parameters) | Visit(Body, map, out var body)
            | Visit(BaseArguments, map, out var baseArguments) | Visit(ThisArguments, map, out var thisArguments)
            | Visit(FixedLength, map, out var fixedLength) | Visit(Attributes, map, out var attributes)
            ? this with { Parameters = parameters, Body = body, BaseArguments = baseArguments, ThisArguments = thisArguments, FixedLength = fixedLength, Attributes = attributes } : this;
    }

    partial record EnumMemberDecl
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Value, map, out var value) | Visit(Attributes, map, out var attributes)
            ? this with { Value = value, Attributes = attributes } : this;
    }

    partial record ViewTypeSyntax
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Of, map, out var of)
            ? this with { Of = of } : this;
    }

    partial record NamedTypeSyntax
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Name, map, out var name) | Visit(Arguments, map, out var arguments)
            ? this with { Name = name, Arguments = arguments } : this;
    }

    partial record ArrayTypeSyntax
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Element, map, out var element)
            ? this with { Element = element } : this;
    }

    partial record FixedArrayTypeSyntax
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Element, map, out var element) | Visit(Length, map, out var length)
            ? this with { Element = element, Length = length } : this;
    }

    partial record NullableTypeSyntax
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Inner, map, out var inner)
            ? this with { Inner = inner } : this;
    }

    partial record PointerTypeSyntax
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Target, map, out var target)
            ? this with { Target = target } : this;
    }

    partial record ReferenceTypeSyntax
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Target, map, out var target)
            ? this with { Target = target } : this;
    }

    partial record FuncTypeSyntax
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Parameters, map, out var parameters) | Visit(Result, map, out var result)
            ? this with { Parameters = parameters, Result = result } : this;
    }

    partial record BlockStmt
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Statements, map, out var statements)
            ? this with { Statements = statements } : this;
    }

    partial record StaticLoopStmt
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Body, map, out var body)
            ? this with { Body = body } : this;
    }

    partial record LocalDeclStmt
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type) | Visit(Initializer, map, out var initializer)
            ? this with { Type = type, Initializer = initializer } : this;
    }

    partial record LocalDeclGroup
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Locals, map, out var locals)
            ? this with { Locals = locals } : this;
    }

    partial record ExprStmt
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Expression, map, out var expression)
            ? this with { Expression = expression } : this;
    }

    partial record IfStmt
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Condition, map, out var condition) | Visit(Then, map, out var then) | Visit(Else, map, out var @else)
            ? this with { Condition = condition, Then = then, Else = @else } : this;
    }

    partial record WhileLoop
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Condition, map, out var condition) | Visit(Body, map, out var body)
            ? this with { Condition = condition, Body = body } : this;
    }

    partial record DoLoop
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Body, map, out var body) | Visit(Condition, map, out var condition)
            ? this with { Body = body, Condition = condition } : this;
    }

    partial record RangeLoop
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type) | Visit(From, map, out var from) | Visit(To, map, out var to)
            | Visit(Body, map, out var body)
            ? this with { Type = type, From = from, To = to, Body = body } : this;
    }

    partial record ForLoop
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type) | Visit(Initial, map, out var initial) | Visit(Condition, map, out var condition)
            | Visit(Step, map, out var step) | Visit(Body, map, out var body)
            ? this with { Type = type, Initial = initial, Condition = condition, Step = step, Body = body } : this;
    }

    partial record CounterLoop
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type) | Visit(Start, map, out var start) | Visit(Body, map, out var body)
            ? this with { Type = type, Start = start, Body = body } : this;
    }

    partial record ForeachLoop
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type) | Visit(Collection, map, out var collection) | Visit(Body, map, out var body)
            ? this with { Type = type, Collection = collection, Body = body } : this;
    }

    partial record SwitchArm
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Pattern, map, out var pattern) | Visit(Guard, map, out var guard) | Visit(Body, map, out var body)
            ? this with { Pattern = pattern, Guard = guard, Body = body } : this;
    }

    partial record SwitchStmt
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Value, map, out var value) | Visit(Arms, map, out var arms)
            ? this with { Value = value, Arms = arms } : this;
    }

    partial record CatchClauseSyntax
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type) | Visit(Body, map, out var body)
            ? this with { Type = type, Body = body } : this;
    }

    partial record TryStmt
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Body, map, out var body) | Visit(Catches, map, out var catches) | Visit(Finally, map, out var @finally)
            ? this with { Body = body, Catches = catches, Finally = @finally } : this;
    }

    partial record ThrowStmt
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Value, map, out var value)
            ? this with { Value = value } : this;
    }

    partial record ReturnStmt
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Value, map, out var value)
            ? this with { Value = value } : this;
    }

    partial record DeleteStmt
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Value, map, out var value)
            ? this with { Value = value } : this;
    }

    partial record UnsafeStmt
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Body, map, out var body)
            ? this with { Body = body } : this;
    }

    partial record RegionStmt
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Body, map, out var body)
            ? this with { Body = body } : this;
    }

    partial record CheckedStmt
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Body, map, out var body)
            ? this with { Body = body } : this;
    }

    partial record YieldStmt
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Value, map, out var value)
            ? this with { Value = value } : this;
    }

    partial record NameExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(TypeArguments, map, out var typeArguments)
            ? this with { TypeArguments = typeArguments } : this;
    }

    partial record MemberExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Target, map, out var target) | Visit(TypeArguments, map, out var typeArguments)
            ? this with { Target = target, TypeArguments = typeArguments } : this;
    }

    partial record CallExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Target, map, out var target) | Visit(Arguments, map, out var arguments)
            ? this with { Target = target, Arguments = arguments } : this;
    }

    partial record IndexExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Target, map, out var target) | Visit(Indices, map, out var indices)
            ? this with { Target = target, Indices = indices } : this;
    }

    partial record UnaryExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Operand, map, out var operand)
            ? this with { Operand = operand } : this;
    }

    partial record BinaryExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Left, map, out var left) | Visit(Right, map, out var right)
            ? this with { Left = left, Right = right } : this;
    }

    partial record CustomBinaryExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Left, map, out var left) | Visit(Right, map, out var right)
            ? this with { Left = left, Right = right } : this;
    }

    partial record AssignExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Target, map, out var target) | Visit(Value, map, out var value)
            ? this with { Target = target, Value = value } : this;
    }

    partial record ConditionalExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Condition, map, out var condition) | Visit(Then, map, out var then) | Visit(Else, map, out var @else)
            ? this with { Condition = condition, Then = then, Else = @else } : this;
    }

    partial record CastExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type) | Visit(Operand, map, out var operand)
            ? this with { Type = type, Operand = operand } : this;
    }

    partial record IsExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Value, map, out var value) | Visit(Pattern, map, out var pattern)
            ? this with { Value = value, Pattern = pattern } : this;
    }

    partial record AsExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Value, map, out var value) | Visit(Type, map, out var type)
            ? this with { Value = value, Type = type } : this;
    }

    partial record SwitchExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Value, map, out var value) | Visit(Arms, map, out var arms)
            ? this with { Value = value, Arms = arms } : this;
    }

    partial record NewExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type) | Visit(Arguments, map, out var arguments)
            ? this with { Type = type, Arguments = arguments } : this;
    }

    partial record WithExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Value, map, out var value) | Visit(Changes, map, out var changes)
            ? this with { Value = value, Changes = changes } : this;
    }

    partial record WithChange
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Value, map, out var value)
            ? this with { Value = value } : this;
    }

    partial record NewArrayExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Element, map, out var element) | Visit(Lengths, map, out var lengths)
            ? this with { Element = element, Lengths = lengths } : this;
    }

    partial record ArrayLiteralExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Elements, map, out var elements)
            ? this with { Elements = elements } : this;
    }

    partial record TupleExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Items, map, out var items)
            ? this with { Items = items } : this;
    }

    partial record NameOfTypeExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type)
            ? this with { Type = type } : this;
    }

    partial record TypeOfExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type)
            ? this with { Type = type } : this;
    }

    partial record SizeOfExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type)
            ? this with { Type = type } : this;
    }

    partial record DefaultExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type)
            ? this with { Type = type } : this;
    }

    partial record RangeExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(From, map, out var from) | Visit(To, map, out var to)
            ? this with { From = from, To = to } : this;
    }

    partial record LambdaParameter
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type)
            ? this with { Type = type } : this;
    }

    partial record LambdaExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Parameters, map, out var parameters) | Visit(Body, map, out var body) | Visit(Block, map, out var block)
            ? this with { Parameters = parameters, Body = body, Block = block } : this;
    }

    partial record CheckedExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Value, map, out var value)
            ? this with { Value = value } : this;
    }

    partial record AwaitExpr
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Task, map, out var task)
            ? this with { Task = task } : this;
    }

    partial record ConstantPattern
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Value, map, out var value)
            ? this with { Value = value } : this;
    }

    partial record RelationalPattern
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Value, map, out var value)
            ? this with { Value = value } : this;
    }

    partial record RangePattern
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Low, map, out var low) | Visit(High, map, out var high)
            ? this with { Low = low, High = high } : this;
    }

    partial record TypePattern
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type)
            ? this with { Type = type } : this;
    }

    partial record PositionalPattern
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type) | Visit(Items, map, out var items)
            ? this with { Type = type, Items = items } : this;
    }

    partial record PropertyPattern
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Type, map, out var type) | Visit(Members, map, out var members)
            ? this with { Type = type, Members = members } : this;
    }

    partial record PropertySubpatternSyntax
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Pattern, map, out var pattern)
            ? this with { Pattern = pattern } : this;
    }

    partial record AndPattern
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Left, map, out var left) | Visit(Right, map, out var right)
            ? this with { Left = left, Right = right } : this;
    }

    partial record OrPattern
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Left, map, out var left) | Visit(Right, map, out var right)
            ? this with { Left = left, Right = right } : this;
    }

    partial record NotPattern
    {
        internal override Node Rewritten(Func<Node, Node?> map) =>
            Visit(Operand, map, out var operand)
            ? this with { Operand = operand } : this;
    }
}
