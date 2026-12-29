const fs = require('node:fs');
const path = require('node:path');
const Module = require('node:module');

// The bundled CLI normally snapshots the extension pairing page on attach.
// Check that the managed Chrome session responds without navigating its active page.
function loadPairingProgram(packageEntry, managed) {
  const programPath = require.resolve('playwright-core/lib/tools/cli-client/program', {
    paths: [path.dirname(packageEntry)],
  });
  const source = fs.readFileSync(programPath, 'utf8');
  const snapshot = 'const toolText = await runInSessionOrStop(newEntry, clientInfo, { _: ["snapshot"], filename: "<auto>" }, output);';
  if (source.split(snapshot).length !== 2)
    throw new Error('Unsupported Playwright pairing entry');
  const program = new Module(programPath, module);
  program.filename = programPath;
  program.paths = Module._nodeModulePaths(path.dirname(programPath));
  program._compile(source.replace(snapshot,
    managed ? 'const toolText = await runInSessionOrStop(newEntry, clientInfo, { _: ["tab-list"] }, output);' :
    'const toolText = await runInSessionOrStop(newEntry, clientInfo, { _: ["goto", "about:blank"] }, output);'
  ), programPath);
  return program.exports;
}

async function pair() {
  const [packageEntry, browser, session, mode] = process.argv.slice(2);
  if (!['chrome', 'msedge'].includes(browser) || !/^[a-z][a-z0-9-]{0,70}$/.test(session))
    return 1;
  // Keep the extension relay on the IPv4 loopback even when a system proxy intercepts ::1.
  if (browser === 'chrome')
    process.env.NODE_OPTIONS = [process.env.NODE_OPTIONS, '--dns-result-order=ipv4first'].filter(Boolean).join(' ');
  const managed = browser === 'chrome' && !fs.existsSync(path.join(__dirname,'playwright-tabs-disabled'));
  // The CLI treats a caller's .playwright directory as a private workspace.
  if (managed && mode !== 'verify') process.chdir(__dirname);
  const { parseArgs, program } = loadPairingProgram(packageEntry, managed && mode !== 'verify');
  const run = (args) => program({ args: parseArgs([...args, '--session=' + session, '--json']) });
  try {
    const args = ['attach', '--extension=' + browser, ...process.argv.slice(6)];
    if (managed)
      args.push('--no-tab-group');
    await run(args);
    return process.exitCode || 0;
  } finally {
    if (mode === 'verify')
      await run(['detach', '--close-tabs']);
  }
}

pair().then(code => { process.exitCode = code; }, () => { process.exitCode = 1; });
