// VS Code extension for Forth for .NET.
// Starts the forth-lsp language server and adds commands to run Forth files.
const vscode = require('vscode');
const { LanguageClient, TransportKind } = require('vscode-languageclient/node');

let client;

function config(key) {
  return vscode.workspace.getConfiguration('forth').get(key);
}

function quote(path) {
  return process.platform === 'win32' ? `& "${path}"` : `'${path.replace(/'/g, "'\\''")}'`;
}

function terminal() {
  return vscode.window.terminals.find(t => t.name === 'Forth') || vscode.window.createTerminal('Forth');
}

async function activate(context) {
  context.subscriptions.push(
    vscode.commands.registerCommand('forth.runFile', async () => {
      const editor = vscode.window.activeTextEditor;
      if (!editor) return;
      await editor.document.save();
      const t = terminal();
      t.show();
      t.sendText(`${config('command')} ${quote(editor.document.fileName)}`);
    }),
    vscode.commands.registerCommand('forth.startRepl', () => {
      const t = terminal();
      t.show();
      t.sendText(config('command'));
    }),
    vscode.commands.registerCommand('forth.openInIde', async () => {
      const editor = vscode.window.activeTextEditor;
      const t = terminal();
      t.sendText(`${config('ideCommand')} ${editor ? quote(editor.document.fileName) : ''}`);
    })
  );

  const serverPath = config('languageServer.path');
  if (!serverPath) return;
  const server = { command: serverPath, transport: TransportKind.stdio };
  client = new LanguageClient(
    'forth',
    'Forth language server',
    { run: server, debug: server },
    { documentSelector: [{ language: 'forth' }] }
  );
  try {
    await client.start();
  } catch (err) {
    client = undefined;
    const choice = await vscode.window.showWarningMessage(
      'Forth: could not start the language server (forth-lsp). Highlighting still works; ' +
      'for hover help and warnings install it with "dotnet tool install -g Forth.Lsp".',
      'How to install');
    if (choice) {
      vscode.env.openExternal(vscode.Uri.parse('https://github.com/mrichgml/forth-dotnet/blob/main/docs/vscode.md'));
    }
  }
}

async function deactivate() {
  if (client) await client.stop();
}

module.exports = { activate, deactivate };
