const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

// The whole reading (a text in an expression, the `]` after it) is tried with Larva's library, which reads grammars as
// the editor does: WebPlatformTests.Code_is_colored_by_the_grammars_of_the_editor.
test('the expressions of a .queen: injected once, never inside themselves', () => {
    const grammar = JSON.parse(fs.readFileSync(path.join(__dirname, '..', 'syntaxes', 'antril-in-queen.tmLanguage.json'), 'utf8'));
    const [region] = grammar.patterns;
    assert.equal(grammar.patterns.length, 1);
    assert.ok(grammar.injectionSelector.startsWith('L:meta.embedded.expression.queen'));
    assert.ok(grammar.injectionSelector.endsWith(`- ${region.name}`), 'it goes in again inside its own strings');
});
