'use strict';

const fs = require('node:fs');
const path = require('node:path');
const net = require('node:net');
const {parseArgs} = require('node:util');

// Windows releases the named pipe if the task exits unexpectedly.
async function exclusive(host, operation) {
  const lock = net.createServer(socket => socket.destroy());
  try {
    await new Promise((resolve, reject) => {
      lock.once('error', reject);
      lock.listen('\\\\.\\pipe\\codex-init-kit-tabs-' + host, resolve);
    });
  } catch (e) {
    if (['EADDRINUSE','EACCES'].includes(e.code)) return {state:'busy'};
    throw e;
  }
  try { return await operation(); }
  finally { lock.close(); }
}

const recoveryName = 'init-kit-chrome-recovery';

async function registry(core) {
  const {serverRegistry} = require(path.join(core,'lib/serverRegistry.js'));
  return [...(await serverRegistry.list()).values()].flat().filter(d=>d.browser.browserName==='chromium');
}

async function join(core, entry) {
  return require(core).chromium.connect(entry.endpoint ?? entry.pipeName,{timeout:4000});
}

// Restrict fallback to the requested session, its reconnect alias and Init Kit's Chrome session.
async function connect(core,name,origin,dir) {
  const entries=await registry(core);
  const base=name.replace(/-reconnect$/, '');
  const names=new Set([name,base,base+'-reconnect','chrome',recoveryName]);
  let state='session_missing', found;
  for(const label of names) {
    const list=entries.filter(e=>e.title===label);
    if(!list.length) continue;
    if(list.length>1) {
      if(found) await found.browser.close();
      return {state:'ambiguous_session'};
    }
    let browser;
    try { browser=await join(core,list[0]); }
    catch { state='session_lost'; continue; }
    const count=matches(browser,origin).length;
    if(!count) {
      await browser.close();
      state='not_in_session';
      continue;
    }
    // The CDP view includes pages already owned by an extension session.
    if(found && label===recoveryName) { await browser.close(); continue; }
    if(count>1 || found) {
      if(found) await found.browser.close();
      await browser.close();
      return {state:'duplicate',count:count+(found?1:0)};
    }
    found={browser,session:label,via:label===recoveryName?'cdp':'session'};
  }
  if(found?.via==='cdp') touch(dir);
  return found || {state};
}

function touch(dir) {
  fs.writeFileSync(path.join(dir,'playwright-tab-active.id'),String(Date.now()));
}

// Only an explicit --recover starts this helper. Chrome owns the authorization dialog.
async function hold(core,dir) {
  const browser=await require(core).chromium.connectOverCDP('chrome',{noDefaults:true,timeout:25000});
  try {
    await browser.bind(recoveryName);
    touch(dir);
    const timer=setInterval(()=>{
      const last=Number(fs.readFileSync(path.join(dir,'playwright-tab-active.id'),'utf8'));
      if(fs.existsSync(path.join(dir,'playwright-tabs-disabled')) || Date.now()-last>=900000)
        browser.close().catch(()=>process.exit(1));
    },5000);
    browser.once('disconnected',()=>{clearInterval(timer);process.exit(0);});
    process.send('ready',()=>process.disconnect());
  } catch(e) { await browser.close();throw e; }
}

async function recoverChrome(core,channel,dir) {
  if(channel!=='chrome') {
    try { return {browser:await require(core).chromium.connectOverCDP(channel,{noDefaults:true,timeout:15000}),via:'cdp'}; }
    catch { return {state:'authorization_required'}; }
  }
  return exclusive('recovery',async()=>{
    const resume=async()=>{
      const list=(await registry(core)).filter(e=>e.title===recoveryName);
      if(list.length>1)return {state:'ambiguous_session'};
      if(!list.length)return null;
      touch(dir);
      return {browser:await join(core,list[0]),via:'cdp',session:recoveryName};
    };
    const current=await resume();
    if(current)return current;
    const port=path.join(process.env.LOCALAPPDATA,'Google','Chrome','User Data','DevToolsActivePort');
    if(!fs.existsSync(port))return {state:'remote_debugging_off',hint:'原页未连接。请保留原页，不要自动重试或弹出授权。'};
    const cooldown=path.join(dir,'playwright-tab-prompt.id');
    if(fs.existsSync(cooldown)&&Date.now()-fs.statSync(cooldown).mtimeMs<600000)
      return {state:'authorization_paused'};
    fs.writeFileSync(cooldown,'');
    const env={...process.env};
    delete env.PLAYWRIGHT_MCP_EXTENSION_TOKEN;
    const child=require('node:child_process').fork(__filename,[],{
      env,detached:true,windowsHide:true,stdio:['ignore','ignore','ignore','ipc']
    });
    const ok=await new Promise(resolve=>{
      const timer=setTimeout(()=>{child.kill();resolve(false);},30000);
      function done(status){clearTimeout(timer);resolve(status);}
      child.once('message',m=>done(m==='ready'));
      child.once('exit',()=>done(false));
      child.once('error',()=>done(false));
      child.send({core,dir});
    });
    child.unref();
    if(!ok)return {state:'authorization_required'};
    const active=await resume();
    if(active)fs.rmSync(cooldown,{force:true});
    return active || {state:'session_lost'};
  });
}

if(require.main===module && process.send)
  process.once('message',({core,dir})=>hold(core,dir).catch(()=>process.exit(1)));

async function attach(entry,args,start) {
  const core=path.resolve(entry,'../../../playwright-core');
  const select=args.includes('--select-existing');
  const name=args.find(v=>/^(-s|--session)=/.test(v))?.split('=')[1] || 'chrome';
  const manual=args.includes('--init-kit-manual-approval');
  if(manual && !select) {
    console.log('未弹出授权。仅在用户明确要求手动选页时追加 --select-existing，并使用新的会话名。');
    process.exitCode=2;
    return;
  }
  const status=await exclusive('attach-'+name,async()=>{
    const existing=(await registry(core)).filter(e=>e.title===name);
    if(existing.length>1)return {state:'ambiguous_session'};
    if(existing.length){
      const browser=await join(core,existing[0]);
      const pages=browser.contexts().flatMap(c=>c.pages()).length;
      await browser.close();
      return {state:manual?'choose_new_session':'session_exists',session:name,pages};
    }
    if(!manual && args.includes('attach') && !process.env.PLAYWRIGHT_MCP_EXTENSION_TOKEN)
      return {state:'use_saved_token',hint:'请用 attach-auto chrome 连接，无需手动授权。'};
    if(select)process.argv.splice(process.argv.indexOf('--select-existing'),1);
    if(!args.includes('--no-tab-group') && args.includes('attach'))process.argv.push('--no-tab-group');
    await start();
    return null;
  });
  if(status) {
    console.log(JSON.stringify(status));
    if(status.state!=='session_exists')process.exitCode=2;
  }
}

function matches(browser, origin) {
  return browser.contexts().flatMap(c => c.pages())
    .filter(p => p.url().startsWith(origin+'/'));
}

async function create(browser, url, record) {
  if (browser.contexts().length !== 1) return {state:'ambiguous_context'};
  const admin = await browser.newBrowserCDPSession();
  if (fs.existsSync(record)) {
    const previous=fs.readFileSync(record,'utf8');
    const {targetInfos}=await admin.send('Target.getTargets');
    if (targetInfos.some(t=>t.targetId===previous)) return {state:'check_previous_tab'};
  }
  const context = browser.contexts()[0];
  const opened = context.waitForEvent('page',{timeout:6000}).catch(()=>null);
  const {targetId} = await admin.send('Target.createTarget',{url:'about:blank',background:true});
  const page = await opened;
  if (!page || await identity(page)!==targetId) return {state:'open_unconfirmed'};
  fs.writeFileSync(record,targetId);
  try { await page.goto(url.href,{waitUntil:'commit',timeout:15000}); }
  catch { return {state:'open_unconfirmed'}; }
  return {state:page.url().startsWith(url.origin+'/')?'created':'redirected'};
}

async function identity(page) {
  const client = await page.context().newCDPSession(page);
  try { return (await client.send('Target.getTargetInfo')).targetInfo.targetId; }
  finally { await client.detach(); }
}

async function closeManaged(page, record) {
  if (!fs.existsSync(record) || fs.readFileSync(record,'utf8') !== await identity(page))
    return {state:'not_managed'};
  for (const frame of page.frames()) {
    if (await frame.evaluate(() => [...document.querySelectorAll('input,textarea,select,[contenteditable]')].some(el => {
      if(el.type==='hidden') return false;
      if(el.isContentEditable) return el.textContent.trim() || el.querySelector('img,video');
      if(el.tagName==='SELECT') return [...el.options].some(o=>o.selected!==o.defaultSelected);
      if(['checkbox','radio'].includes(el.type)) return el.checked!==el.defaultChecked;
      return !!el.value;
    }))) return {state:'possible_draft'};
  }
  let prompted=false;
  const decline = async dialog => { prompted=true; await dialog.dismiss(); };
  page.on('dialog',decline);
  try {
    await page.close({runBeforeUnload:true});
    if (!page.isClosed()) await page.waitForEvent('close',{timeout:2500}).catch(e=>{
      if(e.name!=='TimeoutError') throw e;
    });
    if (!page.isClosed()) return {state:prompted?'confirmation_required':'close_unconfirmed'};
    fs.rmSync(record,{force:true});
    return {state:'closed'};
  } finally { page.off('dialog',decline); }
}

async function manage(core, dir, args, channel='chrome') {
  if (fs.existsSync(path.join(dir,'playwright-tabs-disabled'))) return {state:'disabled'};
  const {positionals,values} = parseArgs({args,allowPositionals:true,options:{
    session:{type:'string',default:'chrome'},recover:{type:'boolean'},
    open:{type:'boolean'},close:{type:'boolean'},file:{type:'string'}
  }});
  const url = new URL(positionals[0]);
  if (url.protocol!=='https:' || url.username || url.password || positionals.length!==1 ||
      [values.open,values.close,values.file].filter(Boolean).length>1)
    throw new Error('Invalid tab command');
  const record = path.join(dir,'playwright-tab-'+encodeURIComponent(url.host)+'.id');
  return exclusive(url.hostname,async()=>{
    let connection=values.close && values.recover
      ? await recoverChrome(core,channel,dir)
      : await connect(core,values.session,url.origin,dir);
    if(!values.close && values.recover && ['session_missing','session_lost','not_in_session'].includes(connection.state))
      connection=await recoverChrome(core,channel,dir);
    if(!connection.browser)return connection;
    const {browser,via,session}=connection;
    try {
      const tabs=matches(browser,url.origin);
      if(tabs.length>1) return {state:'duplicate',count:tabs.length,via};
      if(!tabs.length){
        if(via!=='cdp') return {state:'not_in_session',via};
        if(!values.open) return {state:'not_found',via};
        return {...await create(browser,url,record),via};
      }
      const page=tabs[0];
      if(values.close){
        if(via!=='cdp') return {state:'close_requires_browser_check'};
        return {...await closeManaged(page,record),via};
      }
      if(values.file){
        const task=require(path.resolve(values.file));
        if(!page.url().startsWith(url.origin+'/')) return {state:'page_changed'};
        try { return {state:'completed',via,result:await task(page)}; }
        catch { return {state:'action_unconfirmed',via}; }
      }
      return {state:'ready',via,session};
    } finally {
      // Both paths use remote connections. Release only our client.
      await browser.close();
    }
  });
}

async function main(entry, preferred, args) {
  if(preferred!=='chrome') return {state:'use_preferred_browser'};
  const core=path.resolve(entry,'../../../playwright-core');
  return manage(core,__dirname,args);
}
module.exports={main,manage,attach};
