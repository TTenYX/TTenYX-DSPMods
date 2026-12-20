// Node 22+; browser replay of the remaining dashboard presets (transport 5,
// atField 5, veinGroup 4, singleProducer 3, singleStorage 3, singleMonitor 3,
// itemProduction 3x2). Fixture: docs/contract/_tmp/snapshot-all.json
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { createServer } from 'node:http';
import { existsSync, readFileSync, mkdtempSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir, homedir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { setTimeout as delay } from 'node:timers/promises';
import assert from 'node:assert/strict';

const root=resolve(dirname(fileURLToPath(import.meta.url)),'..');
const temp=join(root,'docs/contract/_tmp');
const assets=process.env.DW_ASSETS || join(root,'src/Assets');
const output=process.env.DW_SHOTS || join(root,'docs/screenshots');
const icons=process.env.DW_ICONS || join(homedir(),'AppData/Roaming/r2modmanPlus-local/DysonSphereProgram/profiles/TEST/BepInEx/config/DashboardWeb/icons');
const exe=process.env.CHROME || 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
const all=JSON.parse(readFileSync(join(temp,'snapshot-all.json')));
mkdirSync(output,{recursive:true});
const PAGES=[['p5','transport',5,['利用率','工作中','铁块']],['p6','atField',5,['耐久度','全球填充度','当前蓄能','能量池容量']],
  ['p7','veinGroup',4,['总储量','最少储量']],['p8','single-devices',9,['正常运转','设施仓储','目标条件','不满足']],['p9','production-3x2',1,['生产速率','消耗速率']]];
let serial=0;
function send(res,type,bytes,code=200){res.writeHead(code,{'Content-Type':type,'Cache-Control':'no-store'});res.end(bytes);}
const server=createServer((req,res)=>{
  const url=new URL(req.url,'http://localhost'); const {pathname:path,searchParams:q}=url;
  if(path==='/api/v1/snapshot'){
    const tab=q.get('page')||'p5';
    const fixture=structuredClone(all);
    fixture.page = fixture.pages.find(p=>p.id===tab) || fixture.pages[0];
    fixture.cards = all.cards.filter(c=>String(c.id).startsWith(tab+'-'));
    Object.assign(fixture,{sequence:++serial,sampledAt:new Date().toISOString(),preview:true});
    return send(res,'application/json; charset=utf-8',JSON.stringify(fixture));
  }
  if(path==='/api/v1/icon'){
    const ref=q.get('ref')||''; const file=join(icons,ref.replace(':','-')+'.png');
    if(!existsSync(file)) return send(res,'text/plain','not cached',404);
    return send(res,'image/png',readFileSync(file));
  }
  const filename=path==='/'?'index.html':path.slice(1);
  if(!['index.html','presets.js','charts.js','app.js','app.css'].includes(filename)) return send(res,'text/plain','missing',404);
  return send(res,filename.endsWith('js')?'application/javascript':filename.endsWith('css')?'text/css':'text/html; charset=utf-8',readFileSync(join(assets,filename)));
});
server.listen(0,'127.0.0.1');await once(server,'listening');
const origin='http://127.0.0.1:'+server.address().port;
const profile=mkdtempSync(join(tmpdir(),'dw-all-'));
const browser=spawn(exe,['--headless=new','--disable-gpu','--no-first-run','--no-default-browser-check','--disable-background-networking',
  '--disable-extensions','--disable-sync','--remote-debugging-port=0','--user-data-dir='+profile,'about:blank'],{stdio:['ignore','ignore','pipe'],windowsHide:true});
let client, command, id=0, session;
try {
  const socketUrl=await new Promise((done,fail)=>{
    const timer=setTimeout(()=>fail(Error('headless startup timeout')),15000);
    browser.on('error',fail);browser.on('exit',()=>{clearTimeout(timer);fail(Error('early Chromium exit'));});
    browser.stderr.on('data',b=>{const m=/DevTools listening on (ws:\/\/127\.0\.0\.1:\d+\/[^\s]+)/.exec(b.toString());if(m){clearTimeout(timer);done(m[1]);}});
  });
  client=new WebSocket(socketUrl);await once(client,'open');
  const promises=new Map();
  command=(method,params={},sid=session)=>new Promise((ok,bad)=>{
    const nonce=++id; const timer=setTimeout(()=>{promises.delete(nonce);bad(Error('CDP timeout '+method));},10000);
    promises.set(nonce,msg=>{clearTimeout(timer); if(msg.error)bad(Error(JSON.stringify(msg.error))); else ok(msg.result);});
    client.send(JSON.stringify({id:nonce,method,params,sessionId:sid}));
  });
  const unhandled=[];
  client.onmessage=({data})=>{
    const m=JSON.parse(data);
    if(m.method==='Runtime.exceptionThrown') unhandled.push(m.params.exceptionDetails.exception?.description||m.params.exceptionDetails.text);
    if(m.method==='Runtime.consoleAPICalled' && ['error','warning'].includes(m.params.type)) unhandled.push(m.params.args.map(a=>a.value||a.description).join(';'));
    if(promises.has(m.id)){promises.get(m.id)(m);promises.delete(m.id);}
  };
  const target=await command('Target.createTarget',{url:'about:blank'});
  session=(await command('Target.attachToTarget',{targetId:target.targetId,flatten:true})).sessionId;
  await command('Runtime.enable');await command('Page.enable');
  const evaluate=async expression=>{
    const r=await command('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});
    if(r.exceptionDetails) throw Error(r.exceptionDetails.exception?.description||r.exceptionDetails.text);
    return r.result.value;
  };
  const until=async expression=>{
    const deadline=performance.now()+12000;
    for(;;){
      if(unhandled.length) throw Error(unhandled.join('\n'));
      if(await evaluate(expression))break;
      if(performance.now()>deadline) throw Error('timeout '+expression+'\n'+(await evaluate('document.body?.innerText.slice(0,500)')));
      await delay(80);
    }
    await evaluate('new Promise(done=>requestAnimationFrame(()=>requestAnimationFrame(()=>done(true))))');
  };
  await command('Emulation.setDeviceMetricsOverride',{width:2560,height:1440,deviceScaleFactor:1,mobile:false});
  const shot=async name=>{
    const r=await command('Page.captureScreenshot',{format:'png',captureBeyondViewport:false});
    writeFileSync(join(output,name+'.png'),Buffer.from(r.data,'base64'));
  };
  async function report(label){
    const r=await evaluate(`(()=>{
      const all=s=>[...document.querySelectorAll(s)];const first=s=>document.querySelector(s);
      const out=[];
      for(const v of all('.native-chart text')){
        const a=v.getBBox(),b=v.ownerSVGElement.viewBox.baseVal;
        if(a.x<-.5||a.y<-.5||a.x+a.width>b.width+.5||a.y+a.height>b.height+.5)out.push(v.closest('article').dataset.id+':'+v.textContent.slice(0,30));
      }
      return {cards:all('article.slot').length,svg:all('.native-chart').length,images:all('.sprite image').length,
        clipped:out,empty:all('.is-unsupported').length,texts:all('.native-chart').map(s=>s.textContent).join(' | ').slice(0,2000)};
    })()`);
    console.log(label, JSON.stringify({cards:r.cards,svg:r.svg,images:r.images,clipped:r.clipped,empty:r.empty}));
    assert.deepEqual(r.clipped,[],label+': clipped SVG text');
    assert.equal(r.empty,0,label+': unsupported card rendered');
    return r;
  }
  for (const [pid,name,n,want] of PAGES) {
    await command('Page.navigate',{url:origin+'/?page='+pid});
    await until(`document.querySelectorAll('article.slot').length===${n}`);
    await delay(500);
    await shot('web-presets-'+name);
    const r=await report(pid+'/'+name);
    assert.equal(r.cards,n,pid+' card count'); assert.equal(r.svg,n,pid+' all native');
    for(const w of want) assert.ok(r.texts.includes(w),pid+' missing text '+w);
  }
  assert.deepEqual(unhandled,[]);
  console.log('PASS all remaining presets replay');
} catch(e){ console.error(e); process.exitCode=1; }
finally {
  server.close();server.closeAllConnections();
  const closed=browser.exitCode==null?once(browser,'exit'):Promise.resolve();
  if(command&&client?.readyState===1) await command('Browser.close',{},null).catch(()=>{});
  client?.close();
  const timer=setTimeout(()=>browser.kill(),3000);await closed;clearTimeout(timer);
  rmSync(profile,{recursive:true,force:true,maxRetries:6,retryDelay:150});
}
