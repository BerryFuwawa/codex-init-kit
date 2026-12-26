'use strict';

// node tests/PlaywrightTabs.Tests.cjs <path to the bundled playwright-core>
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const net = require('node:net');
const path = require('node:path');
const {manage} = require('../native/Data/PlaywrightTabs.cjs');

async function testWake(dir, tab, order, action, page) {
  const registry = process.env.PWTEST_SERVER_REGISTRY;
  const record = path.join(registry,fs.readdirSync(registry)[0]);
  const original = fs.readFileSync(record);
  const file = path.join(dir,'ms-playwright/daemon/test/sales.session');
  const config = JSON.parse(fs.readFileSync(file));
  const pipe = '\\\\.\\pipe\\pw-init-kit-test-'+process.pid;
  const daemon = net.createServer(socket=>socket.destroy());
  await new Promise((resolve,reject)=>daemon.once('error',reject).listen(pipe,resolve));
  try {
    fs.writeFileSync(file,JSON.stringify({...config,socketPath:pipe}));
    fs.unlinkSync(record);
    const restore = setTimeout(()=>fs.writeFileSync(record,original),170);
    try {
      const result = await tab(order,'--open');
      assert.equal(result.state,'ready');
      assert.equal(result.session,'sales');
    } finally { clearTimeout(restore); }
    fs.unlinkSync(record);
    assert.equal((await tab(order,'--session=sales',action)).state,'session_lost');
    assert.equal(await page.evaluate(()=>window.calls),undefined);
    assert.equal((await tab(order,'--open')).state,'session_lost');
    assert.equal((await tab(order,'--close')).state,'session_lost');
    assert.equal((await tab(order,'--session=other','--session-only')).state,'session_missing');
    assert.equal(page.context().pages().length,1);
  } finally {
    daemon.close();
    fs.writeFileSync(record,original);
    fs.writeFileSync(file,JSON.stringify(config));
  }
}

async function run(dir) {
  process.env.LOCALAPPDATA = dir;
  process.env.PWTEST_SERVER_REGISTRY = path.join(dir, 'registry');
  const core = path.resolve(process.argv[2]);
  const {chromium} = require(core);
  const profile = path.join(dir, 'profile');
  const ctx = await chromium.launchPersistentContext(profile, {
    channel:'chrome', headless:true, args:['--remote-debugging-port=0','--host-resolver-rules=MAP * ~NOTFOUND']
  });
  let owner, recovery;
  try {
    const port = parseInt(fs.readFileSync(path.join(profile,'DevToolsActivePort'),'utf8'),10);
    owner = await chromium.connectOverCDP('http://127.0.0.1:'+port,{noDefaults:true});
    await owner.bind('sales');
    const daemon = path.join(dir,'ms-playwright/daemon/test');
    fs.mkdirSync(daemon,{recursive:true});
    fs.writeFileSync(path.join(daemon,'sales.session'),JSON.stringify({
      name:'sales',attached:true,browser:{launchOptions:{channel:'chrome'}}
    }));
    await ctx.route('**/*',route=>route.fulfill({contentType:'text/html',body:'<textarea></textarea>'}));
    const page = ctx.pages()[0];
    const origin = 'https://work.test/';
    const order = origin+'orders/1';
    await page.goto(order);
    const tab = (...args)=>manage(core,dir,args);
    const file = path.join(dir,'read.cjs');
    fs.writeFileSync(file,'module.exports = p => p.evaluate(()=>{window.calls=(window.calls||0)+1;return location.pathname});');
    const action = '--file='+file;
    // An unnamed task must not choose the last visible account while another is reconnecting.
    const other=await chromium.connectOverCDP('http://127.0.0.1:'+port,{noDefaults:true});
    try {
      await other.bind('finance');
      const unknown=await tab(order,action);
      assert.equal(unknown.state,'session_lost');
      assert.equal(await page.evaluate(()=>window.calls),undefined);
      assert.equal((await tab(order,'--session=sales','--session-only')).state,'ready');
    } finally {await other.close();}
    await testWake(dir,tab,order,action,page);
    for (const other of [origin+'orders/2',order+'?id=2',order+'#2']) {
      assert.equal((await tab(other,action)).state,'page_changed');
      assert.equal((await tab(other,'--open')).state,'page_changed');
    }
    for (const flag of [action,'--open','--close'])
      assert.equal((await tab(order,'--session=finance',flag)).state,'session_missing');
    assert.equal((await tab(order,'--session=finance')).session,'sales');
    assert.equal(await page.evaluate(()=>window.calls),undefined);
    const resumed=await tab(order,action,'--session=sales');
    assert.equal(resumed.result,'/orders/1');
    assert.equal(resumed.session,'sales');
    assert.equal((await tab(origin,'--close')).state,'not_managed');
    const results = await Promise.all([tab(order),tab(order)]);
    assert.deepEqual(results.map(r=>r.state),['ready','ready']);
    await ctx.route('https://broken.test/**',route=>route.abort('failed'));
    assert.equal((await tab('https://broken.test/','--open')).state,'open_unconfirmed');
    assert.equal(ctx.pages().length,1);
    // A second connection to the same Chrome must recognize an existing sign-in.
    const signIn = 'https://accounts.test/login';
    const portal = 'https://portal.test/start';
    assert.equal((await tab(portal,'--open')).state,'created');
    await ctx.pages().find(p=>p.url()===portal).goto(signIn);
    recovery = await chromium.connectOverCDP('http://127.0.0.1:'+port,{noDefaults:true});
    await recovery.bind('init-kit-chrome-recovery');
    assert.equal((await tab(signIn)).state,'ready');
    assert.equal((await tab(portal,'--open')).state,'check_previous_tab');
    assert.equal(ctx.pages().length,2);
    await ctx.pages().find(p=>p.url()===signIn).close();
    await recovery.close();
    recovery = null;
    const site = 'https://another.test/';
    assert.equal((await tab(site,'--open')).state,'created');
    const owned = ctx.pages().find(p=>p.url()===site);
    assert.ok(owned);
    await owned.locator('textarea').fill('draft');
    assert.equal((await tab(site,'--close')).state,'possible_draft');
    await owned.locator('textarea').fill('');
    await owned.evaluate(()=>history.pushState({},'', '/user'));
    assert.equal((await tab(site,'--close')).state,'not_managed');
    assert.equal(owned.isClosed(),false);
    assert.equal(ctx.pages().length,2);
    await owned.close();
    assert.equal((await tab(site,'--open')).state,'created');
    assert.equal((await tab(site,'--close')).state,'closed');
    assert.equal(ctx.pages().length,1);
    console.log('PASS: URL, session, wake, concurrent lookup, failed opens, sign-in, drafts, navigation and close');
  } finally {
    if (recovery) await recovery.close();
    if (owner) await owner.close();
    await ctx.close();
  }
}

const dir = fs.mkdtempSync(path.join(os.tmpdir(),'init-kit-tabs-'));
run(dir).finally(()=>fs.rmSync(dir,{recursive:true,force:true,maxRetries:5})).catch(e=>{
  console.error(e);
  process.exitCode=1;
});
