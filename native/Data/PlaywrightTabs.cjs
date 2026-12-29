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
  // Even a pinned close must not let another active Chrome client answer an unload prompt.
  if(options.close && options.pinned && entries.some(e=>e.title===recoveryName) &&
      entries.some(e=>e.title!==recoveryName && localAttachment(e,core)))
    return {state:'confirmation_required',executed:false,hint:'恢复连接仍在使用中，请保留原页。'};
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
    const tabs=matches(browser,url);
    if(!tabs.length) {
      if(matchesSite(browser,url).length)state='page_changed';
      // A sign-in tab can still belong to the extension when CDP is also available.
      if(previous && browser.contexts().some(c=>c.pages().some(p=>p._guid===previous && !p.url().startsWith(url.origin+'/'))))
        redirected=true;
      if(cdp && options.open && !found && !redirected && state!=='page_changed') {
        touch(dir);
        return {browser,session:label,via:'cdp'};
      }
      await browser.close();
      if(state!=='page_changed')state='not_in_session';
      continue;
    }
    // An extension and the recovery connection may both see the same document.
    if(cdp && found && tabs.length===1 && await sameDocument(found.page,tabs[0])) {
      await browser.close();
      if(options.close) {
        await found.browser.close();
        return {state:'confirmation_required',executed:false,hint:'多个连接正在使用这张网页，请保留原页。'};
      }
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

function isChromeAttach(args,preferred) {
  if(args.some(a=>a==='--help'||a==='-h'))return false;
  if(args[0]==='attach-auto')return (args.slice(1).find(a=>a!=='--no-tab-group') || preferred)==='chrome';
  return args.includes('attach') && args.some((v,i)=>v==='--extension=chrome' || (v==='--extension' && args[i+1]==='chrome'));
}

function sessionName(args) {
  const index=args.findIndex(v=>/^(?:-s|--session)(?:=|$)/.test(v));
  if(index<0)return process.env.PLAYWRIGHT_CLI_SESSION;
  return args[index].split('=')[1] ?? args[index+1];
}

// The CLI has one mutable current page per session. Shared attachments must use URL-scoped tasks.
function needsTarget(args,entry) {
  if(!args.length || args.some(a=>['--help','-h','--version','-v'].includes(a)))return false;
  const command=args.find((arg,i)=>!arg.startsWith('-') && !['--session','-s'].includes(args[i-1]));
  if(!command || ['list','tab-list','attach','attach-auto','detach','close','close-all','kill-all',
    'install','install-browser','delete-data','show'].includes(command))return false;
  const name=sessionName(args) || 'default';
  if(!chromeSessions(name).get(name)?.some(info=>info.attached && info.browser?.launchOptions?.channel==='chrome'))return false;
  const core=path.resolve(entry,'../../../playwright-core');
  const {createClientInfo}=require(path.join(core,'lib/tools/cli-client/registry.js'));
  return !createClientInfo().workspaceDir;
}

async function attachmentState(browser,session,mode) {
  const pages=browser.contexts().flatMap(c=>c.pages());
  if(mode==='paired' && pages.length===1 && await emptyBlank(pages[0]))
    remember(pages[0],pairedBlank(__dirname,session),null,await stamp(pages[0]),session);
  const sites=pages.filter(p=>/^https?:/.test(p.url())).length;
  return {state:mode,session,pages:sites,
    hint:sites?'扩展已连接，请用 tab 核对目标网址。':'扩展已连接，尚未接管目标网页。请保留原页，用 tab 核对。'};
}

async function attach(entry,args,start) {
  const core=path.resolve(entry,'../../../playwright-core');
  const auto=args[0]==='attach-auto';
  const select=args.includes('--select-existing');
  const name=auto?'chrome':sessionName(args)||'chrome';
  const manual=args.includes('--init-kit-manual-approval');
  if(manual!==select || (manual && auto)) {
    console.log('未弹出授权。仅在用户明确要求手动选页时同时使用 --init-kit-manual-approval、--select-existing 和新的会话名。');
    process.exitCode=2;
    return;
  }
  const options=args.slice(1).filter(v=>v!=='--no-tab-group');
  if((auto && (options.length>1 || (options.length && options[0]!=='chrome'))) ||
     !/^[a-z][a-z0-9-]{0,70}$/.test(name) || name===recoveryName) {
    console.log('用法：attach-auto chrome。默认不分组。会话名使用小写字母开头，可含数字及短横线。');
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
      if(manual)return {state:'choose_new_session'};
      const browser=await join(core,existing[0]);
      try {return await attachmentState(browser,name,'session_exists');}
      finally {await browser.close();}
    }
    if(auto) {
      await start();
      if(process.exitCode)return;
    } else {
      if(!manual && !process.env.PLAYWRIGHT_MCP_EXTENSION_TOKEN)
        return {state:'use_saved_token',hint:'请用 attach-auto chrome 连接，无需手动授权。'};
      const env={...process.env};
      if(manual)delete env.PLAYWRIGHT_MCP_EXTENSION_TOKEN;
      // Both paths use the same relay, workspace and non-navigating connection check.
      const extra=args.filter((v,i)=>!['attach','--extension=chrome','--extension','-s','--session',
        '--no-tab-group','--init-kit-manual-approval','--select-existing','--json'].includes(v) &&
        !/^(?:-s|--session)=/.test(v) && !['--extension','--session','-s'].includes(args[i-1]));
      const result=require('node:child_process').spawnSync(process.execPath,
        [path.join(__dirname,'playwright-pair.cjs'),entry,'chrome',name,'connect',...extra],
        {env,windowsHide:true,stdio:'ignore',timeout:manual?120000:30000});
      if(result.status!==0)return {state:'connection_unconfirmed'};
    }
    const list=(await registry(core)).filter(e=>e.title===name);
    if(list.length!==1)return {state:'connection_unconfirmed'};
    const owner=await join(core,list[0]);
    try {return await attachmentState(owner,name,manual?'selected':'paired');}
    finally {await owner.close();}
  });
  if(status) {
    console.log(JSON.stringify(status));
    if(!['session_exists','selected','paired'].includes(status.state))process.exitCode=2;
  }
}

function matchesSite(browser,url) {
  return browser.contexts().flatMap(c=>c.pages()).filter(p=>p.url().startsWith(url.origin+'/'));
}

function matches(browser,url) {
  return matchesSite(browser,url).filter(p=>requested(p,url));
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

// A top-level response is separate from the success of an action inside the site.
async function inspect(page,watchEdits=false) {
  return page.evaluate(watch=>{
    const id=window.navigation?.currentEntry?.id;
    if(watch && id) {
      // Track edits without recording values. Some editors update defaultValue during input.
      const edited=new WeakSet();
      window[Symbol.for('init-kit.edited')]=edited;
      document.addEventListener('beforeinput',event=>{
        if(event.isTrusted && (event.target.isContentEditable || event.target.defaultValue))edited.add(event.target);
      },true);
    }
    return {document:id ? id+':'+performance.timeOrigin : null,
      status:performance.getEntriesByType('navigation')[0]?.responseStatus || 0};
  },watchEdits).catch(()=>null);
}

function httpFailure(info) {
  if(!info)return {state:'page_unconfirmed',executed:false};
  if(info.status>=400)return {state:'http_error',status:info.status,executed:false,
    hint:'网站返回错误，请保留原页，恢复后再核对登录状态和操作结果。'};
}

async function finishOpen(page,url,record,target,session,response) {
  if(!/^https?:/.test(page.url()))return failedOpen(page);
  const info=await inspect(page,requested(page,url));
  if(!info)return {state:'open_unconfirmed'};
  if(response)info.status=response.status();
  const redirected=!requested(page,url);
  remember(page,record,target,redirected?null:info.document,session);
  const fault=httpFailure(info);
  if(fault)return fault;
  if(redirected)return {state:'redirected'};
  return {state:'created',document:info.document};
}

// The navigation entry changes on SPA navigation; timeOrigin also changes on reload.
async function stamp(page) {
  return (await inspect(page))?.document;
}

async function sameDocument(a,b) {
  const [first,second]=await Promise.all([stamp(a),stamp(b)]);
  return !!first && first===second;
}

function pairedBlank(dir,session) {
  return path.join(dir,'playwright-tab-paired'+(session==='chrome'?'':'-'+encodeURIComponent(session))+'.id');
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

function remember(page,file,target,doc,session,seen,previousSession) {
  const identity=target ? {target} : {page:page._guid,browser:page.context().browser()._guid};
  fs.writeFileSync(file,JSON.stringify({...identity,doc,session,seen,previousSession}));
}

async function stillManaged(page,entry,via) {
  if(!entry.doc)return false;
  if(via==='cdp') {
    if(!entry.target || entry.target!==await identity(page))return false;
  } else if(entry.page!==page._guid || entry.browser!==page.context().browser()._guid)return false;
  return entry.doc===await stamp(page);
}

async function openChrome(core,dir,url,record,options) {
  // Serialize the extension handshake and blank allocation only. Navigation holds the site lock.
  const reserved=await exclusive('attach-chrome',async waited=>{
    let entries=await registry(core);
    const shared=await sharedChrome(entries,core,options.pinned && options.session);
    if(shared.state)return shared;
    const {available}=shared;
    if(!options.pinned && available.length>1)return {state:'ambiguous_session',sessions:available,
      hint:'检测到多个连接。请核对账号，使用 --session 指定要打开网页的连接。'};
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
    let allocated=false;
    try {
      const tabs=matches(browser,url);
      if(tabs.length>1)return {state:'duplicate',count:tabs.length};
      if(tabs.length) {
        const info=await inspect(tabs[0]);
        return httpFailure(info) || {state:'ready',via:'session',session:label,document:info.document};
      }
      if(matchesSite(browser,url).length)return {state:'page_changed'};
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
        const marker=pairedBlank(dir,label), previous=remembered(marker);
        const blank=previous.page && pages.find(p=>p._guid===previous.page);
        if(blank) {
          fs.rmSync(marker,{force:true});
          if(await stillManaged(blank,previous,'session') && await emptyBlank(blank))page=blank;
        }
      }
      // The extension exposes contexts, not a browser-level CDP session.
      page ||= await contexts[0].newPage();
      allocated=true;
      return {browser,page,session:label};
    } finally {if(!allocated)await browser.close();}
  },3000);
  if(!reserved.browser)return reserved;
  const {browser,page,session}=reserved;
  try {
    let response;
    try {response=await page.goto(url.href,{waitUntil:'commit',timeout:15000});}
    catch {return await failedOpen(page);}
    return {...await finishOpen(page,url,record,null,session,response),via:'session',session};
  } finally {await browser.close();}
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
  return finishOpen(page,url,record,targetId,recoveryName);
}

async function identity(page) {
  const client = await page.context().newCDPSession(page);
  try { return (await client.send('Target.getTargetInfo')).targetInfo.targetId; }
  finally { await client.detach(); }
}

// Consult the form's own initial values, including an implicit first selection.
function closeWarning() {
  // A second browser client can respond to a native prompt before this session sees it.
  if(window.onbeforeunload)return 'confirmation_required';
  const edited=window[Symbol.for('init-kit.edited')];
  for(const el of document.querySelectorAll('input,textarea,select,[contenteditable]')) {
    if(edited?.has(el) && (el.isContentEditable || el.type!=='hidden' && el.value===''))return 'possible_draft';
    if(el.isContentEditable) {
      if(el.textContent.trim() || el.querySelector('img,video'))return 'possible_draft';
      continue;
    }
    if(el.tagName==='SELECT') {
      const options=[...el.options];
      if(el.multiple) {
        if(options.some(o=>o.selected!==o.defaultSelected))return 'possible_draft';
      } else {
        let initial=options.findLastIndex(o=>o.defaultSelected);
        if(initial<0 && el.size<=1)initial=options.findIndex(o=>!o.matches(':disabled'));
        if(el.selectedIndex!==initial)return 'possible_draft';
      }
    } else if(el.tagName==='INPUT' && ['checkbox','radio'].includes(el.type)) {
      if(el.checked!==el.defaultChecked)return 'possible_draft';
    } else if(el.tagName==='TEXTAREA' ||
         (el.tagName==='INPUT' && !['hidden','button','submit','reset','image'].includes(el.type))) {
      if(el.value!==el.defaultValue) {
        // Some inputs (for example range and color) have normalized defaults.
        if(el.tagName==='TEXTAREA')return 'possible_draft';
        const initial=el.cloneNode();
        initial.value=el.defaultValue;
        if(el.value!==initial.value)return 'possible_draft';
      }
    }
  }
  return null;
}

async function closeManaged(page,record,via,url) {
  const entry=remembered(record);
  if(!await stillManaged(page,entry,via))return {state:'not_managed'};
  for (const frame of page.frames()) {
    const warning=await frame.evaluate(closeWarning);
    if(warning)return {state:warning};
  }
  if(!requested(page,url) || entry.doc!==await stamp(page))return {state:'page_changed'};
  let dismissed;
  const decline=dialog=>{dismissed=dialog.dismiss().then(()=>true,()=>false);};
  page.on('dialog',decline);
  try {
    await page.close({runBeforeUnload:true});
    if (!page.isClosed()) await page.waitForEvent('close',{timeout:2500}).catch(e=>{
      if(e.name!=='TimeoutError') throw e;
    });
    if(dismissed && !await dismissed)return {state:'close_unconfirmed',hint:'其他连接可能处理了离开提示，请先核对原页。'};
    if (!page.isClosed()) return {state:dismissed?'confirmation_required':'close_unconfirmed'};
    fs.rmSync(record,{force:true});
    return {state:'closed'};
  } finally { page.off('dialog',decline); }
}

const help='tab https://目标网址 [--session=名称] [--session-only] [--open | --file=任务.cjs | --close] [--document=页面标识]。'
  +'查看原页用 tab 网址。确认已关闭后才用 --open --previous-closed。已同意远程调试时可用 --recover。'
  +'任务文件导出 async page=>...，可选导出 check(page) 核对账号和单据。';

function previousTab(result) {
  return {...result,executed:false,hint:'当前连接看不到原页，无法判断是否已关闭。请保留原页，可选回原标签或暂时跳过。仅确认已关闭时使用 --open --previous-closed。'};
}

async function manage(core,dir,args,channel='chrome') {
  if(fs.existsSync(path.join(dir,'playwright-tabs-disabled')))return {state:'disabled'};
  const {positionals,values} = parseArgs({args,allowPositionals:true,options:{
    session:{type:'string'},document:{type:'string'},recover:{type:'boolean'},
    'session-only':{type:'boolean'},open:{type:'boolean'},'previous-closed':{type:'boolean'},
    close:{type:'boolean'},file:{type:'string'}
  }});
  const url=new URL(positionals[0]);
  if(url.protocol!=='https:' || url.username || url.password || positionals.length!==1 ||
     values.session==='' || values.file==='' || values.document==='' || (values.document && values.open) || (values['session-only'] && values.recover) ||
     (values['previous-closed'] && !values.open) ||
     [values.open,values.close,values.file].filter(Boolean).length>1)
    throw new Error('Invalid tab command');
  values.pinned=values['session-only'] || !!(values.session && (values.open || values.file || values.close));
  values.session ||= 'chrome';
  const record=path.join(dir,'playwright-tab-'+encodeURIComponent(url.host)+'.id');
  const result=await exclusive(encodeURIComponent(url.host),async waited=>{
    // A waiter may inspect the result, never replay another task or create another tab.
    if(waited) {
      const check=await runTab(core,dir,url,channel,record,{session:values.session,pinned:values.pinned});
      if(values.file || values.close || (values.open && check.state!=='ready'))
        return {state:'busy',executed:false,recheck:check.state};
      return check;
    }
    return runTab(core,dir,url,channel,record,values);
  },3000);
  if(result.state==='check_previous_tab' || (['not_in_session','session_missing','remote_debugging_off','not_found'].includes(result.state) &&
      fs.existsSync(record)))return previousTab(result);
  return result;
}

// A reselected tab can move to a different session. Only a matching document is portable.
// A user-requested --session-only, a close, or a new tab never switches accounts.
async function reselected(core,dir,url,record,values,missing) {
  if(!values.pinned || values['session-only'] || !(values.file || values.open) ||
     !['not_in_session','session_missing'].includes(missing.state))return missing;
  const old=remembered(record);
  const expected=values.document || old.doc || old.seen;
  if(!expected || (old.session!==values.session && old.previousSession!==values.session))return missing;
  const other=await connect(core,{},url,dir,record);
  if(!other.browser)return missing;
  if(other.page && await stamp(other.page)===expected)return other;
  await other.browser.close();
  return missing;
}

const changed=()=>({state:'page_changed',executed:false,hint:'页面已变化，请用 tab 核对完整网址、账号和单据，再使用新的 --document。'});

async function usePage(page,via,session,url,record,values) {
  const info=await inspect(page);
  const fault=httpFailure(info);
  if(fault)return {...fault,via,session};
  const doc=info.document;
  if(!requested(page,url) || (values.document && doc!==values.document))return changed();
  if(values.close)return {...await closeManaged(page,record,via,url),via};
  const old=remembered(record);
  const prior=old.doc || old.seen;
  const same=doc && doc===prior;
  const sameSession=!old.session || old.session===session;
  if(values.file && !values.document) {
    if(prior && !same && (sameSession || !values.pinned || old.previousSession===session))return changed();
    if(!same && url.href===url.origin+'/' && page.url()!==url.href)return changed();
  }
  // Observation and recovery never confer the right to close a user's document.
  if((!old.page && !old.target) || (same && !sameSession) ||
     (!values.file && !same && sameSession && !old.doc)) {
    remember(page,record,via==='cdp'?await identity(page):null,undefined,session,doc,same?old.session:undefined);
  }
  if(!values.file)return {state:'ready',via,session,document:doc};
  const task=require(path.resolve(values.file));
  if(task.check) {
    const verified=await Promise.resolve().then(()=>task.check(page)).catch(()=>false);
    if(verified!==true)return {state:'target_unconfirmed',executed:false,via,session,
      hint:'未能确认目标账号或单据，任务没有执行。'};
  }
  if(!doc || doc!==await stamp(page) || !requested(page,url))return changed();
  try {return {state:'completed',via,session,result:await task(page)};}
  catch {return {state:'action_unconfirmed',via,session};}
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
  if(!connection.browser)connection=await reselected(core,dir,url,record,values,connection);
  if(values.open && !values.recover && channel==='chrome' &&
     ['session_missing','not_in_session'].includes(connection.state))
    return openChrome(core,dir,url,record,values);
  if(!connection.browser)return connection;
  const {browser,via,session}=connection;
  try {
    const tabs=matches(browser,url);
    if(tabs.length>1)return {state:'duplicate',count:tabs.length,via};
    if(!tabs.length) {
      if(matchesSite(browser,url).length)return changed();
      if(via!=='cdp')return {state:'not_in_session',via};
      if(!values.open)return {state:'not_found',via};
      return {...await create(browser,url,record,values['previous-closed']),via,session};
    }
    const page=tabs[0];
    if(connection.page && connection.page!==page)return changed();
    return await usePage(page,via,session,url,record,values);
  } finally {await browser.close();}
}

async function main(entry, preferred, args) {
  if(args.includes('--help') || args.includes('-h'))return {state:'help',usage:help};
  if(preferred!=='chrome') return {state:'use_preferred_browser'};
  const core=path.resolve(entry,'../../../playwright-core');
  // Cache library compilation only for commands that cannot load user task modules.
  if(!args.some(arg=>arg==='--file' || arg.startsWith('--file=')))
    require('node:module').enableCompileCache();
  try {return await manage(core,__dirname,args);}
  catch(e) {
    if(e.code==='ERR_INVALID_URL' || e.code?.startsWith('ERR_PARSE_ARGS_') || e.message==='Invalid tab command') {
      process.exitCode=2;
      return {state:'invalid_arguments',executed:false,usage:help};
    }
    throw e;
  }
}
module.exports={main,manage,attach,isChromeAttach,needsTarget};
