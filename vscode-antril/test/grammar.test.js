const test = require('node:test');
const assert = require('node:assert/strict');
const path = require('node:path');
const { load, flatten, expressions, tokenize, scopesOf } = require('./textmate');

const grammar = load(path.join(__dirname, '..', 'syntaxes', 'antril.tmLanguage.json'));

const program = `
/// Shapes and their areas.
import System;
import List<T> from System.Collections;
into namespace Shapes
{
    bitflag enum Sides { None, Left, Right }
    interface IShape { Area() : f64; }
    record value Point(i32 x, i32 y);
    exception Empty;
    [Serializable]
    base class Shape : IShape
    {
    public:
        const i32 Limit = 0x1F_u8;
        virtual Area() : f64 => 0.5e3;
        static Sum(variadic f64[] parts) : f64
        {
            f64 total = 0; // running
            loop (f64 part in parts) { total += part; }
            return total;
        }
    }
    ext(Shape s) { public: Twice() : f64 => s.Area() * 2; }
    left op +(Point a, Point b) : Point => new Point(a.x + b.x, a.y + b.y);
    Main() : i32
    {
        Shape? shape = null;
        str text = "area\\n" + 'c';
        if (shape is Shape known && text != "") { Console.WriteLine(known.Area()); }
        Type type = typeof(Shape);
        i32 size = sizeof(Point);
        str line = $"{text.Length,4:D2} {{x}} {(shape is null ? 1 : 0)} {$"[{all.Count}]"} {text ?? "none"}\\t end";
        Shape after = shape;
        List<Shape> all = new List<Shape>();
        /* nothing
           more */
        try { throw new Empty(); } catch (Empty e) { return 1; }
        return 0;
    }
}
`;

const lines = tokenize(grammar, program);
const has = (word, scope, occurrence = 1) => {
    const scopes = scopesOf(lines, word, occurrence);
    assert.ok(scopes.some(s => s.startsWith(scope)), `${word}: ${scope} expected, it is ${scopes.join(' ') || 'plain'}`);
};
const hasNot = (word, scope, occurrence = 1) => {
    const scopes = scopesOf(lines, word, occurrence);
    assert.ok(!scopes.some(s => s.startsWith(scope)), `${word}: no ${scope} expected, it is ${scopes.join(' ')}`);
};

test('every include names a rule of the grammar, and every expression is one the engine reads', () => {
    flatten(grammar, grammar.patterns);
    for (const rule of Object.values(grammar.repository))
        flatten(grammar, [rule]);
    for (const { where, source } of expressions(grammar))
        assert.doesNotThrow(() => new RegExp(source, 'd'), `${where}: ${source}`);
});

test('comments, strings, characters and numbers', () => {
    has('/// Shapes', 'comment.line.documentation');
    has('// running', 'comment.line.double-slash');
    has('/* nothing', 'comment.block');
    has('more */', 'comment.block');
    hasNot('try {', 'comment');
    has('"area', 'string.quoted.double');
    has('\\n', 'constant.character.escape');
    has("'c'", 'string.quoted.single');
    has('0x1F_u8', 'constant.numeric.hex');
    has('0.5e3', 'constant.numeric.decimal');
    hasNot('+ \'c\'', 'string');
});

test('declarations: what is declared is a type, with the word that declares it', () => {
    has('import System', 'keyword.other');
    has('System;', 'entity.name.namespace');
    has('into namespace', 'keyword.other');
    has('Shapes', 'entity.name.namespace', 2);
    has('bitflag enum', 'storage.type');
    has('Sides', 'entity.name.type');
    has('interface IShape', 'storage.type');
    has('IShape', 'entity.name.type');
    has('record value', 'storage.type');
    has('Point(i32', 'entity.name.type');
    has('exception Empty', 'storage.type');
    has('Empty;', 'entity.name.type');
    has('base class', 'storage.type');
    has('Shape :', 'entity.name.type');
    has('Serializable', 'entity.name.type.attribute');
    has('ext(Shape', 'storage.type');
    has('op +', 'storage.type.operator');
    has('left op', 'storage.modifier');
});

test('words: control, modifiers, sections, constants and primitive types', () => {
    has('public:', 'storage.modifier.access');
    for (const word of ['const i32', 'virtual Area', 'static Sum', 'variadic f64'])
        has(word, 'storage.modifier');
    for (const word of ['loop (', 'in parts', 'return total', 'if (', 'try {', 'throw new', 'catch ('])
        has(word, 'keyword.control');
    has('new Point', 'keyword.operator.new');
    has('is Shape', 'keyword.operator.expression.pattern');
    // typeof and sizeof read as keywords, as nameof does (its semantic token is a keyword): not as operators.
    has('typeof(', 'keyword.other.typeof');
    hasNot('typeof(', 'keyword.operator');
    has('sizeof(', 'keyword.other.sizeof');
    hasNot('sizeof(', 'keyword.operator');
    has('Point);', 'entity.name.type');
    has('null;', 'constant.language');
    for (const word of ['i32 Limit', 'f64 =>', 'f64[] parts', 'str text'])
        has(word, 'storage.type.primitive');
});

test('names: a call is a function, a type where a type is written', () => {
    has('Area() : f64 => 0.5e3', 'entity.name.function');
    has('Sum(', 'entity.name.function');
    has('WriteLine(', 'entity.name.function');
    has('Console.', 'entity.name.type');
    has('Shape? shape', 'entity.name.type');
    has('Shape known', 'entity.name.type');
    has('Shape);', 'entity.name.type');
    has('List<Shape> all', 'entity.name.type');
    has('Shape> all', 'entity.name.type');
    has('Type type', 'entity.name.type');
    has('Empty e', 'entity.name.type');
    for (const word of ['total = 0', 'shape = null', 'text = "area', 'known &&'])
        hasNot(word, 'entity.name');
    // A control word before a parenthesis is no call.
    hasNot('if (', 'entity.name.function');
    hasNot('loop (f64', 'entity.name.function');
    hasNot('catch (', 'entity.name.function');
    hasNot('typeof(', 'entity.name.function');
});

test('interpolated strings: the text is a string, the holes are code', () => {
    has('$"{text', 'string.quoted.double');
    for (const code of ['text.Length', 'shape is null', 'all.Count', 'text ?? '])
        hasNot(code, 'string');
    has('is null', 'keyword.operator.expression.pattern');
    has('1 : 0', 'constant.numeric');
    has('D2}', 'constant.other.format');
    has('{{x}}', 'constant.character.escape');
    has('[{all', 'string.quoted.double');
    has(']"}', 'string.quoted.double');
    has('}]"}', 'punctuation.definition.interpolation.end');
    has('{text ??', 'punctuation.section.embedded.begin');
    has('"none"', 'string.quoted.double');
    has('\\t end', 'constant.character.escape');
    has(' end";', 'string.quoted.double');
    // The line after is code again.
    has('Shape after', 'entity.name.type');
    hasNot('Shape after', 'string');
    hasNot('after = shape', 'meta.interpolation');
});

test('operators and punctuation', () => {
    has('=> 0.5e3', 'keyword.operator.arrow');
    has('+= part', 'keyword.operator.assignment');
    has('!= ""', 'keyword.operator.comparison');
    has('&& text', 'keyword.operator.logical');
    has('; // running', 'punctuation.terminator.statement');
});

test('an unfinished interpolation releases the following declaration', () => {
    for (const hole of ['{value', '{(value', '{items[0', '{ { value']) {
        const tokens = tokenize(grammar, '$"text ' + hole + '\nclass After {}');
        const after = scopesOf(tokens, 'After');
        assert.ok(after.includes('entity.name.type.antril'), hole);
        assert.ok(!after.includes('meta.interpolation.antril'), hole);
    }
});

test('words that are keywords only where they stand, base and this, and members read through a dot', () => {
    const words = `
derive class Circle : Shape
{
public:
    new(f64 r) : base(r) { }
    override Area() : f64 => base.Area() + this.Radius;
    Sizes() : Seq<i32>
    {
        yield 1;
        yield break;
    }
    Safe(i32 a, i32 b) : i32 => checked(a + b) + unchecked { a * b };
    Each() { static loop (field T f in Circle) { } }
    Kind(any? o) : i32 => o is var n ? 1 : 0;
    Logo() : u8[] => $resource("logo.png");
    Wide() : f64 => this.Bounds.Width + Console.Out.Width;
}
`;
    const tokens = tokenize(grammar, words);
    const scopes = (word, occurrence = 1) => scopesOf(tokens, word, occurrence);
    const is = (word, scope, occurrence = 1) =>
        assert.ok(scopes(word, occurrence).some(s => s.startsWith(scope)), `${word}: ${scope} expected, it is ${scopes(word, occurrence).join(' ') || 'plain'}`);
    const isNot = (word, scope, occurrence = 1) =>
        assert.ok(!scopes(word, occurrence).some(s => s.startsWith(scope)), `${word}: no ${scope} expected, it is ${scopes(word, occurrence).join(' ')}`);
    is('derive class', 'storage.modifier.derive');
    is('base(r)', 'variable.language');
    is('base.Area', 'variable.language');
    isNot('base.Area', 'storage.modifier');
    is('this.Radius', 'variable.language');
    is('yield 1', 'keyword.control.yield');
    is('yield break', 'keyword.control.yield');
    is('checked(a', 'keyword.other.checked');
    is('unchecked {', 'keyword.other.checked');
    is('field T', 'keyword.other.field');
    is('var n', 'storage.type.var');
    is('$resource', 'keyword.other.compiler');
    is('resource(', 'keyword.other.compiler');
    // A capitalized name before a dot is a type (Console.Out), not when it is itself read through a dot (this.Bounds.Width).
    is('Console.Out', 'entity.name.type');
    isNot('Bounds.Width', 'entity.name.type');
    isNot('Out.Width', 'entity.name.type');
});

test('the old `func Name(` declaration is not a rule of the grammar any more', () => {
    const tokens = tokenize(grammar, 'func Sum(i32 a) : i32 => a;');
    assert.ok(!scopesOf(tokens, 'Sum').some(s => s.startsWith('entity.name.type')), scopesOf(tokens, 'Sum').join(' '));
});
