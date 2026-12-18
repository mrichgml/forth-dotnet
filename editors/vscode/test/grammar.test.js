// Checks the TextMate grammar on a few lines of Forth (run with: npm test).
const fs = require('fs');
const path = require('path');
const assert = require('assert');
const vsctm = require('vscode-textmate');
const oniguruma = require('vscode-oniguruma');

const wasm = fs.readFileSync(path.join(path.dirname(require.resolve('vscode-oniguruma')), 'onig.wasm')).buffer;
const onigLib = oniguruma.loadWASM(wasm).then(() => ({
  createOnigScanner: p => new oniguruma.OnigScanner(p),
  createOnigString: s => new oniguruma.OnigString(s),
}));

const registry = new vsctm.Registry({
  onigLib,
  loadGrammar: async () => vsctm.parseRawGrammar(
    fs.readFileSync(path.join(__dirname, '..', 'syntaxes', 'forth.tmLanguage.json'), 'utf8'),
    'forth.tmLanguage.json'),
});

function scopeOf(tokens, line, text) {
  const t = tokens.find(t => line.substring(t.startIndex, t.endIndex) === text);
  assert.ok(t, `no token "${text}" in: ${line}`);
  return t.scopes.join(' ');
}

(async () => {
  const grammar = await registry.loadGrammar('source.forth');
  const cases = [
    [': square ( n -- n*n ) DUP * ; \\ squares', [
      [':', 'storage.type'], ['square', 'entity.name.function'], ['(', 'comment.block'], [' n -- n*n ', 'comment.block'],
      [';', 'storage.type'], ['\\ squares', 'comment.line']]],
    ['10 0 DO I . LOOP', [['10', 'constant.numeric'], ['DO', 'keyword.control'], ['LOOP', 'keyword.control']]],
    ['." Hello world" CR', [['."', 'keyword.other.string'], [' Hello world', 'string.quoted']]],
    ['3 9 Math.Max/2 . $" hi" .Length', [['Math.Max/2', 'support.function.dotnet'], ['.Length', 'support.function.dotnet']]],
    ['1.5e0 $FF -12 \'a\'', [['1.5e0', 'constant.numeric.float'], ['$FF', 'constant.numeric'], ['-12', 'constant.numeric'], ["'a'", 'constant.numeric']]],
    ['USING System.Text', [['System.Text', 'string.unquoted']]],
  ];
  let ruleStack = vsctm.INITIAL;
  for (const [line, expect] of cases) {
    const r = grammar.tokenizeLine(line, ruleStack);
    for (const [text, scope] of expect) {
      const s = scopeOf(r.tokens, line, text);
      assert.ok(s.includes(scope), `"${text}" in "${line}" has scopes ${s}, expected ${scope}`);
    }
  }
  console.log(`grammar: ${cases.length} lines OK`);
})().catch(e => { console.error(e.message); process.exit(1); });
