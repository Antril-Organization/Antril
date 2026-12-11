// The code in a .weave's braces colored as Antril, with the engine VS Code uses (vscode-textmate and Oniguruma): the
// Weave grammar is Larva's (its working copy beside this one, ../Larva, or where LARVA_ROOT says; skipped without it).
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const root = path.join(__dirname, '..');
const larva = process.env.LARVA_ROOT || path.join(root, '..', '..', 'Larva');
const weave = path.join(larva, 'vscode-larva', 'syntaxes', 'weave.tmLanguage.json');

async function tokenizer() {
    const tm = require('vscode-textmate');
    const onig = require('vscode-oniguruma');
    await onig.loadWASM(fs.readFileSync(require.resolve('vscode-oniguruma/release/onig.wasm')).buffer);
    const files = {
        'text.html.weave': weave,
        'source.antril': path.join(root, 'syntaxes', 'antril.tmLanguage.json'),
        'antril.weave-code': path.join(root, 'syntaxes', 'antril-in-weave.tmLanguage.json'),
    };
    const registry = new tm.Registry({
        onigLib: Promise.resolve({ createOnigScanner: (p) => new onig.OnigScanner(p), createOnigString: (s) => new onig.OnigString(s) }),
        loadGrammar: async (scope) => (files[scope] ? tm.parseRawGrammar(fs.readFileSync(files[scope], 'utf8'), files[scope]) : null),
        getInjections: (scope) => (scope === 'text.html.weave' ? ['antril.weave-code'] : []),
    });
    const grammar = await registry.loadGrammar('text.html.weave');
    /** Each line's tokens: [{text, scopes}]. */
    return (text) => {
        let state = tm.INITIAL;
        return text.split('\n').map((line) => {
            const result = grammar.tokenizeLine(line, state);
            state = result.ruleStack;
            return result.tokens.map((t) => ({ text: line.slice(t.startIndex, t.endIndex), scopes: t.scopes }));
        });
    };
}

const cases = {
    'a string in a ternary': '<small>{Open ? "▾" : "▸"}</small>',
    'a closing brace in a string': '<p>{Find("x}")}</p>',
    'a character': "<p>{Letter == 'a'}</p>",
    'a method with blocks in @code': '@code {\n  Add() { if (n > 0) { n--; } }\n  // a } in a comment\n  /* and { here } */\n}',
    'an attribute and a component': '<Row Item={t} on:remove={Remove(t)} title="{Count} left" />',
    '@if and @each': '@if {Items.Count == 0} {\n  <p>{"none"}</p>\n} else {\n  @each t, i in {Visible()} key={t.Id} {\n    <li>{t.Text}</li>\n  }\n}',
};

test('the code in braces is Antril and ends at its brace: the markup after it is markup', { skip: !fs.existsSync(weave) && `no Weave grammar at ${weave}` }, async () => {
    const tokenize = await tokenizer();
    for (const [name, text] of Object.entries(cases)) {
        const lines = tokenize(text + '\n<p class="after">{Next}</p>');
        const after = lines.at(-1);
        const tag = after.find((t) => t.text === 'p');
        assert.ok(tag && tag.scopes.includes('entity.name.tag.html') && !tag.scopes.some((s) => s.startsWith('meta.embedded')),
            `${name}: the next line is markup, it is ${tag ? tag.scopes.join(' ') : 'missing'}`);
        const next = after.find((t) => t.text === 'Next');
        assert.ok(next.scopes.includes('meta.embedded.antril'), `${name}: the code after it is Antril again`);
    }
    // The code is colored as Antril: its strings, keywords and numbers.
    const [line] = tokenize('<p>{Open ? "yes" : "no"}</p>');
    assert.ok(line.find((t) => t.text === 'yes').scopes.some((s) => s.startsWith('string.quoted.double.antril')));
    const code = tokenize('@code {\n  Add() { if (n > 0) { n--; } }\n}')[1];
    assert.ok(code.find((t) => t.text === 'if').scopes.includes('keyword.control.antril'));
    // A view in another language is left to that language.
    const other = tokenize('@language python\n<p>{len(x)}</p>')[1];
    assert.ok(!other.some((t) => t.scopes.includes('meta.embedded.antril')));
});
