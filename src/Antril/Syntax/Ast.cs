using System.Numerics;

namespace Antril.Syntax
{
    public abstract partial record Node(TextSpan Span);

    public sealed partial record CompilationUnit(SourceText Source, ImportDirective[] Imports, MemberDecl[] Members, TextSpan Span) : Node(Span);

    public sealed partial record QualifiedName(string[] Parts, TextSpan Span) : Node(Span)
    {
        public override string ToString() => string.Join('.', Parts);
    }

    /// <summary>
    /// <c>import D;</c> (every name of the namespace), <c>import D as X;</c> (the namespace by another name: <c>X.Type</c>),
    /// <c>import A, B from D;</c> (only those names of it) and <c>import A, B from D as E, F;</c> (those names, each by the
    /// alias in its place). <see cref="Name"/> is the namespace.
    /// </summary>
    public sealed partial record ImportDirective(QualifiedName Name, TextSpan Span) : Node(Span)
    {
        /// <summary>The namespace's alias (<c>import D as X</c>), or null.</summary>
        public string? Alias { get; init; }
        public TextSpan AliasSpan { get; init; }

        /// <summary>The names taken from the namespace (<c>import A, B from D</c>); empty when it is imported whole.</summary>
        public ImportedName[] Picked { get; init; } = [];
    }

    /// <summary>A name an import takes from a namespace, and the name it has here (its alias, or its own).</summary>
    public sealed partial record ImportedName(string Name, string? Alias, TextSpan Span, TextSpan AliasSpan) : Node(Span)
    {
        public string Visible => Alias ?? Name;
    }

    [Flags]
    public enum Modifiers : uint
    {
        None = 0,
        Public = 1 << 0, Friendly = 1 << 1, Internal = 1 << 2, Inherited = 1 << 3, File = 1 << 4, Private = 1 << 5,
        Fixed = 1 << 6, Readonly = 1 << 7, Static = 1 << 8, Virtual = 1 << 9, Override = 1 << 10,
        Extern = 1 << 11, Unsafe = 1 << 12, Final = 1 << 13, Async = 1 << 14,
        /// <summary><c>reactive</c> field, <c>computed</c> property, <c>reacts</c> method (System.Reactive).</summary>
        Reactive = 1 << 15, Computed = 1 << 16, Reacts = 1 << 17,
        /// <summary><c>const</c>: a value known when compiling (a field of a namespace or a type, or a local).</summary>
        Const = 1 << 18,
        /// <summary><c>derive</c>: an interface's member written once, generated into every type that implements the interface.</summary>
        Derive = 1 << 19,
        Access = Public | Friendly | Internal | Inherited | File | Private,
    }

    public sealed partial record AttributeSyntax(QualifiedName Name, Expr[] Arguments, TextSpan Span) : Node(Span);

    // ── Declarations ───────────────────────────────────────

    public abstract partial record MemberDecl(AttributeSyntax[] Attributes, Modifiers Modifiers, TextSpan Span) : Node(Span);

    /// <summary><c>into namespace A.B { … }</c>.</summary>
    public sealed partial record NamespaceDecl(QualifiedName Name, MemberDecl[] Members, TextSpan Span) : MemberDecl([], Modifiers.None, Span);

    /// <summary>How a type was declared: <c>class</c>, <c>base class</c> (abstract), <c>record class</c>, <c>value</c>, …</summary>
    public enum TypeKind : byte { Class, BaseClass, RecordClass, Value, Interface, Enum, BitflagEnum, Extension, RecordValue }

    public sealed partial record TypeDecl(AttributeSyntax[] Attributes, Modifiers Modifiers, TypeKind Kind, string Name, TextSpan NameSpan,
        GenericParamSyntax[] Generics, TypeSyntax[] Bases, MemberDecl[] Members, TextSpan Span) : MemberDecl(Attributes, Modifiers, Span)
    {
        /// <summary>
        /// "Attribute" for <c>attribute Tag</c>, "Exception" for <c>exception NotFound</c>: the class (named with that ending)
        /// derives from <c>System.Attribute</c> / <c>System.Exception</c> unless it names a class of that kind as its base.
        /// </summary>
        public string? Implied { get; init; }

        /// <summary>The view's superclass, used only when the declared bases are all interfaces.</summary>
        internal TypeSyntax? ViewBase { get; init; }

        /// <summary>The separate span of the view declaration whose members were joined to this type.</summary>
        internal TextSpan? ViewSpan { get; init; }

        /// <summary>An extension block's extended type (<c>ext(i32 x)</c>: <c>i32</c>) and receiver name (<c>x</c>; null in <c>static ext(i32)</c>).</summary>
        public TypeSyntax? ExtensionTarget { get; init; }
        public string? ExtensionReceiver { get; init; }
    }

    public sealed partial record GenericParamSyntax(string Name, TextSpan Span) : Node(Span)
    {
        public ConstraintSyntax[] Constraints { get; init; } = [];

        /// <summary><c>T...</c>: a pack, any number of types (the last parameter of a variadic template).</summary>
        public bool Variadic { get; init; }
    }

    /// <summary>
    /// <c>static loop (E in T) { members }</c> in a variadic template: its members once per type of the pack, with
    /// <c>E</c> that type and each name numbered (<c>T item;</c> gives <c>item0</c>, <c>item1</c>…).
    /// </summary>
    public sealed partial record StaticLoopDecl(string Name, string Pack, MemberDecl[] Members, TextSpan Span) : MemberDecl([], Modifiers.None, Span)
    {
        /// <summary>The number of the first element's members (<c>from 1</c>: <c>Item1</c>, <c>Item2</c>…); 0 by default.</summary>
        public int First { get; init; }
    }

    /// <summary>
    /// One constraint of a type parameter: a type (an interface or base class), a word for a group of types (<c>copy</c>,
    /// <c>class</c>, <c>value</c>, <c>integer</c>…), or a list of the types allowed (<c>[u8, u16]</c>).
    /// </summary>
    public sealed partial record ConstraintSyntax(TypeSyntax? Type, string? Word, TypeSyntax[]? OneOf, TextSpan Span) : Node(Span)
    {
        /// <summary><c>T : (i64)T</c>: the parameter converts to this type (explicitly).</summary>
        public TypeSyntax? ConvertsTo { get; init; }
        /// <summary><c>T : new(i32, str)</c>: a constructor with these parameter types (<c>new()</c>: none).</summary>
        public TypeSyntax[]? Constructor { get; init; }
        /// <summary><c>T : fixed(N)</c>: a type of exactly N bytes.</summary>
        public int? FixedSize { get; init; }
        /// <summary><c>T : op +(T, T) : T</c>: the argument supports the operator.</summary>
        public OperatorConstraintSyntax? Operator { get; init; }
    }

    /// <summary>
    /// <c>op +(T, T) : T</c>, <c>left op -(T) : T</c>, <c>right op !(T) : T</c>: an operator a type argument must have,
    /// with its operands and result in terms of the parameter (<c>left</c> is a prefix operator, the default for one
    /// operand; <c>right</c> a postfix one).
    /// </summary>
    public sealed partial record OperatorConstraintSyntax(string Symbol, bool Postfix, TypeSyntax[] Operands, TypeSyntax Result, TextSpan Span) : Node(Span);

    /// <summary>An operator of the program's own (<c>a ^^ b</c>, <c>a!</c> with <c>right op !</c>), resolved by the operands' types.</summary>
    public sealed partial record OperatorExpr(string Symbol, Expr[] Operands, bool Postfix, TextSpan Span) : Expr(Span);

    /// <summary><c>T Name { get => …; set { … } }</c>; an accessor without a body (<c>get;</c>) is backed by a hidden field.</summary>
    public sealed partial record PropertyDecl(AttributeSyntax[] Attributes, Modifiers Modifiers, TypeSyntax Type, string Name, TextSpan NameSpan,
        AccessorSyntax[] Accessors, TextSpan Span) : MemberDecl(Attributes, Modifiers, Span);

    public sealed partial record AccessorSyntax(bool IsGetter, Modifiers Modifiers, BlockStmt? Body, TextSpan Span) : Node(Span)
    {
        /// <summary><c>base get;</c>: declared without a body for the implementing types to write (an interface's).</summary>
        public bool IsAbstract { get; init; }
    }

    public sealed partial record ParameterSyntax(TypeSyntax Type, string Name, TextSpan Span) : Node(Span)
    {
        /// <summary>The attributes written before it (<c>[Tag("n")] i32 n</c>).</summary>
        public AttributeSyntax[] Attributes { get; init; } = [];

        /// <summary><c>variadic T[] rest</c>: the last parameter, which takes any number of arguments as its array.</summary>
        public bool Variadic { get; init; }
    }

    /// <summary><c>Name(params) : Result</c> with a body (a block or <c>=&gt; e;</c>), or <c>;</c> (abstract, extern).</summary>
    public sealed partial record FunctionDecl(AttributeSyntax[] Attributes, Modifiers Modifiers, TypeSyntax ReturnType, string Name, TextSpan NameSpan,
        GenericParamSyntax[] Generics, ParameterSyntax[] Parameters, BlockStmt? Body, TextSpan Span) : MemberDecl(Attributes, Modifiers, Span)
    {
        public string? ExternName { get; init; }
        /// <summary>An operator's symbol (<c>op ^^</c>), its form, and its precedence and associativity as written.</summary>
        public string? OperatorSymbol { get; init; }
        public OperatorForm Form { get; init; }
        public Expr? Precedence { get; init; }
        public Expr? Associativity { get; init; }
        /// <summary>A conversion's target (<c>op (i64)(Money m)</c>): the method's result type.</summary>
        public TypeSyntax? ConversionTarget { get; init; }
    }

    public sealed partial record FieldDecl(AttributeSyntax[] Attributes, Modifiers Modifiers, TypeSyntax Type, string Name, TextSpan NameSpan, Expr? Initializer, TextSpan Span)
        : MemberDecl(Attributes, Modifiers, Span);

    /// <summary><c>new(params) [: base(args) | : (args)] { … }</c>, or <c>new(T a, U b);</c> storing each parameter in its field.</summary>
    public sealed partial record ConstructorDecl(AttributeSyntax[] Attributes, Modifiers Modifiers, ParameterSyntax[] Parameters, BlockStmt Body, TextSpan Span)
        : MemberDecl(Attributes, Modifiers, Span)
    {
        public Expr[]? BaseArguments { get; init; }
        public Expr[]? ThisArguments { get; init; }
        /// <summary><c>: fixed(n)</c>: the length of the class's <c>fixed T[]</c> field, from the parameters (before the object exists).</summary>
        public Expr? FixedLength { get; init; }
        /// <summary><c>new(i32 x, i32 y);</c>: no body; each parameter goes into the field of its name (the rest to <c>: base(…)</c>).</summary>
        public bool Bodiless { get; init; }
        public TextSpan HeadSpan { get; init; }
    }

    public sealed partial record EnumMemberDecl(AttributeSyntax[] Attributes, string Name, Expr? Value, TextSpan Span) : MemberDecl(Attributes, Modifiers.None, Span);

    // ── Types ──────────────────────────────────────────────

    public abstract partial record TypeSyntax(TextSpan Span) : Node(Span);

    public sealed partial record PrimitiveTypeSyntax(TokenKind Keyword, TextSpan Span) : TypeSyntax(Span);

    public sealed partial record VoidTypeSyntax(TextSpan Span) : TypeSyntax(Span);

    /// <summary>
    /// In code written for a view: the type of <see cref="Of"/> (<c>$type(x)</c>), or of its elements when
    /// <see cref="Element"/> (<c>$element(items)</c>: what a loop over it gives). Bound where it stands, with its locals.
    /// </summary>
    public sealed partial record ViewTypeSyntax(Expr Of, bool Element, TextSpan Span) : TypeSyntax(Span);

    public sealed partial record NamedTypeSyntax(QualifiedName Name, TypeSyntax[] Arguments, TextSpan Span) : TypeSyntax(Span);

    public sealed partial record ArrayTypeSyntax(TypeSyntax Element, int Rank, TextSpan Span) : TypeSyntax(Span);

    /// <summary>An inline array of a fixed length: <c>u8[4]</c>, <c>u8[sizeof(T)]</c>, <c>u8[2 * sizeof(T)]</c> (a <c>fixed</c> field).</summary>
    public sealed partial record FixedArrayTypeSyntax(TypeSyntax Element, Expr Length, TextSpan Span) : TypeSyntax(Span);

    public sealed partial record NullableTypeSyntax(TypeSyntax Inner, TextSpan Span) : TypeSyntax(Span);

    public sealed partial record PointerTypeSyntax(TypeSyntax Target, TextSpan Span) : TypeSyntax(Span);

    public sealed partial record ReferenceTypeSyntax(TypeSyntax Target, bool Mutable, TextSpan Span) : TypeSyntax(Span);

    /// <summary><c>func&lt;T1, T2&gt; : R</c> (no <c>: R</c>: nothing returned): a function value's type.</summary>
    public sealed partial record FuncTypeSyntax(TypeSyntax[] Parameters, TypeSyntax? Result, TextSpan Span) : TypeSyntax(Span)
    {
        /// <summary><c>func*&lt;T1, T2&gt; : R</c>: the address of a C function (or of a static function C may call).</summary>
        public bool Native { get; init; }
    }

    // ── Statements ─────────────────────────────────────────

    public abstract partial record Stmt(TextSpan Span) : Node(Span);

    public sealed partial record BlockStmt(Stmt[] Statements, TextSpan Span) : Stmt(Span)
    {
        /// <summary>The field this is the copy for, of a <c>static loop (field …)</c>: where the copy's errors are told when the loop is a library's.</summary>
        public FieldPlace? Copied { get; init; }
    }

    /// <summary>A field as its type writes it.</summary>
    public sealed partial record FieldPlace(string Name, SourceText Source, TextSpan Span);

    /// <summary>
    /// <c>static loop (E in T) body</c> in a variadic template: the body once per type of the pack, with <c>E</c> that type
    /// and the pack's fields and parameters naming that type's (<c>item</c> is <c>item0</c>, then <c>item1</c>…).
    /// </summary>
    public sealed partial record StaticLoopStmt(string Name, string Pack, Stmt Body, TextSpan Span) : Stmt(Span)
    {
        /// <summary>
        /// <c>static loop (field F f in TSelf)</c> in a <c>derive</c> member: the body once per field of the implementing
        /// type, with <c>F</c> (<see cref="Name"/>) the field's type and <c>f</c> (this) the field. Null for a pack's loop.
        /// </summary>
        public string? Field { get; init; }
    }

    public sealed partial record LocalDeclStmt(TypeSyntax Type, string Name, TextSpan NameSpan, Expr? Initializer, TextSpan Span) : Stmt(Span)
    {
        /// <summary><c>const T name = value;</c>: a local whose value is known when compiling, never changed.</summary>
        public bool IsConst { get; init; }
    }

    /// <summary><c>T a, b = 1;</c>: locals declared in order in the enclosing scope.</summary>
    public sealed partial record LocalDeclGroup(LocalDeclStmt[] Locals, TextSpan Span) : Stmt(Span);

    public sealed partial record ExprStmt(Expr Expression, TextSpan Span) : Stmt(Span);

    public sealed partial record IfStmt(Expr Condition, Stmt Then, Stmt? Else, TextSpan Span) : Stmt(Span)
    {
        /// <summary><c>static if (…)</c>: decided when a <c>derive</c> member is generated (its condition is known then); only the branch taken is kept.</summary>
        public bool Static { get; init; }
    }

    /// <summary><c>loop (condition) body</c>.</summary>
    public sealed partial record WhileLoop(Expr Condition, Stmt Body, TextSpan Span) : Stmt(Span);

    /// <summary><c>do body loop (condition);</c>.</summary>
    public sealed partial record DoLoop(Stmt Body, Expr Condition, TextSpan Span) : Stmt(Span);

    /// <summary><c>loop (T i = a..b) body</c> (<c>..=</c> includes b).</summary>
    public sealed partial record RangeLoop(TypeSyntax Type, string Name, Expr From, Expr To, bool Inclusive, Stmt Body, TextSpan Span) : Stmt(Span);

    /// <summary><c>loop (T i = start; condition; step) body</c>.</summary>
    public sealed partial record ForLoop(TypeSyntax Type, string Name, Expr Initial, Expr Condition, Expr Step, Stmt Body, TextSpan Span) : Stmt(Span);

    /// <summary><c>loop (T i = start) body</c>: counts up from start, forever (until a break).</summary>
    public sealed partial record CounterLoop(TypeSyntax Type, string Name, Expr Start, Stmt Body, TextSpan Span) : Stmt(Span);

    /// <summary><c>loop (T x in collection) body</c>.</summary>
    public sealed partial record ForeachLoop(TypeSyntax Type, string Name, Expr Collection, Stmt Body, TextSpan Span) : Stmt(Span);

    public sealed partial record SwitchArm(Pattern Pattern, Expr? Guard, Node Body, TextSpan Span) : Node(Span);

    public sealed partial record SwitchStmt(Expr Value, SwitchArm[] Arms, TextSpan Span) : Stmt(Span);

    public sealed partial record CatchClauseSyntax(TypeSyntax? Type, string? Name, BlockStmt Body, TextSpan Span) : Node(Span);

    public sealed partial record TryStmt(BlockStmt Body, CatchClauseSyntax[] Catches, BlockStmt? Finally, TextSpan Span) : Stmt(Span);

    /// <summary><c>throw value;</c>, or <c>throw;</c> inside a catch (the exception being handled).</summary>
    public sealed partial record ThrowStmt(Expr? Value, TextSpan Span) : Stmt(Span);

    public sealed partial record ReturnStmt(Expr? Value, TextSpan Span) : Stmt(Span);

    public sealed partial record BreakStmt(TextSpan Span) : Stmt(Span);

    public sealed partial record ContinueStmt(TextSpan Span) : Stmt(Span);

    public sealed partial record DeleteStmt(Expr Value, TextSpan Span) : Stmt(Span);

    public sealed partial record UnsafeStmt(BlockStmt Body, TextSpan Span) : Stmt(Span);

    /// <summary><c>region { … }</c>: under arena collection, what the block allocates is freed (destructors first) when it ends.</summary>
    public sealed partial record RegionStmt(BlockStmt Body, TextSpan Span) : Stmt(Span);

    /// <summary><c>checked { … }</c> (Checked) or <c>unchecked { … }</c>.</summary>
    public sealed partial record CheckedStmt(BlockStmt Body, bool Checked, TextSpan Span) : Stmt(Span);

    /// <summary><c>yield value;</c> (the next value of an iterator), or <c>yield break;</c> (Value null: no more values).</summary>
    public sealed partial record YieldStmt(Expr? Value, TextSpan Span) : Stmt(Span);

    // ── Expressions ────────────────────────────────────────

    public abstract partial record Expr(TextSpan Span) : Node(Span);

    public sealed partial record IntegerLiteral(BigInteger Value, TextSpan Span) : Expr(Span)
    {
        /// <summary>The type suffix written (<c>12u32</c>), or null: the literal takes the type expected of it.</summary>
        public string? Suffix { get; init; }
    }

    public sealed partial record FloatLiteral(double Value, TextSpan Span) : Expr(Span)
    {
        /// <summary>The type suffix written (<c>1.5f32</c>), or null: <c>f64</c>, or <c>f32</c> when that is expected.</summary>
        public string? Suffix { get; init; }

        /// <summary>The literal's text as written (separators and suffix included, a leading '-' when negated): f16, f128 and f256 literals are read from it exactly.</summary>
        public string? Text { get; init; }
    }

    public sealed partial record BoolLiteral(bool Value, TextSpan Span) : Expr(Span);

    public sealed partial record CharLiteral(string Value, TextSpan Span) : Expr(Span);

    public sealed partial record StringLiteral(string Value, TextSpan Span) : Expr(Span);

    public sealed partial record NullLiteral(TextSpan Span) : Expr(Span);

    /// <summary><c>$resource("name")</c>: the bytes of a resource built into the program, as a new <c>u8[]</c>.</summary>
    public sealed partial record ResourceLiteral(string Name, TextSpan Span) : Expr(Span);

    public sealed partial record NameExpr(string Name, TypeSyntax[] TypeArguments, TextSpan Span) : Expr(Span);

    public sealed partial record MemberExpr(Expr Target, string Name, TypeSyntax[] TypeArguments, TextSpan Span) : Expr(Span)
    {
        /// <summary><c>a?.b</c>.</summary>
        public bool NullConditional { get; init; }
        public TextSpan NameSpan { get; init; }
    }

    public sealed partial record CallExpr(Expr Target, Expr[] Arguments, TextSpan Span) : Expr(Span);

    public sealed partial record IndexExpr(Expr Target, Expr[] Indices, TextSpan Span) : Expr(Span);

    public enum UnaryOperator : byte { Negate, Not, Complement, PreIncrement, PreDecrement, PostIncrement, PostDecrement, AddressOf, Dereference, BorrowMut, NotNull }

    public sealed partial record UnaryExpr(UnaryOperator Operator, Expr Operand, TextSpan Span) : Expr(Span);

    public enum BinaryOperator : byte
    {
        Add, Subtract, Multiply, Divide, Remainder, And, Or, Xor, ShiftLeft, ShiftRight,
        Equal, NotEqual, Less, LessEqual, Greater, GreaterEqual, LogicalAnd, LogicalOr, Coalesce,
    }

    public sealed partial record BinaryExpr(BinaryOperator Operator, Expr Left, Expr Right, TextSpan Span) : Expr(Span);

    /// <summary>A binary operator the program declares (<c>a &lt;+&gt; b</c>).</summary>
    public sealed partial record CustomBinaryExpr(string Symbol, Expr Left, Expr Right, TextSpan Span) : Expr(Span);

    /// <summary><c>target = value</c>, or <c>target op= value</c>.</summary>
    public sealed partial record AssignExpr(BinaryOperator? Operator, Expr Target, Expr Value, TextSpan Span) : Expr(Span);

    public sealed partial record ConditionalExpr(Expr Condition, Expr Then, Expr Else, TextSpan Span) : Expr(Span);

    public sealed partial record CastExpr(TypeSyntax Type, Expr Operand, TextSpan Span) : Expr(Span);

    public sealed partial record IsExpr(Expr Value, Pattern Pattern, TextSpan Span) : Expr(Span);

    public sealed partial record AsExpr(Expr Value, TypeSyntax Type, TextSpan Span) : Expr(Span);

    public sealed partial record SwitchExpr(Expr Value, SwitchArm[] Arms, TextSpan Span) : Expr(Span);

    public sealed partial record NewExpr(TypeSyntax Type, Expr[] Arguments, TextSpan Span) : Expr(Span);

    /// <summary><c>value with { Name = expr, … }</c>: a copy of a record with some fields replaced.</summary>
    public sealed partial record WithExpr(Expr Value, WithChange[] Changes, TextSpan Span) : Expr(Span);

    public sealed partial record WithChange(string Name, TextSpan NameSpan, Expr Value, TextSpan Span) : Node(Span);

    public sealed partial record NewArrayExpr(TypeSyntax Element, Expr[] Lengths, TextSpan Span) : Expr(Span);

    public sealed partial record ArrayLiteralExpr(Expr[] Elements, TextSpan Span) : Expr(Span);
    /// <summary><c>(a, b, c)</c>: a <c>System.ValueTuple</c> of the items (two or more).</summary>
    public sealed partial record TupleExpr(Expr[] Items, TextSpan Span) : Expr(Span);
    /// <summary><c>nameof(i32)</c>, <c>nameof(List&lt;T&gt;)</c>, <c>nameof(T[])</c>: a type that is more than a name, by its name.</summary>
    public sealed partial record NameOfTypeExpr(TypeSyntax Type, TextSpan Span) : Expr(Span);

    public sealed partial record TypeOfExpr(TypeSyntax Type, TextSpan Span) : Expr(Span);

    public sealed partial record SizeOfExpr(TypeSyntax Type, TextSpan Span) : Expr(Span);

    public sealed partial record DefaultExpr(TypeSyntax Type, TextSpan Span) : Expr(Span);

    public sealed partial record RangeExpr(Expr From, Expr To, bool Inclusive, TextSpan Span) : Expr(Span);

    /// <summary>A lambda's parameter: its type may be left to the function type it goes to.</summary>
    public sealed partial record LambdaParameter(TypeSyntax? Type, string Name, TextSpan Span) : Node(Span);

    /// <summary><c>x =&gt; e</c>, <c>(x, y) =&gt; e</c>, <c>(i32 x) =&gt; { … }</c>: a function value (the body an expression or a block).</summary>
    public sealed partial record LambdaExpr(LambdaParameter[] Parameters, Expr? Body, BlockStmt? Block, TextSpan Span) : Expr(Span);

    /// <summary><c>checked(e)</c> (Checked) or <c>unchecked(e)</c>.</summary>
    public sealed partial record CheckedExpr(Expr Value, bool Checked, TextSpan Span) : Expr(Span);

    /// <summary><c>await task</c>: in an <c>async</c> function, the task's result once it is done (pausing until then).</summary>
    public sealed partial record AwaitExpr(Expr Task, TextSpan Span) : Expr(Span);

    // ── Patterns ───────────────────────────────────────────

    public abstract partial record Pattern(TextSpan Span) : Node(Span);

    public sealed partial record DiscardPattern(TextSpan Span) : Pattern(Span);

    public sealed partial record ConstantPattern(Expr Value, TextSpan Span) : Pattern(Span);

    public sealed partial record RelationalPattern(BinaryOperator Operator, Expr Value, TextSpan Span) : Pattern(Span);

    public sealed partial record RangePattern(Expr Low, Expr High, bool Inclusive, TextSpan Span) : Pattern(Span);

    /// <summary><c>T</c> or <c>T name</c>.</summary>
    public sealed partial record TypePattern(TypeSyntax Type, string? Name, TextSpan Span) : Pattern(Span);

    /// <summary><c>var name</c>.</summary>
    public sealed partial record BindingPattern(string Name, TextSpan Span) : Pattern(Span);

    /// <summary><c>T(p, q)</c> or <c>(p, q)</c>: the positions (the fields in order, or what <c>Deconstruct</c> gives) match.</summary>
    public sealed partial record PositionalPattern(TypeSyntax? Type, Pattern[] Items, TextSpan Span) : Pattern(Span);

    /// <summary><c>T { A: p, B: q }</c> or <c>{ A: p }</c>: the named fields or properties match.</summary>
    public sealed partial record PropertyPattern(TypeSyntax? Type, PropertySubpatternSyntax[] Members, TextSpan Span) : Pattern(Span);

    public sealed partial record PropertySubpatternSyntax(string Name, TextSpan NameSpan, Pattern Pattern, TextSpan Span) : Node(Span);

    public sealed partial record AndPattern(Pattern Left, Pattern Right, TextSpan Span) : Pattern(Span);

    public sealed partial record OrPattern(Pattern Left, Pattern Right, TextSpan Span) : Pattern(Span);

    public sealed partial record NotPattern(Pattern Operand, TextSpan Span) : Pattern(Span);
}
