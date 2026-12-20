// Node 22+; first run the DisplayChecks fixture. No npm packages or installed browser profile required.
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { createServer } from 'node:http';
import { existsSync, readFileSync, mkdtempSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir, homedir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { setTimeout as delay } from 'node:timers/promises';
import assert from 'node:assert/strict';

const root=resolve(dirname(fileURLToPath(import.meta.url)), '..');
const temp=join(root,'docs/contract/_tmp');
const assets=process.env.DW_ASSETS || join(root,'src/Assets');
const output=process.env.DW_SHOTS || join(temp,'screens');
const icons=process.env.DW_ICONS || join(homedir(),'AppData/Roaming/r2modmanPlus-local/DysonSphereProgram/profiles/TEST/BepInEx/config/DashboardWeb/icons');
const buildings=process.env.DW_BUILDINGS || join(root,'../IconFix/icons-export/png');
const exe=process.env.CHROME || 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
const p1=JSON.parse(readFileSync(join(temp,'snapshot-real.json'))),p2=JSON.parse(readFileSync(join(temp,'snapshot-page2.json')));
mkdirSync(output,{recursive:true});
// The archived snapshot lacked the detailed entries. Exercise those new branches
// with separately labelled examples, not made-up values in the production UI.
const power=p1.cards.find(c=>c.type==='power').data, tech=p1.cards.find(c=>c.type==='tech').data;
const rows=(entries)=>entries.map(([itemId,name,count,text,share])=>({itemId,name,count,text,share}));
power.generators=rows([[2210,'人造恒星',7456,'2.14 TW',.99955],[2208,'射线接收站',16,'960 MW',.00045]]);
power.consumers=rows([[2318,'重组式制造台',85300,'338 GW',.275],[2902,'自演化研究站',60200,'286 GW',.232],
  [2310,'微型粒子对撞机',18136,'226 GW',.184],[2319,'负熵熔炉',74900,'220 GW',.179],[2104,'星际物流运输站',1558,'63.0 GW',.051],[2302,'冶炼设备',1000,'97.2 GW',.079]]);
Object.assign(power,{generationText:'2.14 T',consumptionText:'1.23 T',energyConsumptionText:'165 P',generatorTotalText:'2.14 TW',consumerTotalText:'1.23 TW'});
tech.speedText='5.72M';tech.researchHistory=Array.from({length:120},(_,i)=>Math.round(1000-15*Math.sin(i*.8)));
let ui=1280, serial=0, paused=false, fail=false, cold=true, mode='', unhandled=[], snapshotRequests=0, mutate=0;
const grids=JSON.parse(readFileSync(join(temp,'grids.json')));
function grid(height) { return {...grids[height],source:'game'}; }
function send(res, type, bytes,code=200) {
  res.writeHead(code,{'Content-Type':type, 'Cache-Control':type==='image/png'?'private, max-age=300':'no-store'});
  res.end(bytes);
}
const server=createServer((req,res)=>{
  const url=new URL(req.url,'http://localhost'); const {pathname:path,searchParams:q}=url;
  if (path==='/api/v1/snapshot') {
    snapshotRequests++;
    if (fail) return send(res,'text/plain','offline',503);
    const tab=q.get('page') || 'p1';
    const fixture=structuredClone(tab==='p2'?p2:p1);
    if (tab==='p3') {fixture.cards=[];fixture.page=fixture.pages[2];}
    if (mode==='edge') {
      // At UI height 1080 the top inset is 54. -3 lies inside that inset;
      // -7 actually crosses the viewport boundary and must create scroll room.
      const test=fixture.cards[0];test.pos.x=-8;test.pos.y=-7;test.name='<b>safe</b>';
      fixture.cards[1].pos.x=9;fixture.cards[1].pos.y=5;
      const plot=fixture.cards.find(c=>c.presetIndex===4);
      plot.data.history=null;plot.data.historyState='pending';
    }
    if (mode==='menu') {fixture.page=null;fixture.cards=[];fixture.pages=[];}
    if (mode==='fallback') {fixture.page=null;fixture.cards=[];}
    if (mode==='mutate') {const x=fixture.cards[0].data;x.production+=++mutate*1000;x.prodText=String(Math.round(x.production));if(x.fields&&x.fields[0])x.fields[0].text=x.prodText;}
    Object.assign(fixture,{state:mode==='menu'?'menu':paused?'paused':'running',sessionId:mode==='menu'?'':'web-replay',grid:grid(ui),
      sampledAt:new Date().toISOString(),sequence:++serial,preview:true});
    return send(res,'application/json; charset=utf-8',JSON.stringify(fixture));
  }
  if (path==='/api/v1/icon') {
    const ref=q.get('ref');const match=/^(item|tech):(\d+)$/.exec(ref);
    if (!match) return send(res,'text/plain','bad ref',400);
    if (cold && ref==='item:1001') {cold=false;return send(res,'text/plain','queued',404);}
    const files=[join(icons,ref.replace(':','-')+'.png'),join(buildings,'building_'+match[2]+'.png')];
    const file=files.find(existsSync);
    if (!file) return send(res,'text/plain','not cached',404);
    return send(res,'image/png',readFileSync(file));
  }
  const filename=path==='/'?'index.html':path.slice(1);
  if (!['index.html','presets.js','charts.js','app.js','app.css'].includes(filename)) return send(res,'text/plain','missing',404);
  return send(res,filename.endsWith('js')?'application/javascript':filename.endsWith('css')?'text/css':'text/html; charset=utf-8',readFileSync(join(assets,filename)));
});
server.listen(0,'127.0.0.1');await once(server,'listening');
const origin='http://127.0.0.1:'+server.address().port;
const profile=mkdtempSync(join(tmpdir(),'dw-render-'));
const browser=spawn(exe,['--headless=new','--disable-gpu','--no-first-run','--no-default-browser-check','--disable-background-networking',
  '--disable-extensions','--disable-sync','--remote-debugging-port=0','--user-data-dir='+profile,'about:blank'],{stdio:['ignore','ignore','pipe'],windowsHide:true});
let client, command, id=0, session;
try {
  const socketUrl=await new Promise((done,fail)=>{
    const timer=setTimeout(()=>fail(Error('headless startup timeout')),15000);
    browser.on('error',fail);browser.on('exit',()=>{clearTimeout(timer);fail(Error('early Chromium exit'));});
    browser.stderr.on('data',b=>{const match=/DevTools listening on (ws:\/\/127\.0\.0\.1:\d+\/[^\s]+)/.exec(b.toString());if(match){clearTimeout(timer);done(match[1]);}});
  });
  client=new WebSocket(socketUrl);await once(client,'open');
  const promises=new Map();
  command=(method,params={},sid=session)=>new Promise((ok,bad)=>{
    const nonce=++id;
    const timer=setTimeout(()=>{promises.delete(nonce);bad(Error('CDP timeout '+method));},10000);
    promises.set(nonce,msg=>{clearTimeout(timer); if(msg.error)bad(Error(JSON.stringify(msg.error))); else ok(msg.result);});
    client.send(JSON.stringify({id:nonce,method,params,sessionId:sid}));
  });
  client.onmessage=({data})=>{
    const m=JSON.parse(data);
    if(m.method==='Runtime.exceptionThrown') unhandled.push(m.params.exceptionDetails.exception?.description||m.params.exceptionDetails.text);
    if(m.method==='Runtime.consoleAPICalled' && ['error','warning'].includes(m.params.type)) unhandled.push(m.params.args.map(a=>a.value||a.description).join(';'));
    if(promises.has(m.id)){promises.get(m.id)(m);promises.delete(m.id);}
  };
  const target=await command('Target.createTarget',{url:'about:blank'});
  session=(await command('Target.attachToTarget',{targetId:target.targetId,flatten:true})).sessionId;
  await command('Browser.setDownloadBehavior',{behavior:'allow',downloadPath:profile});
  await command('Runtime.enable');await command('Page.enable');
  const evaluate=async expression=>{
    const r=await command('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});
    if(r.exceptionDetails) throw Error(r.exceptionDetails.exception?.description || r.exceptionDetails.text);
    return r.result.value;
  };
  const until=async expression=>{
    const deadline=performance.now()+8500;
    for (;;) {
      if(unhandled.length) throw Error(unhandled.join('\n'));
      if(await evaluate(expression))break;
      if(performance.now()>deadline) throw Error('timeout '+expression+'\n'+(await evaluate('document.body?.innerText.slice(0,240)')));
      await delay(70);
    }
    await evaluate('new Promise(done=>requestAnimationFrame(()=>requestAnimationFrame(()=>done(true))))');
  };
  const resize=(width,height)=>command('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
  const click=sel=>evaluate(`document.querySelector(${JSON.stringify(sel)}).click()`);
  const shot=async name=>{
    const r=await command('Page.captureScreenshot',{format:'png',captureBeyondViewport:false});
    writeFileSync(join(output,name+'.png'),Buffer.from(r.data,'base64'));
  };
  async function report(label, expected) {
    const r=await evaluate(`(()=>{
      const all=s=>[...document.querySelectorAll(s)];const first=s=>document.querySelector(s);
      const box=s=>{const {x,y,width,height}=first(s).getBoundingClientRect();return [x,y,width,height].map(v=>+v.toFixed(2))};
      const out=[];
      for(const v of all('.native-chart text')){
        const a=v.getBBox(),b=v.ownerSVGElement.viewBox.baseVal;
        if(a.x<-.5||a.y<-.5||a.x+a.width>b.width+.5||a.y+a.height>b.height+.5)out.push(v.closest('article').dataset.id+':'+v.textContent);
      }
      return {cards:all('article').length,svg:all('.native-chart').length,plots:all('.history[data-count="60"]').length,
        zeros:all('.history[data-peak="0"]').length,axes:all('.axis').length,images:all('.sprite image').length,
        powerRows:all('.detail-row').length,tech:all('.research-history[data-count="120"]').length,
        grid:first('#gridSize').textContent,board:box('#board'),first:box('article'),
        scroll:[first('#viewport').scrollWidth-first('#viewport').clientWidth,first('#viewport').scrollHeight-first('#viewport').clientHeight],
        stack:first('#board').classList.contains('stack'),out};
    })()`);
    console.log(label, JSON.stringify(r));
    for(const [k,v] of Object.entries(expected)) assert.deepEqual(r[k],v,label+': '+k);
    assert.deepEqual(r.out,[],label+': clipped SVG text');
    return r;
  }
  const check1={cards:35,svg:35,plots:19,zeros:0,axes:19,powerRows:7,tech:1};
  const check2={cards:24,svg:24,plots:24,zeros:2,axes:24,powerRows:0,tech:0};
  await resize(2560,1440);
  await command('Page.navigate',{url:origin+'/?page=p1'});
  await until(`document.querySelectorAll('article.slot').length===35 && document.querySelectorAll('.sprite image').length>=34 && !!document.querySelector('[data-icon="item:1001"]')`);
  await shot('web-p1-2560');
  const start=await report('p1/1280',{...check1,grid:'152 × 80',stack:false,scroll:[0,0]});
  assert.ok(Math.abs(start.first[2]-261)<1.5 && Math.abs(start.first[0]-58.5)<1.5);
  assert.equal(await evaluate(`document.querySelector('[data-id="p1-0"]').querySelectorAll('.field').length`),2);
  assert.equal(await evaluate(`document.querySelector('[data-id="p1-12"] [data-field="refRate"] .value').textContent.includes('11.6')`),true);
  // Same DOM node must survive a value update (in-place SVG patch, not full rebuild).
  await evaluate(`window.__keepCard=document.querySelector('[data-id="p1-0"]'); window.__keepText=window.__keepCard.querySelector('[data-field="prodRate"]').textContent; true`);
  mode='mutate'; await until(`document.querySelector('[data-id="p1-0"] [data-field="prodRate"]').textContent!==window.__keepText`);
  assert.ok(await evaluate(`document.querySelector('[data-id="p1-0"]')===window.__keepCard`),'native card was rebuilt instead of patched');
  mode=''; await until(`document.querySelector('[data-id="p1-0"] [data-field="prodRate"]').textContent===window.__keepText`);
  await click('[data-page="p2"]');
  await until(`document.querySelectorAll('[data-id^="p2-"] .sprite image').length===24`);
  await shot('web-p2-2560');
  const regular=await report('p2/1280',{...check2,grid:'152 × 80',stack:false,scroll:[0,0]});
  assert.deepEqual(regular.board,start.board,'switching tabs must not fit the viewport to content');
  assert.equal(await evaluate(`document.querySelectorAll('article[data-preset="3"] .field').length`),4);
  assert.equal(await evaluate(`document.querySelectorAll('article[data-preset="4"] .field').length`),88);
  ui=1260;paused=true;
  await until(`document.querySelector('#gridSize').title.includes('1260') && document.querySelector('.is-waiting')`);
  const same=await report('p2/1260 paused',{...check2,grid:'152 × 80'});
  assert.ok(Math.abs(same.board[0]-regular.board[0])>5,'change UI height without changing whole cells');
  ui=1080;paused=false;
  await until(`document.querySelector('#gridSize').textContent==='128 × 64'`);
  await shot('web-p2-1080');
  const smaller=await report('p2/1080',{...check2,grid:'128 × 64',scroll:[0,0]});
  assert.ok(smaller.first[2]>regular.first[2]*1.15, 'game grid changed, cards should enlarge');
  await click('[data-page="p1"]');await until(`document.querySelectorAll('[data-id^="p1-"]').length===35`);
  const outside=await report('p1/outlying',{...check1,grid:'128 × 64'});
  assert.ok(outside.scroll.every(v=>v>100),'off-canvas cards still reachable');
  mode='edge';await until(`document.querySelector('.history[data-count="0"]')`);
  assert.equal(await evaluate(`!!document.querySelector('article b')`),false);
  assert.ok(await evaluate(`document.querySelector('#viewport').scrollLeft>0 && document.querySelector('#viewport').scrollTop>0`));
  mode='';ui=1280;await until(`document.querySelector('#gridSize').title.includes('1280')`);
  for(const [w,h] of [[1600,900],[1280,720],[800,1000],[390,844]]) {
    await resize(w,h);
    await until(`document.querySelector('#board').classList.contains('stack')===${w<900} && ((${w}<900) || document.querySelector('#board').getBoundingClientRect().width < ${w})`);
    await report(`${w}x${h}`,{...check1,stack:w<900});
    await shot('web-p1-'+w);
  }
  await resize(1920,1080);
  await until(`document.querySelector('.game-grid') && document.querySelectorAll('article').length===35`);
  await click('[data-page="p3"]');await until(`!!document.querySelector('.board-empty') && !!document.querySelector('#btnExport').disabled`);
  assert.equal(await evaluate(`document.querySelector('#gridSize').textContent`),'152 × 80');
  await command('Page.navigate',{url:origin+'/?page=p2&lang=en'});
  await until(`document.documentElement.lang==='en' && document.querySelectorAll('article.slot').length===24`);
  await report('en p2',check2);assert.ok(await evaluate(`document.querySelector('article').textContent.includes('Total produced')`));
  await click('#btnExport');await until(`window.__dashboardLastExport?.page==='p2'`);
  // Hidden tabs must stop polling; becoming visible again fetches immediately.
  await delay(1200);
  await evaluate(`Object.defineProperty(document,'hidden',{configurable:true,get:()=>true}); document.dispatchEvent(new Event('visibilitychange')); true`);
  await delay(500); const quietAt=snapshotRequests; await delay(1500);
  assert.equal(snapshotRequests,quietAt,'hidden tab kept polling');
  await evaluate(`Object.defineProperty(document,'hidden',{configurable:true,get:()=>false}); document.dispatchEvent(new Event('visibilitychange')); true`);
  for(let i=0;i<30 && snapshotRequests===quietAt;i++) await delay(100);
  assert.ok(snapshotRequests>quietAt,'visible tab did not resume polling');
  await until(`document.querySelectorAll('article.slot').length===24`);
  // A timeout/SimpleJson fallback (no page) must not wipe a previously complete page.
  mode='fallback'; await delay(1700);
  assert.ok(await evaluate(`document.querySelectorAll('article.slot').length===24 && !document.querySelector('#btnExport').disabled`),'fallback snapshot cleared the page');
  mode=''; await until(`document.querySelector('#gridSize').textContent==='152 × 80'`);
  fail=true;await until(`!document.querySelector('#offlineBar').hidden`);
  assert.ok(await evaluate(`document.querySelectorAll('article').length===24 && document.querySelector('#btnExport').disabled`));
  fail=false;mode='menu';await until(`document.querySelectorAll('article').length===0 && document.querySelector('#offlineBar').hidden`);
  assert.deepEqual(unhandled,[]);console.log('PASS browser replay, tabs, export, language, icon retry, pause, live resize, outliers, offline and menu');
} catch (e) { console.error(e);process.exitCode=1; }
finally {
  server.close();server.closeAllConnections();
  const closed = browser.exitCode==null ? once(browser,'exit') : Promise.resolve();
  if (command && client?.readyState===1) await command('Browser.close',{},null).catch(()=>{});
  client?.close();
  const timer=setTimeout(()=>browser.kill(),3000);await closed;clearTimeout(timer);
  rmSync(profile,{recursive:true,force:true,maxRetries:6,retryDelay:150});
}
