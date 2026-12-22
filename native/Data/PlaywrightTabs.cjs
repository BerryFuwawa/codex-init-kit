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

async function connect(core, name, recover, channel) {
  const {chromium} = require(core);
  const {serverRegistry} = require(path.join(core, 'lib/serverRegistry.js'));
  const entries = [...(await serverRegistry.list()).values()].flat()
    .filter(d => d.title === name && d.browser.browserName === 'chromium');
  if (entries.length > 1) return {state:'ambiguous_session'};
  if (entries.length) {
    const d = entries[0];
    try {
      return {browser:await chromium.connect(d.endpoint ?? d.pipeName, {timeout:4000}), via:'session'};
    } catch {
      if (!recover) return {state:'session_lost'};
    }
  }
  if (!recover) return {state:'session_missing'};
  return recoverChrome(chromium,channel);
}

async function recoverChrome(chromium, channel) {
  try {
    return {browser:await chromium.connectOverCDP(channel,{noDefaults:true,timeout:15000}),via:'cdp'};
  } catch {
    return {state:'authorization_required'};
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
    const connection = values.close && values.recover
      ? await recoverChrome(require(core).chromium,channel)
      : await connect(core,values.session,values.recover,channel);
    if (!connection.browser) return connection;
    let {browser,via} = connection;
    try {
      let tabs=matches(browser,url.origin);
      if (!tabs.length && via==='session' && values.recover) {
        await browser.close();
        const retry=await recoverChrome(require(core).chromium,channel);
        if(!retry.browser) return retry;
        ({browser,via}=retry);
        tabs=matches(browser,url.origin);
      }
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
      return {state:'ready',via};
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
module.exports={main,manage};
