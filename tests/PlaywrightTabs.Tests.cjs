'use strict';

// node tests/PlaywrightTabs.Tests.cjs <path to the bundled playwright-core>
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const net = require('node:net');
const path = require('node:path');
const {main,manage,attach,needsTarget,isChromeAttach} = require('../native/Data/PlaywrightTabs.cjs');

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
    // The direct automatic pairing command must honor the same live daemon as tab --open.
    const entry=path.resolve(process.argv[2],'../@playwright/cli/playwright-cli.js');
    const log=console.log,exit=process.exitCode;
    let message;
    try {
      console.log=value=>{message=JSON.parse(value);};
      await attach(entry,['attach','--extension=chrome','--session=sales'],()=>assert.fail('paired twice'));
      assert.equal(message.state,'session_lost');
      assert.equal(process.exitCode,2);
    } finally {console.log=log;process.exitCode=exit;}
    const stale=path.join(dir,'ms-playwright/daemon/alternate/sales.session');
    fs.writeFileSync(stale,JSON.stringify(config));
    assert.equal((await tab(order,'--open')).state,'session_lost');
    fs.unlinkSync(stale);
    assert.equal((await tab(order,'--close')).state,'session_lost');
    assert.equal((await tab(order,'--session=other','--session-only')).state,'session_missing');
    assert.equal(page.context().pages().length,1);
  } finally {
    daemon.close();
    fs.writeFileSync(record,original);
    fs.writeFileSync(file,JSON.stringify(config));
  }
}

async function testTargeting(ctx,tab,order,page,action,dir) {
  const exact=await tab(order);
  assert.ok(exact.document);
  const other=await ctx.newPage();
  await other.goto('https://work.test/orders/2');
  assert.equal((await tab('https://work.test/')).state,'duplicate');
  assert.equal((await tab(order,action,'--document='+exact.document)).result,'/orders/1');
  assert.equal((await tab(other.url())).state,'ready');
  assert.equal(await other.evaluate(()=>window.calls),undefined);
  await other.goto(order);
  assert.equal((await tab(order,action)).state,'duplicate');
  await other.close();
  await page.reload();
  assert.equal((await tab(order,action,'--document='+exact.document)).state,'page_changed');
  assert.equal((await tab(order,action)).state,'page_changed');
  assert.equal(await page.evaluate(()=>window.calls),undefined);
  const again=await tab(order);
  assert.notEqual(again.document,exact.document);
  assert.equal((await tab(order,action,'--document='+exact.document)).state,'page_changed');
  assert.equal((await tab(order,action,'--document='+again.document)).result,'/orders/1');

  const guarded=path.join(dir,'check.cjs');
  fs.writeFileSync(guarded,'module.exports=p=>p.evaluate(()=>window.sent=true); module.exports.check=p=>p.evaluate(()=>document.title==="expected account");');
  assert.equal((await tab(order,'--file='+guarded)).state,'target_unconfirmed');
  assert.equal(await page.evaluate(()=>window.sent),undefined);
  const url='https://error.test/';
  await ctx.route(url,route=>route.fulfill({status:502,contentType:'text/html',body:'Bad Gateway'}));
  const failed=await tab(url,'--open');
  assert.equal(failed.state,'http_error');
  assert.equal(failed.status,502);
  assert.equal((await tab(url,action)).state,'http_error');
  const err=ctx.pages().find(p=>p.url()===url);
  assert.equal(await err.evaluate(()=>window.calls),undefined);
  await err.close();
}

// The test context and the managed tab connection receive separate close events.
async function closeAndObserve(page,tab,site) {
  const [result]=await Promise.all([tab(site,'--close'),page.waitForEvent('close',{timeout:5000})]);
  assert.equal(result.state,'closed');
}

async function testForms(ctx,tab) {
  const site='https://form.test/';
  await ctx.route(site,route=>route.fulfill({contentType:'text/html',
    body:'<input value="old"><textarea>old</textarea><select><option>one</option><option>two</option></select>'}));
  const open=async()=>{
    assert.equal((await tab(site,'--open')).state,'created');
    return ctx.pages().find(p=>p.url()===site);
  };
  const clean=await open();
  await closeAndObserve(clean,tab,site);
  assert.ok(clean.isClosed());
  const guarded=await open();
  await guarded.evaluate(()=>window.onbeforeunload=e=>{e.preventDefault();e.returnValue=true;});
  assert.equal((await tab(site,'--close')).state,'confirmation_required');
  assert.equal(guarded.isClosed(),false);
  await guarded.close();
  for(const field of ['input','textarea','select']) {
    const draft=await open();
    if(field==='select')await draft.locator(field).selectOption('two');
    else await draft.locator(field).fill('');
    assert.equal((await tab(site,'--close')).state,'possible_draft');
    assert.equal(draft.isClosed(),false);
    await draft.close();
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
    const entry=path.resolve(core,'../@playwright/cli/playwright-cli.js');
    assert.equal((await main(entry,'chrome',['--help'])).state,'help');
    const exit=process.exitCode;
    try {
      assert.equal((await main(entry,'chrome',['--invalid'])).state,'invalid_arguments');
      assert.equal(process.exitCode,2);
    } finally {process.exitCode=exit;}
    assert.ok(isChromeAttach(['attach-auto','chrome','--no-tab-group'],'chrome'));
    assert.ok(isChromeAttach(['--session=sales','attach','--extension=chrome'],'chrome'));
    assert.ok(needsTarget(['--session=sales','tab-select','1'],entry));
    assert.ok(needsTarget(['--session=sales','open'],entry));
    assert.ok(needsTarget(['eval','location.href','--session=sales'],entry));
    assert.ok(!needsTarget(['--session=sales','tab-list']));
    assert.ok(!needsTarget(['--session=independent','eval','location.href']));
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
      const alternate=path.join(dir,'ms-playwright/daemon/alternate');
      fs.mkdirSync(alternate,{recursive:true});
      const finance=JSON.stringify({name:'finance',attached:true,browser:{launchOptions:{channel:'chrome'}}});
      fs.writeFileSync(path.join(daemon,'finance.session'),finance);
      fs.writeFileSync(path.join(alternate,'finance.session'),finance);
      assert.equal((await tab(order,action)).state,'ambiguous_session');
      assert.equal((await tab(order,'--open')).state,'ambiguous_session');
      assert.equal(await page.evaluate(()=>window.calls),undefined);
      assert.equal((await tab(order,'--session=sales','--session-only')).state,'ready');
      fs.unlinkSync(path.join(daemon,'finance.session'));
      fs.unlinkSync(path.join(alternate,'finance.session'));
    } finally {await other.close();}
    await testWake(dir,tab,order,action,page);
    const project=path.join(dir,'ms-playwright/daemon/alternate/sales.session');
    fs.writeFileSync(project,JSON.stringify({name:'sales',workspaceDir:dir,attached:true,browser:{launchOptions:{channel:'chrome'}}}));
    assert.equal((await tab(order)).state,'ready');
    fs.unlinkSync(project);
    await assert.rejects(()=>tab(order,'--previous-closed'),/Invalid tab command/);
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
    const seen=JSON.parse(fs.readFileSync(path.join(dir,'playwright-tab-work.test.id'),'utf8'));
    assert.ok(seen.page && seen.browser && seen.seen && !seen.doc);
    assert.equal(JSON.stringify(seen).includes('/orders/1'),false);
    await testTargeting(ctx,tab,order,page,action,dir);
    await testForms(ctx,tab);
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
    assert.equal((await tab(signIn,'--close')).state,'confirmation_required');
    assert.equal((await tab(signIn,'--close','--session=sales')).state,'confirmation_required');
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
    await closeAndObserve(ctx.pages().find(p=>p.url()===site),tab,site);
    assert.equal(ctx.pages().length,1);
    const stale='https://detached.test/';
    assert.equal((await tab(stale,'--open')).state,'created');
    const draft=ctx.pages().find(p=>p.url()===stale);
    await draft.locator('textarea').fill('keep');
    await owner.close();
    owner=null;
    assert.equal((await tab(order,'--open')).state,'check_previous_tab');
    assert.equal((await tab(stale,'--open')).state,'check_previous_tab');
    assert.equal(await draft.locator('textarea').inputValue(),'keep');
    assert.equal(ctx.pages().length,2);
    console.log('PASS: URL, session scope, account conflicts, wake, concurrent lookup, failed opens, sign-in, drafts, navigation and close');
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
