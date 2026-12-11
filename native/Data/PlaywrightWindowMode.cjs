const fs = require('node:fs');
const path = require('node:path');
const Module = require('node:module');

function enableFor(cliEntry) {
  if (process.platform !== 'win32')
    return;
  const core = require.resolve('playwright-core/package.json', { paths: [path.dirname(cliEntry)] });
  process.env.CODEX_INIT_KIT_PLAYWRIGHT_DAEMON = path.join(path.dirname(core), 'lib', 'entry', 'cliDaemon.js');
  const preload = '--require ' + JSON.stringify(__filename.replaceAll('\\', '/'));
  process.env.NODE_OPTIONS = [process.env.NODE_OPTIONS, preload].filter(Boolean).join(' ');
}

// The daemon is a separate Node process. Keep the changes in memory and scoped to that daemon.
const daemon = process.env.CODEX_INIT_KIT_PLAYWRIGHT_DAEMON;
if (daemon && process.argv[1] && path.resolve(process.argv[1]) === daemon) {
  const bundle = path.resolve(path.dirname(daemon), '..', 'coreBundle.js');
  const loadJs = Module._extensions['.js'];
  Module._extensions['.js'] = (module, filename) => {
    if (filename !== bundle)
      return loadJs(module, filename);
    Module._extensions['.js'] = loadJs;
    module._compile(windowMode(fs.readFileSync(filename, 'utf8')), filename);
  };
}

function windowMode(source) {
  function replace(expected, replacement) {
    const start = source.indexOf(expected);
    if (start === -1 || source.indexOf(expected, start + expected.length) !== -1)
      throw new Error('Init Kit browser window settings are incompatible with this Playwright CLI version.');
    source = source.slice(0, start) + replacement + source.slice(start + expected.length);
  }

  const config = 'async function resolveCLIConfigForCLI(daemonProfilesDir2, sessionName, options, env) {';
  replace(config, `function initKitBackgroundWindowEnabled() {
  return ["1", "true"].includes((process.env.PLAYWRIGHT_MCP_BACKGROUND || "").toLowerCase());
}
function initKitOwnBackgroundWindow(options) {
  return options.name === "chromium" && options.originalLaunchOptions.headless === false && initKitBackgroundWindowEnabled();
}
${config}`);
  const defaultHeadless = 'if (result2.browser.launchOptions.headless === void 0)\n    result2.browser.launchOptions.headless = true;';
  replace(defaultHeadless, defaultHeadless.replace('= true;', '= !!(result2.extension || result2.browser.remoteEndpoint || result2.browser.cdpEndpoint);'));

  const create = 'const { targetId } = await this._browser._session.send("Target.createTarget", { url: "about:blank", browserContextId: this._browserContextId });';
  replace(create, `const params = { url: "about:blank", browserContextId: this._browserContextId };
        const background = initKitOwnBackgroundWindow(this._browser.options);
        if (background)
          params.background = true;
        const firstWindow = background && !this._crPages().length;
        if (firstWindow)
          Object.assign(params, { newWindow: true, windowState: "minimized" });
        const { targetId } = await this._browser._session.send("Target.createTarget", params);
        if (firstWindow) {
          const { windowId, bounds } = await this._browser._session.send("Browser.getWindowForTarget", { targetId });
          if (bounds.windowState !== "minimized")
            await this._browser._session.send("Browser.setWindowBounds", { windowId, bounds: { windowState: "minimized" } });
        }`);

  const persistentArgs = 'chromeArguments.push("--remote-debugging-pipe");\n        if (isPersistent)\n          chromeArguments.push("about:blank");';
  replace(persistentArgs, persistentArgs.replace('if (isPersistent)', 'if (isPersistent && !(options.headless === false && initKitBackgroundWindowEnabled()))'));
  const loadPersistent = 'async loadDefaultContextAsIs(progress2) {\n        if (!this.possiblyUninitializedPages().length) {';
  replace(loadPersistent, loadPersistent.replace('if (!this.possiblyUninitializedPages().length) {', `if (this._browser.options.persistent && initKitOwnBackgroundWindow(this._browser.options) && !this.possiblyUninitializedPages().length)
          await this.newPage(progress2);
        if (!this.possiblyUninitializedPages().length) {`));

  const activate = 'await this._mainFrameSession._client.send("Page.bringToFront");';
  replace(activate, 'if (!initKitOwnBackgroundWindow(this._browserContext._browser.options))\n          ' + activate);
  return source;
}

module.exports = { enableFor };
