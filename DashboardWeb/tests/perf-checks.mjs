// Headless browser cost check (no npm packages). Run DisplayChecks first so _tmp fixtures exist.
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { createServer } from 'node:http';
import { existsSync, readFileSync, mkdtempSync, rmSync } from 'node:fs';
import { tmpdir, homedir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { setTimeout as delay } from 'node:timers/promises';
const root=resolve(dirname(fileURLToPath(import.meta.url)),'..');
const temp=join(root,'docs/contract/_tmp');
const p1=JSON.parse(readFileSync(join(temp,'snapshot-real.json'))),p2=JSON.parse(readFileSync(join(temp,'snapshot-page2.json')));
const icons=join(homedir(),'AppData/Roaming/r2modmanPlus-local/DysonSphereProgram/profiles/TEST/BepInEx/config/DashboardWeb/icons');
const buildings=join(root,'../IconFix/icons-export/png');
const exe=process.env.CHROME||'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
let serial=0;
const send=(res,type,bytes,code=200)=>{res.writeHead(code,{'Content-Type':type,'Cache-Control':'no-store'});res.end(bytes);};
const server=createServer((req,res)=>{
  const u=new URL(req.url,'http://localhost'),q=u.searchParams;
  if(u.pathname==='/api/v1/snapshot'){
    const tab=q.get('page')||'p1';const d=structuredClone(tab==='p2'?p2:p1);
    const n=++serial;
    // Simulate changing production values every poll (real game updates most cards each second).
    for(const c of d.cards){
      const x=c.data||{};
      if(typeof x.production==='number'){ x.production += n*17; if(x.fields&&x.fields[0]) x.fields[0].text=String(Math.round(x.production)); }
      if(typeof x.consumption==='number'){ x.consumption += n*13; if(x.fields&&x.fields[1]) x.fields[1].text=String(Math.round(x.consumption)); }
      if(x.history&&Array.isArray(x.history.product)){ x.history.product[59]=(x.history.product[59]||0)+n; }
    }
    Object.assign(d,{sessionId:'perf',sequence:n,sampledAt:new Date().toISOString(),preview:true,grid:{...d.grid,source:'game',uiHeight:1280,width:2243.556,height:1236,originX:20,originY:38,left:32,top:44,right:0,bottom:0}});
    return send(res,'application/json',JSON.stringify(d));
  }
  if(u.pathname==='/api/v1/icon'){
    const ref=q.get('ref')||'';const m=/^(item|tech):(\d+)$/.exec(ref);if(!m)return send(res,'text/plain','',404);
    const f=[join(icons,ref.replace(':','-')+'.png'),join(buildings,'building_'+m[2]+'.png')].find(existsSync);
    return f?send(res,'image/png',readFileSync(f)):send(res,'text/plain','',404);
  }
  const file=u.pathname==='/'?'index.html':u.pathname.slice(1);
  if(!['index.html','charts.js','app.js','app.css'].includes(file))return send(res,'text/plain','',404);
  return send(res,file.endsWith('js')?'application/javascript':file.endsWith('css')?'text/css':'text/html',readFileSync(join(root,'src/Assets',file)));
});
server.listen(0,'127.0.0.1');await once(server,'listening');const origin='http://127.0.0.1:'+server.address().port;
const profile=mkdtempSync(join(tmpdir(),'dw-perf-'));
const browser=spawn(exe,['--headless=new','--disable-gpu','--no-first-run','--no-default-browser-check','--disable-background-networking','--disable-extensions','--disable-sync','--remote-debugging-port=0','--user-data-dir='+profile,'about:blank'],{stdio:['ignore','ignore','pipe'],windowsHide:true});
let client,command,id=0,session;
try{
  const socket=await new Promise((ok,bad)=>{const timer=setTimeout(()=>bad(Error('startup timeout')),15000);browser.on('error',bad);browser.stderr.on('data',b=>{const m=/DevTools listening on (ws:\/\/127\.0\.0\.1:\d+\/[^\s]+)/.exec(b.toString());if(m){clearTimeout(timer);ok(m[1]);}});});
  client=new WebSocket(socket);await once(client,'open');const promises=new Map();
  command=(method,params={},sid=session)=>new Promise((ok,bad)=>{const n=++id;const timer=setTimeout(()=>{promises.delete(n);bad(Error('CDP timeout '+method));},15000);promises.set(n,m=>{clearTimeout(timer);m.error?bad(Error(JSON.stringify(m.error))):ok(m.result);});client.send(JSON.stringify({id:n,method,params,sessionId:sid}));});
  client.onmessage=({data})=>{const m=JSON.parse(data);if(promises.has(m.id)){promises.get(m.id)(m);promises.delete(m.id);}};
  const t=await command('Target.createTarget',{url:'about:blank'});session=(await command('Target.attachToTarget',{targetId:t.targetId,flatten:true})).sessionId;
  await command('Runtime.enable');await command('Page.enable');await command('Performance.enable');
  const ev=async e=>{const r=await command('Runtime.evaluate',{expression:e,returnByValue:true,awaitPromise:true});if(r.exceptionDetails)throw Error(r.exceptionDetails.text);return r.result.value;};
  const wait=async e=>{for(let i=0;i<200;i++){if(await ev(e))return;await delay(100);}throw Error('timeout '+e);};
  const metrics=async()=>Object.fromEntries((await command('Performance.getMetrics')).metrics.map(x=>[x.name,x.value]));
  await command('Emulation.setDeviceMetricsOverride',{width:2560,height:1440,deviceScaleFactor:1,mobile:false});
  await command('Page.navigate',{url:origin+'/?page=p1'});
  await wait(`document.querySelectorAll('article.slot').length===35 && document.querySelectorAll('.sprite image').length>30`);
  await delay(2500);
  let before=await metrics();
  await delay(10000);
  let after=await metrics();
  const keys=['TaskDuration','ScriptDuration','LayoutDuration','RecalcStyleDuration','JSHeapUsedSize','Nodes','JSEventListeners'];
  const out={};for(const k of keys)out[k]=+(after[k]-before[k]).toFixed(4);
  console.log('p1 10s metrics (2560x1440, 1Hz):',JSON.stringify(out),'polled',await ev('document.querySelector(\'#sampledText\').textContent'),'cards',await ev('document.querySelectorAll(\'article\').length'));
  console.log('per poll avg ms: task', (out.TaskDuration*1000/10).toFixed(1), 'script', (out.ScriptDuration*1000/10).toFixed(1), 'layout', (out.LayoutDuration*1000/10).toFixed(1), 'style', (out.RecalcStyleDuration*1000/10).toFixed(1));
  console.log('nodes',out.Nodes,'listeners',out.JSEventListeners,'heapKB',Math.round(after.JSHeapUsedSize/1024));
  await command('Emulation.setCPUThrottlingRate',{rate:4});
  before=await metrics();await delay(10000);after=await metrics();
  const o2={};for(const k of keys)o2[k]=+(after[k]-before[k]).toFixed(4);
  console.log('p1 10s metrics (4x CPU throttle):',JSON.stringify(o2));
  await command('Page.navigate',{url:origin+'/?page=p2'});
  await wait(`document.querySelectorAll('article.slot').length===24 && document.querySelectorAll('.sprite image').length>=24`);
  await command('Emulation.setCPUThrottlingRate',{rate:1});
  await delay(2000);before=await metrics();await delay(10000);after=await metrics();
  const o3={};for(const k of keys)o3[k]=+(after[k]-before[k]).toFixed(4);
  console.log('p2 10s metrics (2560x1440, 1Hz):',JSON.stringify(o3));
  console.log('per poll avg ms: task', (o3.TaskDuration*1000/10).toFixed(1), 'script', (o3.ScriptDuration*1000/10).toFixed(1), 'layout', (o3.LayoutDuration*1000/10).toFixed(1), 'style', (o3.RecalcStyleDuration*1000/10).toFixed(1));
}catch(e){console.error(e);process.exitCode=1;}finally{server.close();server.closeAllConnections();const closed=browser.exitCode==null?once(browser,'exit'):Promise.resolve();if(command&&client?.readyState===1)await command('Browser.close',{},null).catch(()=>{});client?.close();const timer=setTimeout(()=>browser.kill(),3000);await closed;clearTimeout(timer);rmSync(profile,{recursive:true,force:true,maxRetries:6,retryDelay:150});}
