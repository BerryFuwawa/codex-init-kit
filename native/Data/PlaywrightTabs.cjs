'use strict';

const fs = require('node:fs');
const path = require('node:path');
const net = require('node:net');
const {parseArgs} = require('node:util');

// Windows releases the named pipe if the task exits unexpectedly.
async function exclusive(host, operation, waitMs=0) {
  const deadline=Date.now()+waitMs;
  let waited=false;
  for (;;) {
    const lock=net.createServer(socket=>socket.destroy());
    try {
      await new Promise((resolve,reject)=>{
        lock.once('error',reject);
        lock.listen('\\\\.\\pipe\\codex-init-kit-tabs-'+host,resolve);
      });
    } catch(e) {
      if(!['EADDRINUSE','EACCES'].includes(e.code))throw e;
      const left=deadline-Date.now();
      if(left<=0)return {state:'busy',executed:false};
      waited=true;
      await new Promise(r=>setTimeout(r,Math.min(150,left)));
      continue;
    }
    try {return await operation(waited);}
    finally {lock.close();}
  }
}

const recoveryName = 'init-kit-chrome-recovery';

async function registry(core) {
  const {serverRegistry} = require(path.join(core,'lib/serverRegistry.js'));
  return [...(await serverRegistry.list()).values()].flat().filter(d=>d.browser.browserName==='chromium');
}

async function join(core, entry) {
  return require(core).chromium.connect(entry.endpoint ?? entry.pipeName,{timeout:4000});
}

function chromeSessions(only) {
  const daemon=path.join(process.env.LOCALAPPDATA,'ms-playwright','daemon');
  const configs=new Map();
  if(!fs.existsSync(daemon))return configs;
  for(const folder of fs.readdirSync(daemon,{withFileTypes:true})) {
    if(!folder.isDirectory())continue;
    const root=path.join(daemon,folder.name);
    for(const file of fs.readdirSync(root)) {
      if(!file.endsWith('.session'))continue;
      const name=path.basename(file,'.session');
      if(only && name!==only)continue;
      try {
        const info=JSON.parse(fs.readFileSync(path.join(root,file),'utf8'));
        if(info?.name!==name || info.workspaceDir)continue;
        if(!configs.has(name))configs.set(name,[]);
        configs.get(name).push(info);
      } catch(e) {
        if(e.code!=='ENOENT' && !(e instanceof SyntaxError))throw e;
      }
    }
  }
  return configs;
}

// Only share local Chrome attachments from this CLI, never standalone test profiles.
function localAttachment(entry,core) {
  return entry.title && !entry.workspaceDir && entry.playwrightLib &&
    path.resolve(entry.playwrightLib)===path.resolve(core) &&
    entry.browser.launchOptions && !Object.keys(entry.browser.launchOptions).length;
}

// The CLI can still own the tab while its browser registration is being restored.
function daemonMayBeActive(pipe) {
  if(!pipe?.startsWith('\\\\.\\pipe\\pw-'))return false;
  return new Promise(resolve=>{
    const socket=net.createConnection(pipe);
    const done=active=>{socket.destroy();resolve(active);};
    socket.once('connect',()=>done(true));
    socket.once('error',e=>done(!['ENOENT','ECONNREFUSED'].includes(e.code)));
    socket.setTimeout(300,()=>done(true));
  });
}

// An unresolved account must not silently disappear from a cross-session lookup.
async function sharedChrome(entries,core,only) {
  const configs=chromeSessions(only);
  const attached=entries.filter(e=>e.title!==recoveryName && (!only || e.title===only) && localAttachment(e,core));
  const chrome=info=>info.attached===true && info.browser?.launchOptions?.channel==='chrome';
  const available=[];
  for(const entry of attached) {
    const records=configs.get(entry.title);
    if(!records)return {state:'session_lost',session:entry.title};
    if(records.length>1)return {state:'ambiguous_session'};
    if(chrome(records[0]))available.push(entry.title);
  }
  // During reconnect the browser and its CLI session can reappear in either order.
  const registered=new Set(entries.map(e=>e.title));
  for(const [name,records] of configs) {
    if(registered.has(name))continue;
    for(const info of records) {
      if(chrome(info) && await daemonMayBeActive(info.socketPath))
        return {state:'session_lost',session:name};
    }
  }
  return {available};
}

// Discovery can look across attachments. A named operation never changes sessions.
async function connect(core,options,url,dir,record) {
  const entries=await registry(core);
  const shared=await sharedChrome(entries,core,options.pinned && options.session);
  if(shared.state)return shared;
  const names=new Set(shared.available);
  names.add(recoveryName);
  const labels=options.pinned ? [options.session] : [...names];
  const previous=options.open && remembered(record).page;
  let state='session_missing',found,redirected=false;
  for(const label of labels) {
    const list=entries.filter(e=>e.title===label);
    if(!list.length)continue;
    if(!names.has(label)||list.length>1) {
      if(found)await found.browser.close();
      return {state:'ambiguous_session'};
    }
    const cdp=label===recoveryName;
    let browser;
    try {browser=await join(core,list[0]);}
    catch {
      if(found)await found.browser.close();
      return {state:'session_lost',session:label};
    }
    const tabs=matches(browser,url.origin);
    if(!tabs.length) {
      // A sign-in tab can still belong to the extension when CDP is also available.
      if(previous && browser.contexts().some(c=>c.pages().some(p=>p._guid===previous)))
        redirected=true;
      if(cdp && options.open && !found && !redirected) {
        touch(dir);
        return {browser,session:label,via:'cdp'};
      }
      await browser.close();
      state='not_in_session';
      continue;
    }
    // An extension and the recovery connection may both see the same document.
    if(cdp && found && tabs.length===1 && await sameDocument(found.page,tabs[0])) {
      await browser.close();
      continue;
    }
    if(tabs.length>1 || found) {
      if(found)await found.browser.close();
      await browser.close();
      return {state:'duplicate',count:tabs.length+(found?1:0)};
    }
    found={browser,page:tabs[0],session:label,via:cdp?'cdp':'session'};
  }
  if(found?.via==='cdp')touch(dir);
  return found || {state:redirected?'check_previous_tab':state};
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
    const entries=await registry(core);
    const shared=await sharedChrome(entries,core,name);
    if(shared.state)return shared;
    const existing=entries.filter(e=>e.title===name);
    if(existing.length && (existing.length>1 || !shared.available.includes(name)))
      return {state:'ambiguous_session'};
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
    if(args[0]==='attach-auto' && !process.exitCode) {
      const list=(await registry(core)).filter(e=>e.title===name);
      if(list.length===1) {
        const owner=await join(core,list[0]);
        try {
          const pages=owner.contexts().flatMap(c=>c.pages());
          if(pages.length===1 && await emptyBlank(pages[0]))
            remember(pages[0],pairedBlank(__dirname),null,await stamp(pages[0]));
        } finally {await owner.close();}
      }
    }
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

// A bare origin is a site lookup. Any path, query or fragment pins the full URL.
function requested(page,url) {
  return url.href===url.origin+'/' ? page.url().startsWith(url.origin+'/') : page.url()===url.href;
}

// Chrome may commit its error page just after goto rejects. Only inspect the new tab.
async function failedOpen(page) {
  if(page && !page.isClosed()) {
    if(page.url()==='about:blank') {
      await page.waitForURL(u=>u.href!=='about:blank',{waitUntil:'commit',timeout:650}).catch(e=>{
        if(e.name!=='TimeoutError' && !page.isClosed())throw e;
      });
    }
    if(!page.isClosed() && (await emptyBlank(page) || page.url()==='chrome-error://chromewebdata/'))
      await page.close();
  }
  return {state:'open_unconfirmed'};
}

async function finishOpen(page,url,record,target) {
  if(!/^https?:/.test(page.url()))return failedOpen(page);
  remember(page,record,target,await stamp(page));
  return {state:requested(page,url)?'created':'redirected'};
}

// The navigation entry changes on SPA navigation; timeOrigin also changes on reload.
async function stamp(page) {
  return page.evaluate(()=>{
    const id=window.navigation?.currentEntry?.id;
    return id ? id+':'+performance.timeOrigin : null;
  }).catch(()=>null);
}

async function sameDocument(a,b) {
  const [first,second]=await Promise.all([stamp(a),stamp(b)]);
  return !!first && first===second;
}

function pairedBlank(dir) {
  return path.join(dir,'playwright-tab-paired.id');
}

async function emptyBlank(page) {
  return page.url()==='about:blank' && await page.evaluate(()=>
    location.href==='about:blank' && !!document.body && !document.body.hasChildNodes()
  ).catch(()=>false);
}

// Store only opaque page and document identifiers, never the URL or page contents.
function remembered(file) {
  try {
    const value=fs.readFileSync(file,'utf8');
    if(value.startsWith('{'))return JSON.parse(value);
    return {target:value}; // Earlier CDP records can prevent duplicates, not authorize a close.
  } catch(e) {
    if(e.code==='ENOENT'||e instanceof SyntaxError)return {};
    throw e;
  }
}

function remember(page,file,target,doc) {
  const entry=target ? {target,doc} : {page:page._guid,browser:page.context().browser()._guid,doc};
  fs.writeFileSync(file,JSON.stringify(entry));
}

async function stillManaged(page,entry,via) {
  if(!entry.doc)return false;
  if(via==='cdp') {
    if(!entry.target || entry.target!==await identity(page))return false;
  } else if(!entry.page || entry.page!==page._guid)return false;
  return entry.doc===await stamp(page);
}

async function openChrome(core,dir,url,record,options) {
  return exclusive('attach-chrome',async waited=>{
    let entries=await registry(core);
    const shared=await sharedChrome(entries,core,options.pinned && options.session);
    if(shared.state)return shared;
    const {available}=shared;
    if(!options.pinned && available.length>1)return {state:'ambiguous_session'};
    const label=options.pinned ? options.session : available[0] || 'chrome';
    const fresh=!available.includes(label);
    const old=remembered(record);
    if(fresh) {
      if(options.pinned)return {state:'session_missing'};
      if(waited)return {state:'busy',executed:false};
      if(entries.some(e=>e.title==='chrome'))return {state:'check_existing_session'};
      if((old.page || old.target) && !options['previous-closed'])return {state:'check_previous_tab'};
      const helper=path.join(dir,'CodexInitKit.PlaywrightConnect.exe');
      const result=require('node:child_process').spawnSync(helper,['--playwright-auto-connect','chrome'],
        {windowsHide:true,stdio:'ignore'});
      if(result.status!==0)return {state:result.status===2?'token_missing':'connection_failed'};
      entries=await registry(core);
      const paired=await sharedChrome(entries,core,label);
      if(!paired.available?.includes(label))return {state:'connection_unconfirmed'};
    }
    const list=entries.filter(e=>e.title===label);
    if(list.length!==1)return {state:'ambiguous_session'};
    const browser=await join(core,list[0]);
    try {
      const tabs=matches(browser,url.origin);
      if(tabs.length>1)return {state:'duplicate',count:tabs.length};
      if(tabs.length)return {state:requested(tabs[0],url)?'ready':'page_changed',via:'session',session:label};
      const contexts=browser.contexts();
      if(contexts.length!==1)return {state:'ambiguous_context'};
      const pages=contexts[0].pages();
      if(old.page && pages.some(p=>p._guid===old.page))return {state:'check_previous_tab'};
      if(!options['previous-closed'] && (old.target || (old.browser && old.browser!==browser._guid)))
        return {state:'check_previous_tab'};

      // Never recycle a user's blank tab. Only the extension pairing tab is eligible.
      let page;
      if(fresh) {
        if(pages.length!==1 || !await emptyBlank(pages[0]))return {state:'check_existing_session'};
        page=pages[0];
      } else {
        const marker=pairedBlank(dir), previous=remembered(marker);
        const blank=previous.page && pages.find(p=>p._guid===previous.page);
        if(blank) {
          fs.rmSync(marker,{force:true});
          if(await stillManaged(blank,previous,'session') && await emptyBlank(blank))page=blank;
        }
      }
      // The extension exposes contexts, not a browser-level CDP session.
      try {
        page ||= await contexts[0].newPage();
        await page.goto(url.href,{waitUntil:'commit',timeout:15000});
      } catch {
        return await failedOpen(page);
      }
      return {...await finishOpen(page,url,record),via:'session',session:label};
    } finally {await browser.close();}
  },3000);
}

async function create(browser, url, record, previousClosed) {
  if (browser.contexts().length !== 1) return {state:'ambiguous_context'};
  const old=remembered(record);
  if (old.page && !previousClosed) return {state:'check_previous_tab'};
  const admin = await browser.newBrowserCDPSession();
  const previous=old.target;
  if (previous) {
    const {targetInfos}=await admin.send('Target.getTargets');
    if (targetInfos.some(t=>t.targetId===previous)) return {state:'check_previous_tab'};
  }
  const context = browser.contexts()[0];
  const opened = context.waitForEvent('page',{timeout:6000}).catch(()=>null);
  const {targetId} = await admin.send('Target.createTarget',{url:url.href,background:true});
  const page = await opened;
  if (!page || await identity(page)!==targetId) return {state:'open_unconfirmed'};
  fs.writeFileSync(record,JSON.stringify({target:targetId}));
  try { await page.waitForURL(u=>u.href!=='about:blank',{waitUntil:'commit',timeout:15000}); }
  catch { return failedOpen(page); }
  return finishOpen(page,url,record,targetId);
}

async function identity(page) {
  const client = await page.context().newCDPSession(page);
  try { return (await client.send('Target.getTargetInfo')).targetInfo.targetId; }
  finally { await client.detach(); }
}

async function closeManaged(page,record,via,url) {
  const entry=remembered(record);
  if(!await stillManaged(page,entry,via))return {state:'not_managed'};
  for (const frame of page.frames()) {
    if (await frame.evaluate(() => [...document.querySelectorAll('input,textarea,select,[contenteditable]')].some(el => {
      if(el.type==='hidden') return false;
      if(el.isContentEditable) return el.textContent.trim() || el.querySelector('img,video');
      if(el.tagName==='SELECT') return [...el.options].some(o=>o.selected!==o.defaultSelected);
      if(['checkbox','radio'].includes(el.type)) return el.checked!==el.defaultChecked;
      return !!el.value;
    }))) return {state:'possible_draft'};
  }
  if(!requested(page,url) || entry.doc!==await stamp(page))return {state:'page_changed'};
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

async function manage(core,dir,args,channel='chrome') {
  if(fs.existsSync(path.join(dir,'playwright-tabs-disabled')))return {state:'disabled'};
  const {positionals,values} = parseArgs({args,allowPositionals:true,options:{
    session:{type:'string'},recover:{type:'boolean'},
    'session-only':{type:'boolean'},open:{type:'boolean'},'previous-closed':{type:'boolean'},
    close:{type:'boolean'},file:{type:'string'}
  }});
  const url=new URL(positionals[0]);
  if(url.protocol!=='https:' || url.username || url.password || positionals.length!==1 ||
     values.session==='' || values.file==='' || (values['session-only'] && values.recover) ||
     (values['previous-closed'] && !values.open) ||
     [values.open,values.close,values.file].filter(Boolean).length>1)
    throw new Error('Invalid tab command');
  values.pinned=values['session-only'] || !!(values.session && (values.open || values.file || values.close));
  values.session ||= 'chrome';
  const record=path.join(dir,'playwright-tab-'+encodeURIComponent(url.host)+'.id');
  return exclusive(url.hostname,async waited=>{
    // A waiter may inspect the result, never replay another task or create another tab.
    if(waited) {
      const check=await runTab(core,dir,url,channel,record,{session:values.session,pinned:values.pinned});
      if(values.file || values.close || (values.open && check.state!=='ready'))
        return {state:'busy',executed:false,recheck:check.state};
      return check;
    }
    return runTab(core,dir,url,channel,record,values);
  },3000);
}

async function runTab(core,dir,url,channel,record,values) {
  const started=performance.now();
  let connection=await connect(core,values,url,dir,record);
  if(connection.state==='session_lost') {
    if(values.file || values.close || performance.now()-started>=3000)
      return {...connection,executed:false};
    // Retry discovery once. Losing a connection never grants permission to pair or open.
    await new Promise(resolve=>setTimeout(resolve,350));
    const retry=await connect(core,{session:values.session,pinned:values.pinned},url,dir,record);
    if(!retry.browser)
      return ['session_missing','not_in_session'].includes(retry.state)?connection:retry;
    if(retry.session!==connection.session) {
      await retry.browser.close();
      return connection;
    }
    connection=retry;
  }
  if(!values.pinned && values.recover && ['session_missing','not_in_session'].includes(connection.state))
    connection=await recoverChrome(core,channel,dir);
  if(values.open && !values.recover && channel==='chrome' &&
     ['session_missing','not_in_session'].includes(connection.state))
    return openChrome(core,dir,url,record,values);
  if(!connection.browser)return connection;
  const {browser,via,session}=connection;
  try {
    const tabs=matches(browser,url.origin);
    if(tabs.length>1)return {state:'duplicate',count:tabs.length,via};
    if(!tabs.length) {
      if(via!=='cdp')return {state:'not_in_session',via};
      if(!values.open)return {state:'not_found',via};
      return {...await create(browser,url,record,values['previous-closed']),via,session};
    }
    const page=tabs[0];
    if((connection.page && connection.page!==page) || !requested(page,url))return {state:'page_changed'};
    if(values.close)return {...await closeManaged(page,record,via,url),via};
    // An observed user tab can prevent a duplicate after disconnect, but never authorize a close.
    if(!fs.existsSync(record))remember(page,record,via==='cdp'?await identity(page):null);
    if(values.file) {
      const task=require(path.resolve(values.file));
      if(!requested(page,url))return {state:'page_changed'};
      try {return {state:'completed',via,session,result:await task(page)};}
      catch {return {state:'action_unconfirmed',via};}
    }
    return {state:'ready',via,session};
  } finally {await browser.close();}
}

async function main(entry, preferred, args) {
  if(preferred!=='chrome') return {state:'use_preferred_browser'};
  const core=path.resolve(entry,'../../../playwright-core');
  // Cache library compilation only for commands that cannot load user task modules.
  if(!args.some(arg=>arg==='--file' || arg.startsWith('--file=')))
    require('node:module').enableCompileCache();
  return manage(core,__dirname,args);
}
module.exports={main,manage,attach};
