/* The desktop board and each SVG use the game's logical UI units. All game-provided
   strings are textContent, never SVG/HTML markup. No external fonts or graphics. */
window.DashboardCharts = (function () {
  'use strict';
  const NS = 'http://www.w3.org/2000/svg';
  const colors = { prod: '#75f7ff', cons: '#ffd297', ref: '#c3cbd2', zero: '#92acbd',
    mut: '#eff7ff', warn: '#ffb98d', label: '#b1c6d9', unit: '#ccdae7' };
  const digits = '"Bahnschrift", "Roboto Condensed", "Arial Narrow", "Segoe UI", sans-serif';
  const labels = '"Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC", "Noto Sans SC", sans-serif';
  // Resource card colours sampled from the game screenshot (protoId -> hex).
  // barColors is indexed by vein type id; graphColors (dots) is a softer palette.
  const resBars = { 1: '#97fbff', 2: '#ffddae', 3: '#9bffd7', 4: '#fffdff', 5: '#fcfbcb', 6: '#ffd269',
    8: '#e1fcff', 9: '#fcfdff', 10: '#75f98a', 11: '#e7ff97', 12: '#f8bfff', 13: '#abfafe', 14: '#fecce2' };
  const resDots = { 1: '#7fb9de', 2: '#cf9aaa', 3: '#9fd6b7', 4: '#e2e3ff', 5: '#90a8c2', 6: '#b3bbbe', 8: '#d5eeff' };
  // DashboardOverhaul adds Oil/Gas rate bars to the resource preset-2 bar view.
  // It remaps item ids onto these bar-colour slots (EVeinType: Titanium=4, Silicium=3, Bamboo=13, Fireice=8).
  const overhaulBars = { 7: 4, 1120: 13, 1121: 3 };
  const measure = document.createElement('canvas').getContext('2d');
  const sprites = new Map();
  const n = v => Number.isFinite(+v) ? Math.max(0, +v) : 0;
  const list = a => Array.isArray(a) ? a : [];
  const short = v => Math.round(v * 100) / 100;

  // UIChart.GridPos2AnchoredPos/GridSize2UISize. An incomplete 8-step group
  // has a 2-unit offset, including on the negative side of the origin.
  function units(i) {
    i = Math.trunc(+i || 0);
    return 14 * i + Math.trunc(i / 8) * 4 + Math.sign(i % 8) * 2;
  }

  // Reuse children by position while rendering. The chart structure for a fixed
  // preset/layout is stable, so a per-second value change patches existing nodes
  // instead of allocating a new SVG subtree (and forcing a full layout).
  function node(parent, tag, attrs, value) {
    const index = parent.__next || 0;
    let e = parent.children[index];
    if (!e || e.tagName !== tag) {
      const created = document.createElementNS(NS, tag);
      if (e) parent.replaceChild(created, e);
      else parent.appendChild(created);
      e = created;
    }
    parent.__next = index + 1;
    // A <g> reused as a different role must not keep a history chart's transform.
    // (Only history groups set transform; removing it here also repairs the old
    // pending→ready index shift without scanning every attribute on every node.)
    if (!('transform' in attrs) && e.hasAttribute('transform')) e.removeAttribute('transform');
    for (const k in attrs) {
      const next = String(attrs[k]);
      if (e.getAttribute(k) !== next) e.setAttribute(k, next);
    }
    if (value != null) {
      const next = String(value);
      if (e.textContent !== next) e.textContent = next;
    }
    e.__next = 0;
    return e;
  }

  function trimChildren(el) {
    const used = el.__next;
    if (used !== undefined) {
      while (el.children.length > used) el.removeChild(el.lastElementChild);
    }
    for (let i = 0; i < el.children.length; i++) trimChildren(el.children[i]);
  }
  function text(parent, x, y, str, size, tone, anchor, limit, face) {
    const t = node(parent, 'text', { x, y, 'font-size': size, 'text-anchor': anchor || 'start',
      fill: colors[tone] || tone, 'dominant-baseline': 'central', class: face || 'value' }, str);
    if (t.hasAttribute('textLength')) t.removeAttribute('textLength');
    if (t.hasAttribute('lengthAdjust')) t.removeAttribute('lengthAdjust');
    // Shrink just the overlong run. No dropping an entire field, unit or group of digits.
    if (limit && measure) {
      measure.font = (face === 'heading' ? 'bold ' : '400 ') + size + 'px ' + (face ? labels : digits);
      if (measure.measureText(String(str)).width > limit - 1) {
        t.setAttribute('textLength', Math.max(1, limit - 1));
        t.setAttribute('lengthAdjust', 'spacingAndGlyphs');
      }
    }
    return t;
  }
  function rect(parent, x, y, w, h, fill) {
    return node(parent, 'rect', {x, y, width:w, height:h, fill});
  }
  function disk(parent, x, y, r, c) {
    return node(parent, 'circle', {cx:x, cy:y, r, fill:c});
  }
  function arc(parent, x, y, r, from, portion, color, stroke) {
    if (!(portion > 0)) return;
    const p = Math.min(1, portion) * 100;
    node(parent, 'circle', {cx:x, cy:y, r, fill:'none', stroke:color, 'stroke-width':stroke,
      pathLength:100, 'stroke-dasharray':p + ' ' + (100-p), transform:`rotate(${from * 360 - 90} ${x} ${y})`});
  }

  // The first icon request can queue the sprite and return 404. Keep a stable
  // placeholder and retry even if the underlying card never changes (e.g. paused).
  function icon(parent, ref, x, y, size, plate, alt) {
    if (plate) disk(parent, x, y, plate / 2, '#0a263f98');
    const group = node(parent, 'g', {class:'sprite'});
    group.__iconRef = ref;
    group.__iconShown = false;
    node(group, 'title', {}, alt || '');
    const fallback = text(group, x, y, Array.from(alt || '·')[0], Math.min(16, size*.55), 'label','middle',size,'caption');
    if (!/^(item|tech|vein):\d+$/.test(ref)) return;
    const src = localAsset('/api/v1/icon?ref=' + encodeURIComponent(ref));
    function show() {
      if (group.__iconRef !== ref || group.__iconShown) return;
      group.__iconShown = true;
      fallback.remove();
      node(group, 'image', {x:x-size/2, y:y-size/2, width:size, height:size, href:src, 'data-icon':ref});
    }
    let state = sprites.get(ref);
    if (state && state.loaded) { show(); return; }
    if (!state) { state = {waiters:new Map(), attempts:0}; sprites.set(ref, state); }
    state.waiters.set(group, show);
    if (state.busy) return;
    state.busy = true;
    function load() {
      const image = new Image();
      image.onload = () => {
        state.loaded = true;
        state.waiters.forEach((draw, el) => { if (el.isConnected) draw(); });
        state.waiters.clear();
      };
      image.onerror = () => setTimeout(() => {
        state.waiters.forEach((_, el) => { if (!el.isConnected) state.waiters.delete(el); });
        if (state.waiters.size) load(); else sprites.delete(ref);
      }, Math.min(30000, 1000 * 2 ** Math.min(state.attempts++, 5)));
      image.src = src;
    }
    load();
  }

  function rate(g, x, y, width, field, font, total, label) {
    const group = node(g, 'g', {class:'field', 'data-field':field.key});
    const suffix = (field.unit || '').trim();
    const v = String(field.text == null ? '--' : field.text).trim();
    node(group, 'title', {}, `${label}  ${v} ${suffix}`.trim());
    if (label) text(group, x,y,label,10.5,'label','start',width,'caption');
    const right = x + width, unitW = suffix ? (suffix === '/min' ? 18 : 24) : 0;
    const line = y + (label ? (font > 19 ? 20 : 19) : 0);
    const left = total && !suffix;
    const tone = colors[field.tone] ? field.tone : 'mut';
    if (suffix) text(group,right,line+1.5,suffix,10.8,'unit','end',unitW);
    const number = text(group, left ? x : right - (suffix ? unitW + 2 : 0),line,v,font,tone,
      left ? 'start' : 'end',width-unitW-2);
    if (field.key === 'prodRef' || field.key === 'consRef') {
      const parts = v.split(' / ');
      if (parts.length === 2) {
        number.textContent = parts[0];
        node(number,'tspan',{fill:colors.ref},' / ' + parts[1]);
      }
    }
  }

  // One path per series, not one DOM subtree per sample. Positive and negative
  // bars share a fixed zero line and the same peak; include every time bucket.
  function history(g,x,y,w,h,hist,state,t) {
    const p = list(hist && hist.product), c = list(hist && hist.consume);
    const incoming = list(hist && hist.import), outgoing = list(hist && hist.export);
    const count = Math.max(p.length, c.length);
    const plot = node(g,'g',{class:'history', 'data-count':count, transform:`translate(${x} ${y})`});
    if (!count || p.length !== c.length) {
      const message = state === 'disabled' ? 'plotDisabled' : state === 'pending' ? 'plotPending' : 'plotMissing';
      text(plot,w/2,h/2,t(message),10,'label','middle',w-4,'caption');
      return;
    }
    const dy = h/2, dx = w/count, gap = Math.min(dx*.32, dx>6?2:1);
    // Older snapshots used a peak of 1 to avoid dividing by zero. Inspect
    // the samples, not that sentinel, to distinguish idle factories from missing data.
    let peak = 0;
    for (let i=0; i<count; ++i) peak = Math.max(peak,n(p[i])+n(incoming[i]),n(c[i])+n(outgoing[i]));
    if (peak > 0) peak = Math.max(peak, n(hist.peak));
    plot.dataset.peak = peak;
    function bars(series,base,dir,color,cls) {
      let path = '';
      for (let i=0; i<count; i++) {
        const value = n(series[i]);
        if (value <= 0) continue;
        const r = dir * (dy - .35) / peak;
        const y0 = short(dy + n(base[i])*r), y1 = short(dy + (n(base[i])+value)*r);
        path += `M${short(dx*i+gap/2)} ${y0}V${y1}h${short(dx-gap)}V${y0}Z`;
      }
      if (path) node(plot,'path',{d:path,fill:color,class:cls});
    }
    if (peak > 0) {
      bars(p,[],-1,'#60f6ff','product'); bars(c,[],1,'#ffd39f','consume');
      if (incoming.length) bars(incoming,p,-1,'#63b9f7','inbound');
      if (outgoing.length) bars(outgoing,c,1,'#ed967d','outbound');
    }
    node(plot,'path',{class:'axis',d:`M0 ${dy}H${w}`,stroke:'#daebfc9c','stroke-width':.8,'vector-effect':'non-scaling-stroke'});
  }

  // Older captures predate field keys. Reconstruct the visible set from its
  // preset rather than trusting the old fitCols or the old chartPos hint.
  function productionFields(card, fmt) {
    const d=card.data, k=+card.presetIndex, total=d.isTotal || d.timeLevel===5;
    if (list(d.fields).length && d.fields.every(f=>f.key)) return d.fields;
    const unit=total ? '' : k===0 ? '/min' : '/ min';
    function field(key,value,str,tone,suffix,extra) {
      const pending=extra && d.refState==='pending';
      return { key, text:pending ? '--' : str || fmt(value), unit:pending?'':suffix,
        tone:pending || (!value && !(key==='refRate' && k===4)) ? 'zero':tone };
    }
    const a=field(total?'prodTotal':'prodRate',d.production,d.prodText,'prod',unit);
    const b=field(total?'consTotal':'consRate',d.consumption,d.consText,'cons',unit);
    const rp=field('refRate',d.refProduction,d.refProdText,'prod','/ min',true);
    const rc=field('refRate',d.refConsumption,d.refConsText,'cons','/ min',true);
    const stock=field('storageCount',d.storage,d.storageText,'mut','',true);
    if (k===0 || k===1) {
      switch (+card.layout) {
        case 1:return [a]; case 2:return [b]; case 3:return [a,stock]; case 4:return [b,stock];
        case 5:return [a,rp]; case 6:return k===0?[a,{...rp,tone:'ref',unit:'/min'}]:[b,rc];
        case 7:return [b,rc];
        default:return [a,b];
      }
    }
    if (k===3) return [a,b];
    const fields=[a,b,rp,rc];
    if (k===2 || k===5) fields.push(
      field(total?'importTotal':'importRate',d.importRate,d.importText,'prod',unit),
      field(total?'exportTotal':'exportRate',d.exportRate,d.exportText,'cons',unit));
    if (k===5) fields.push(field('importStore',d.importStorage,d.importStoreText,'prod','',true),
      field('exportStore',d.exportStorage,d.exportStoreText,'cons','',true),stock,
      field('trashCount',d.trash,d.trashText,'warn','',true));
    return fields;
  }

  function production(svg, card, w, h, t, fmt) {
    const d=card.data, k=+card.presetIndex, f=productionFields(card,fmt), total=d.isTotal || d.timeLevel===5;
    const hold=d.refState && d.refState!=='ready' && f.some(v=>['refRate','prodRef','consRef','storageCount'].includes(v.key));
    // Keep this node in the tree even when empty. The hold badge used to be
    // added only for pending/stale snapshots; when it disappeared the following
    // <g> nodes shifted by one and a field group could reuse the history group
    // (inheriting its transform and painting over the chart).
    text(svg,w-5,9.5,hold ? t(d.refState==='pending'?'computing':'refStale') : '',9,'unit','end',w*.34,'caption');
    if (k===0) {
      icon(svg,card.icon,w/2,h*(f.length===1 ? .47 : .405),34,0,d.itemName);
      f.forEach((v,i)=>{
        const y=f.length===1?h-22:h-38+18.5*i;
        const part=node(svg,'g',{class:'field','data-field':v.key});
        node(part,'title',{},t(v.key));
        const value=text(part,w/2,y,v.text,f.length===1?21:17.5,colors[v.tone]||colors.mut,'middle',w-29);
        if (v.unit) node(value,'tspan',{'font-size':9.5,fill:colors.unit,dx:1.2},v.unit.trim());
      });
      return;
    }
    if (k===2) {
      // 3x2: 64x64 item plate + 239x72 history in the top band, six fields below.
      rect(svg,19,37,64,64,'#00000067');
      icon(svg,card.icon,51,69,40,0,d.itemName);
      history(svg,101,33,239,72,d.history,d.historyState,t);
      rect(svg,8,120,332,102,'#00000066');
      const colX=[16,127,238], valX=[82,193,304], unitX=[86,197,308], rowY=[132,183];
      for (let i=0;i<Math.min(6,f.length);i++) {
        const field=f[i], c=Math.floor(i/2), r=i%2;
        text(svg,colX[c],rowY[r]+10,t(field.key),10,'label','start',100,'caption');
        text(svg,valX[c],rowY[r]+26,field.text==null?'--':String(field.text),18,colors[field.tone]||colors.mut,'end',58);
        if (field.unit) text(svg,unitX[c],rowY[r]+27,String(field.unit).trim(),12,'label','start',34,'caption');
      }
      return;
    }
    // Logical rectangles measured in the 116-unit full slot. Column 0 holds
    // the actual pair; reference, trade and stock have their own fixed slots.
    const glyph = k===5 ? [43,72,70,0] : k===3 ? [36,h*.55,34,55] : [40,h*.565,37,62];
    icon(svg,card.icon,...glyph,d.itemName);
    let slots, top=33, step=42, size=18;
    if (k===1) {
      slots=[[81,w-92]]; step=38;
      size = f.some(v=>v.key==='refRate' || v.key==='prodRef' || v.key==='consRef') ? 18 :
        Math.max(n(d.production),n(d.consumption)) >= (total?1e7:1e5) ? 21 : 25;
    } else if (k===3) {
      slots=[[71,92]];
      history(svg,205,32,w-225,h-48,d.history,d.historyState,t);
    } else if (k===4) {
      slots=[[86,81],[180,82]];
      history(svg,276,32,w-285,h-48,d.history,d.historyState,t);
    } else if (k===5) {
      top=34; step=50; slots=[[89,86],[198,84],[307,83],[416,75],[501,w-511]];
      history(svg,31,126,w-41,h-140,d.history,d.historyState,t);
    } else {
      const col=(w-86)/3;
      slots=[0,1,2].map(index=>[81+index*col,col-9]);
    }
    f.forEach((field,i)=>{
      const slot=slots[Math.floor(i/2)];
      if (!slot) return;
      rate(svg,slot[0],f.length===1?h*.49:top+(i%2)*step,slot[1],field,size,
        total && k!==1 && /Total$/.test(field.key),t(field.key));
    });
  }

  function watt(d,key,energy,fmt) {
    const value=d[key+'Text'] || (d[key]!=null ? fmt(d[key]) : '');
    if (!value) return '--';
    const s=String(value).trim();
    return s + (/[kMGTPE]$/.test(s) ? '' : ' ') + (energy?'J':'W');
  }
  function sector(svg, rows, total, y, generator, t, fmt) {
    const plate=node(svg,'g',{class:generator?'generators':'consumers',transform:`translate(0 ${y})`});
    const palette=generator?['#32c9ff','#8ff4ca','#fff59b','#ac9aff']:['#ef665b','#ee9182','#ffbd4a','#ffe88b','#fa9387','#fc776c'];
    rect(plate,5,0,338,109,'#061c333f'); rect(plate,83,1,1,107,'#07182c6b');
    disk(plate,42,54,30,'#0e2c48'); arc(plate,42,54,29,0,1,'#487190',3);
    text(plate,42,54,total||'--',12.5,'mut','middle',52);
    if (!list(rows).length) {
      text(plate,211,54,t(rows?'noData':'detailPending'),11,'label','middle',218,'caption');
      return;
    }
    let start=0;
    rows.forEach((r,i)=>{
      const ratio=Math.min(1-start,n(r.share));
      arc(plate,42,54,29,start,ratio,palette[i%palette.length],3.6); start+=ratio;
      if (i>=5) return;
      const mid=12.5+i*19.5;
      const row=node(plate,'g',{class:'detail-row'});
      node(row,'title',{},`${r.name} × ${r.count} · ${r.text}`);
      icon(row,'item:'+r.itemId,96,mid-2,15,0,r.name);
      text(row,100,mid+5,r.countText || (r.count<10000 ? String(r.count) : fmt(r.count)),8,'mut','middle',25);
      text(row,118,mid,r.name,10.6,'mut','start',101,'heading');
      text(row,288,mid,r.text,12.5,'mut','end',64);
      text(row,336,mid,(n(r.share)*100).toFixed(1)+' %',12,'mut','end',49);
    });
  }
  // Simple power ring: full dark track + one bright arc. Three states match
  // UIChartAstroPower: 1 = supply covers demand, 2 = short (>=10% covered), 3 = severe (<10%).
  function powerRing(svg,cx,cy,r,d) {
    const supply=n(d.generation)+n(d.discharging), demand=n(d.consumption)+n(d.charging);
    disk(svg,cx,cy,r,'#91b4d1');
    node(svg,'circle',{cx,cy,r:r-0.7,fill:'none',stroke:'#d7e7f266','stroke-width':1.8});
    let fill=0, tone='#dbeaf5';
    if (supply>0 && demand>0) {
      const cover=Math.min(1,supply/demand), load=Math.min(1,demand/supply);
      if (cover<1) { fill=cover; tone=cover>=0.1?'#ffb98d':'#ff806b'; }
      else if (load<=1) { fill=load; tone='#a8f4ff'; }
    } else if (supply===0 && demand>0) { tone='#ff806b'; }
    if (fill>0) arc(svg,cx,cy,r-0.7,0,fill,tone,1.8);
  }
  function power(svg,card,w,h,t,fmt) {
    const d=card.data || {}, preset=Number(card.presetIndex), prm=card.displayParams || [];
    if (d.valid===false) { text(svg,w/2,h/2,t('unavailable'),13,'label','middle',w-12,'caption'); return; }
    // displayTypeParams[1] is the layout switch (0 both, 1 generation only, 2 consumption only)
    const layout=+(prm[1]||0);
    const light='M43 51H53L47 63H54L39 86L43 70H35Z';
    if (preset===0) {
      powerRing(svg,58,57.2,28.2,d);
      node(svg,'path',{fill:'#f4fbff',transform:'translate(13.5 -11)',d:light});
      if (layout===1 || layout===2) {
        const gen=layout===1;
        text(svg,58,99.4,watt(d,gen?'generation':'consumption',false,fmt),20.5,gen?'prod':'cons','middle',w-10);
      } else {
        text(svg,52,99.4,watt(d,'generation',false,fmt),19.5,'prod','end',40);
        text(svg,57.5,99.4,'|',16,'unit','middle');
        text(svg,62.5,99.4,watt(d,'consumption',false,fmt),19.5,'cons','start',40);
      }
      return;
    }
    if (preset===1) {
      powerRing(svg,41,65,28.4,d);
      node(svg,'path',{fill:'#f4fbff',transform:'translate(-3.5 -3.5)',d:light});
      if (layout===1 || layout===2) {
        const gen=layout===1;
        text(svg,92,39,gen?t('generation'):t('consumption'),10.6,'label','start',110,'caption');
        text(svg,220.4,53.4,watt(d,gen?'generation':'consumption',false,fmt),19.5,gen?'prod':'cons','end',120);
      } else {
        text(svg,92,39,t('generation'),10.6,'label','start',120,'caption');
        text(svg,220.4,53.4,watt(d,'generation',false,fmt),19.5,'prod','end',120);
        text(svg,92,72.8,t('consumption'),10.6,'label','start',120,'caption');
        text(svg,220.4,87.2,watt(d,'consumption',false,fmt),19.5,'cons','end',120);
      }
      return;
    }
    // preset 2 (24x8) and 3 (24x24): five-row summary + right totals (+ sector breakdown for 3)
    powerRing(svg,41,65,29.5,d);
    node(svg,'path',{fill:'#f4fbff',transform:'translate(-3.5 -3.5)',d:light});
    const rowY=[30,47.7,64.3,81.4,98.1];
    ['generation','discharging','consumption','charging','shieldPower'].forEach((k,i)=>{
      const y=rowY[i];
      rect(svg,84,y-1,13,1.7,['#6afaff','#a5b2ff','#ffcc94','#f2b2fa','#aaf8b9'][i]);
      text(svg,101.2,y,t(k),10.4,'mut','start',65,'caption');
      text(svg,224.6,y,watt(d,k,false,fmt),12.3,'mut','end',55);
    });
    ['accumulated','energyConsumption'].forEach((k,i)=>{
      if (i && n(d.timeLevel)<0) { text(svg,337.9,96,'#'+d.networkId,16,'mut','end',90); return; }
      text(svg,240.7,31.8+43.6*i,t(k),10.5,'label','start',95,'caption');
      text(svg,337.9,52.5+43.5*i,watt(d,k,true,fmt),20.5,'prod','end',98);
    });
    if (h>=346) {
      const gt=d.generatorTotalText || watt(d,'generation',false,fmt);
      const ct=d.consumerTotalText || watt(d,'consumption',false,fmt);
      sector(svg,d.generators,gt,118,true,t,fmt);
      sector(svg,d.consumers,ct,230,false,t,fmt);
    }
  }
  function tech(svg,card,w,h,t,fmt,clock) {
    const d=card.data || {}, preset=Number(card.presetIndex), prm=card.displayParams || [];
    const layout=+(prm.length?prm[0]:(card.layout||0));
    if (!d.techId) { text(svg,w/2,h/2,t('noResearch'),12,'label','middle',w-12,'caption');return; }
    if (preset===0) {
      arc(svg,57,57.4,26.7,0,n(d.progress),'#d9fbff',1.8);
      icon(svg,card.icon,57,57.4,40,0,d.techName);
      if (d.speed===0) text(svg,57,98.5,t('researchStopped'),12,'label','middle',100,'caption');
      else if (layout===1) {
        // preset 0 has only two layouts: 0 = remaining time, 1 = upload speed.
        const v=text(svg,57,98.5,d.speedText||fmt(d.speed),16,'prod','middle',74);
        node(v,'tspan',{'font-size':10.5,fill:colors.unit,dx:1.2},' Hash/s');
      } else text(svg,57,98.5,d.remainText||clock(d.remainSeconds),18,'prod','middle',100);
      return;
    }
    arc(svg,39,65.2,30.5,0,n(d.progress),'#d9fbff',1.8);
    icon(svg,card.icon,39,65.2,40,0,d.techName);
    if (d.speed===0) { text(svg,39,65.2,t('researchStopped'),12,'label','middle',110,'caption'); return; }
    // preset 1/2: 0 = both, 1 = remaining time only, 2 = upload speed only.
    const lx=preset===1?80:86, r1=preset===1?218:204.3, r2=preset===1?176:155.3, ux=preset===1?222:202.6;
    const y1=39.0, y2=preset===1?71.2:71.1, vx1=preset===1?55.5:56.3, vx2=preset===1?87.2:87.6, uy=preset===1?88.9:89.2;
    if (layout===0) {
      text(svg,lx,y1,t('remain'),10.6,'label','start',100,'caption');
      text(svg,r1,vx1,d.remainText||clock(d.remainSeconds),19,'prod','end',104);
      text(svg,lx,y2,t('uploadRate'),10.6,'label','start',100,'caption');
      text(svg,r2,vx2,d.speedText||fmt(d.speed),19,'prod','end',64);
      text(svg,ux,uy,'Hash/s',12.5,'unit','end',40);
    } else if (layout===1) {
      text(svg,lx,y1,t('remain'),10.6,'label','start',100,'caption');
      text(svg,r1,vx1,d.remainText||clock(d.remainSeconds),19,'prod','end',104);
    } else {
      text(svg,lx,y2,t('uploadRate'),10.6,'label','start',100,'caption');
      text(svg,r2,vx2,d.speedText||fmt(d.speed),19,'prod','end',64);
      text(svg,ux,uy,'Hash/s',12.5,'unit','end',40);
    }
    if (preset!==2) return;
    const a=list(d.researchHistory), peak=a.reduce((m,v)=>Math.max(m,n(v)),0);
    if (!a.length) { text(svg,278.7,66,t('plotMissing'),10,'label','middle',116,'caption');return; }
    const x0=218.7, x1=338.7, base=97.2, top=34.0, dx=(x1-x0)/a.length;
    let path='M'+x0+' '+base;
    a.forEach((v,i)=>{path+=`V${short(base-(base-top)*n(v)/(peak||1))}H${short(x0+dx*(i+1))}`;});
    node(svg,'path',{class:'research-history',d:path+'V'+base+'Z',fill:'#67fbff','data-count':a.length});
  }

  // ------------------------------------------------------------ storage ---
  // The five row glyphs are fixed prefab sprites (not item/tech icons); draw small
  // approximations instead of pretending an item icon belongs there.
  function storageGlyph(svg, index, cx, cy) {
    const g=node(svg,'g',{class:'storage-glyph','data-glyph':index});
    const x=cx-6, y=cy-6;
    if (index===0) { rect(g,x+1.5,y+2,9,8,'#dbe9f6'); rect(g,x+3,y+4,6,1.6,'#1b3a57'); rect(g,x+3,y+7,6,1.6,'#1b3a57'); }
    else if (index===1) { rect(g,x,y+5,12,2.6,'#dbe9f6'); rect(g,x+3,y+1,6,4,'#dbe9f6'); rect(g,x+1,y+9,2,2.4,'#dbe9f6'); rect(g,x+9,y+9,2,2.4,'#dbe9f6'); }
    else if (index===2) { rect(g,x,y+1.4,12,2,'#dbe9f6'); rect(g,x,y+5,12,2,'#dbe9f6'); rect(g,x,y+8.6,12,2,'#dbe9f6'); }
    else if (index===3) { rect(g,x+3.6,y+0.6,4.8,4.4,'#dbe9f6'); rect(g,x+1.6,y+5.8,8.8,5.6,'#dbe9f6'); rect(g,x+4.4,y+2.2,1.2,1.2,'#1b3a57'); rect(g,x+6.6,y+2.2,1.2,1.2,'#1b3a57'); }
    else { rect(g,x+1,y+4.4,10,7,'#dbe9f6'); rect(g,x+2.2,y+0.4,1.8,4.6,'#dbe9f6'); rect(g,x+6,y+1.4,1.8,3.6,'#dbe9f6'); rect(g,x+3,y+6.8,1.6,1.6,'#1b3a57'); rect(g,x+6.8,y+6.8,1.6,1.6,'#1b3a57'); }
  }
  function storage(svg, card, w, h, t, fmt) {
    const d=card.data||{}, preset=Number(card.presetIndex), prm=card.displayParams||[];
    const layout=prm.length ? +(prm[0]||0) : +(card.layout||0);
    if (preset===0) {
      // 1x1 storage card: item disc + total (KMG in the 1x1 preset).
      disk(svg,58,52,27,'#0e2c48');
      icon(svg,card.icon,58,52,38,0,d.itemName);
      text(svg,58,98,d.totalText||fmt(d.totalCount),15,'mut','middle',w-10,'heading');
      return;
    }
    disk(svg,39.1,65.2,30,'#0e2c48');
    icon(svg,card.icon,39,65.2,44,0,d.itemName);
    if (layout===0) {
      // 仓储总量: one grouped total instead of the five detail rows.
      text(svg,224,62,d.totalText||fmt(d.totalCount),23,'prod','end',150);
      return;
    }
    // Row order is NOT the source field order: row 4 is 伊卡洛斯 (player, index 4),
    // row 5 is 其他设施 (other, index 3). UIChartAstroStorage.cs:219-223 / 125.
    const rows=[
      ['whStorage', d.storage],
      ['whLogistics', d.logistics],
      ['whPath', d.path],
      ['whPlayer', d.player],
      ['whOther', d.other]
    ];
    rows.forEach((row,i)=>{
      const y=33+i*16;
      storageGlyph(svg,i,87.5,y);
      text(svg,105,y,t(row[0]),12.5,'mut','start',50);
      text(svg,223,y,Math.round(n(row[1])).toLocaleString('en-US'),12.5,'mut','end',62);
    });
  }

  // ----------------------------------------------------------- resource ---
  function resWidth(count, maxCount) {
    count=n(count); maxCount=n(maxCount);
    if (count<=0 || maxCount<=0) return 0;
    if (maxCount<100) maxCount=100;
    return Math.round(1 + 153*Math.pow(count/maxCount, 0.666));
  }
  function resWidthValue(value, maxValue) {
    value=n(value); maxValue=n(maxValue);
    if (value<1e-6 || maxValue<1e-6) return 0;
    if (maxValue<180000) maxValue=180000;
    const shrink=7*Math.ceil(Math.log10(Math.max(100000,maxValue)+0.5));
    return Math.round(1 + Math.max(0, 153-shrink)*Math.pow(value/maxValue, 0.666));
  }
  function resFallbackSpeed(fmt, v, unit) {
    v=n(v);
    if (v>=10000) return fmt(v)+unit;
    if (v>=1000) return Math.round(v)+unit;
    if (v>=100) return v.toFixed(1)+unit;
    return v.toFixed(2)+unit;
  }
  function resFallbackText(row, mode, detailed, fmt) {
    const v=n(row.value);
    switch (row.type) {
      case 'InfiniteResource': return '无限';
      case 'Vein': return detailed && v>=1e12 ? fmt(v) : Math.round(v).toLocaleString('en-US');
      case 'Oil': return resFallbackSpeed(fmt,v,'/s');
      case 'Gas': return resFallbackSpeed(fmt,v,mode===1?'/min':'/s');
      case 'Ocean': return mode===1 ? resFallbackSpeed(fmt,v,'/min') : '海洋';
      default: return '';
    }
  }
  function resource(svg, card, w, h, t, fmt, overhaul) {
    const d=card.data||{}, preset=Number(card.presetIndex), mode=+(d.mode||0), rows=list(d.rows);
    const galaxy = (d.scope ? d.scope==='galaxy' : n(d.astroFilter)<=0);
    const hideOcean = galaxy && mode!==1;
    if (!d.observed && mode!==1) {
      text(svg,w/2,h*0.42,t('resourceExplore')+(d.requiredObservedLV||0),12,'label','middle',w-16,'caption');
      return;
    }
    if (d.loading) text(svg,w-8,21,t('resourceLoading',{n:d.unscannedStarCount||0}),9,'label','end',w*.5,'caption');
    const iconRef=r=>r.icon || ((r.type==='InfiniteResource'||r.type==='Vein'||r.type==='Oil')?'vein:':'item:')+r.protoId;
    const textOf=(r,detailed)=>r.text!=null?String(r.text):resFallbackText(r,mode,detailed,fmt);
    const visible=rows.filter(r=>!(hideOcean && r.type==='Ocean'));
    if (preset===0) {
      const lim=Math.floor((h-22)/20);
      for (let i=0;i<visible.length && i<lim;i++) {
        const r=visible[i], y=31.5+20*i;
        icon(svg,iconRef(r),16,y,16,0,r.name);
        text(svg,108,y,textOf(r,true),12.5,'mut','end',84);
      }
      return;
    }
    if (preset===1) {
      const maxCount=Math.max(1,+d.maxCount||0), maxValue=Math.max(1,+d.maxValue||0);
      const oil=rows.filter(r=>r.type==='Oil'), gas=rows.filter(r=>r.type==='Gas');
      const ocean=hideOcean?[]:rows.filter(r=>r.type==='Ocean');
      const groups=[]; if (oil.length) groups.push(oil); if (gas.length) groups.push(gas); if (ocean.length) groups.push(ocean);
      const nGroups=groups.length;
      const mainLimit=h-26*nGroups-12;
      let k=0;
      for (let i=0;i<rows.length;i++) {
        const r=rows[i];
        if (r.type!=='InfiniteResource' && r.type!=='Vein') break;
        const y=32+26*k;
        if (y>mainLimit) break;
        icon(svg,iconRef(r),14,y,16,0,r.name);
        const col=resBars[r.protoId]||'#9fb6c9';
        if (r.type==='InfiniteResource') {
          const bw=resWidth(r.count,maxCount);
          if (bw>0) rect(svg,24.5,y-2,bw,4,col);
          text(svg,24.5+bw+6,y,String(r.count),11,'mut','start',62);
        } else {
          // Vein (finite ore): amount bar above the count bar; not present in the
          // captured save -- geometry follows the source's two-bar entry.
          const av=resWidthValue(r.value,maxValue);
          if (av>0) rect(svg,24.5,y-5,av,4,col);
          text(svg,24.5+av+6,y-5,Math.round(n(r.value)).toLocaleString('en-US'),9.5,'mut','start',62);
          const bw=resWidth(r.count,maxCount);
          if (bw>0) rect(svg,24.5,y+1.5,bw,3,'#cbd9e8');
          text(svg,24.5+bw+6,y+4,String(r.count),9.5,'mut','start',62);
        }
        k++;
      }
      // Bottom misc groups (oil / gas / ocean rates), anchored to the card bottom.
      groups.forEach((g,j)=>{
        const y=h-13-26*(nGroups-1-j);
        g.forEach((r,i)=>{
          const x=6.5+76*i;
          icon(svg,iconRef(r),x+8,y,16,0,r.name);
          text(svg,x+22,y,textOf(r,false),11.5,'mut','start',54);
        });
      });
      return;
    }
    if (preset===2) {
      const detail=d.detail||null;
      const kind=detail?detail.kind:'bars';
      // Right-hand icon + desc column is shared by the dots and bars views.
      let shown=0;
      for (let i=0;i<visible.length && shown<21;i++) {
        const y=33+20*shown;
        if (y>h-35) break;
        const r=visible[i];
        icon(svg,iconRef(r),232,y,16,0,r.name);
        text(svg,332,y,textOf(r,false),12.5,'mut','end',86);
        shown++;
      }
      if (kind==='dots' && detail) {
        const rowsMax=Math.floor((h-35)/6);
        const groups=list(detail.groups);
        const rn=Math.min(n(detail.cursor)||groups.length, rowsMax, groups.length);
        for (let g=0;g<rn;g++) {
          const gr=groups[g]; if (!gr) continue;
          const color=resDots[gr.protoId]||resBars[gr.protoId]||'#9fb6c9';
          const am=list(gr.amounts);
          for (let k=0;k<am.length && k<30;k++) rect(svg,21.1+6*k,21.6+6*g,5,5,color);
        }
        return;
      }
      // bars: solid types (< Oil); DashboardOverhaul also appends Oil/Gas rate bars.
      const maxCount=+d.maxCount||0;
      for (let i=0;i<rows.length;i++) {
        const r=rows[i];
        let color=null;
        if (r.type==='InfiniteResource'||r.type==='Vein') color=resBars[r.protoId]||'#9fb6c9';
        else if (overhaul && (r.type==='Oil'||r.type==='Gas')) {
          const slot=overhaulBars[r.protoId]||(r.type==='Oil'?4:8);
          color=resBars[slot]||'#9fb6c9';
        } else continue;
        const y=33+20*i;
        if (y>h-35) break;
        const bw=resWidth(r.count,maxCount);
        if (bw>0) rect(svg,20.3,y-2,bw,4,color);
        text(svg,20.3+bw+4,y,String(r.count),11,'mut','start',52);
      }
      return;
    }
  }

  // -------------------------------------------------------------- dyson ---
  function dysonGlyph(svg, kind, cx, cy, r) {
    const g=node(svg,'g',{class:'dyson-glyph','data-kind':kind,fill:'#ffb45e'});
    if (kind===1) {
      node(g,'ellipse',{cx,cy,rx:r,ry:r*.34,fill:'none',stroke:'#ffb45e','stroke-width':1.4,transform:`rotate(24 ${cx} ${cy})`});
      node(g,'ellipse',{cx,cy,rx:r,ry:r*.34,fill:'none',stroke:'#ffd08a','stroke-width':1.4,transform:`rotate(-42 ${cx} ${cy})`});
      disk(g,cx,cy,r*.2,'#ffdba6');
      disk(g,cx+r*.82,cy-r*.22,r*.12,'#fff2cf');
    } else if (kind===2) {
      for (let row=0;row<3;row++) for (let col=0;col<3;col++) {
        if (row===1 && col===1) continue;
        disk(g,cx+(col-1)*r*.55+(row%2)*r*.12,cy+(row-1)*r*.48,r*.16,row===2?'#ffd08a':'#ffb45e');
      }
      disk(g,cx,cy,r*.18,'#fff2cf');
    } else {
      for (let i=0;i<11;i++) {
        const a=i*.48, rr=r*(.62+.34*(i/11));
        disk(g,cx+Math.cos(a)*rr,cy+Math.sin(a)*rr,Math.max(1,r*.07),i%3===0?'#ffe0ad':'#ffb45e');
      }
      disk(g,cx,cy,r*.28,'#ffd9a2');
      disk(g,cx,cy,r*.15,'#fff6e2');
    }
  }
  function dysonMark(svg, cx, cy, half) {
    const s=half/12;
    const g=node(svg,'g',{class:'dyson-mark',transform:`translate(${short(cx-12*s)} ${short(cy-12*s)}) scale(${short(s)})`});
    node(g,'circle',{cx:12,cy:12,r:5.4,fill:'#f4fbff'});
    node(g,'ellipse',{cx:12,cy:12,rx:11,ry:4.1,fill:'none',stroke:'#f4fbff','stroke-width':1.5,transform:'rotate(-28 12 12)'});
    node(g,'ellipse',{cx:12,cy:12,rx:10,ry:3.3,fill:'none',stroke:'#f4fbff','stroke-width':1.1,opacity:.72,transform:'rotate(38 12 12)'});
  }
  function arcPath(cx,cy,r,from,portion) {
    if (!(portion>0)) return '';
    portion=Math.min(1,portion);
    if (portion>=0.9999) {
      return `M${short(cx)} ${short(cy-r)}A${r} ${r} 0 1 1 ${short(cx)} ${short(cy+r)}A${r} ${r} 0 1 1 ${short(cx)} ${short(cy-r)}Z`;
    }
    const a0=from*2*Math.PI-Math.PI/2, a1=(from+portion)*2*Math.PI-Math.PI/2;
    return `M${short(cx+r*Math.cos(a0))} ${short(cy+r*Math.sin(a0))}A${r} ${r} 0 ${portion>0.5?1:0} 1 ${short(cx+r*Math.cos(a1))} ${short(cy+r*Math.sin(a1))}`;
  }
  function dysonSingle(d, p0, p1) {
    const total=Number(d.timeLevel)===5;
    const suf=total?'':' / min';
    if (p0===0) {
      if (p1===1) return [d.sailProdText, suf, 'prod'];
      if (p1===2) return [d.sailConsText, suf, 'cons'];
      if (p1===3) return [d.swarmPowerText, '', 'prod'];
      return [d.sailProdText, suf, 'prod'];
    }
    if (p0===1) return p1===1 ? [d.structurePowerText,'','prod'] : [d.structureProdText,suf,'prod'];
    if (p0===2) return p1===1 ? [d.cellPowerText,'','prod'] : [d.cellProdText,suf,'prod'];
    return ['--','','mut'];
  }
  function dysonVal(svg, x, y, val, suf, tone, size, anchor, limit) {
    const t=text(svg,x,y,String(val==null?'--':val),size,tone,anchor||'end',limit);
    if (suf) node(t,'tspan',{'font-size':Math.max(7.5,Math.round(size*.56)),fill:colors.unit},suf);
    return t;
  }
  function dysonBars(svg, x, y, w, h, prod, cons, peak, t) {
    const g=node(svg,'g',{class:'dyson-history',transform:`translate(${x} ${y})`});
    const p=list(prod), c=list(cons), count=60, dx=w/count, barW=Math.max(1,dx-1), mid=h/2;
    let pPath='', cPath='';
    if (peak>0 && p.length) {
      for (let i=0;i<count;i++) {
        const pv=n(p[i]); if (pv>0) { const hh=(h/2-1)*pv/peak; pPath+=`M${short(dx*i)} ${short(mid)}V${short(mid-hh)}h${short(barW)}V${short(mid)}Z`; }
        const cv=n(c[i]); if (cv>0) { const hh=(h/2-1)*cv/peak; cPath+=`M${short(dx*i)} ${short(mid)}V${short(mid+hh)}h${short(barW)}V${short(mid)}Z`; }
      }
    }
    node(g,'path',{d:pPath,fill:'#60f6ff',class:'product'});
    node(g,'path',{d:cPath,fill:'#ffd39f',class:'consume'});
    node(g,'path',{class:'axis',d:`M0 ${mid}H${w}`,stroke:'#daebfc9c','stroke-width':.8,'vector-effect':'non-scaling-stroke'});
    if (!p.length) text(g,w/2,mid,t('plotMissing'),10,'label','middle',w-8,'caption');
  }
  function dyson(svg, card, w, h, t, fmt) {
    const d=card.data||{}, preset=Number(card.presetIndex), prm=card.displayParams||[];
    const p0=+(prm[0]||0), p1=+(prm[1]||0);
    if (d.valid===false) { text(svg,w/2,h/2,t('unavailable'),13,'label','middle',w-12,'caption'); return; }
    const total=Number(d.timeLevel)===5;
    if (preset===0) {
      disk(svg,58,51,29.5,'#0a263f98');
      dysonGlyph(svg,p0,58,51,19);
      if (p0===0 && p1===0) {
        const u=total?'':'/min';
        dysonVal(svg,30,93.5,d.sailProdText,u,'prod',11,'middle',42);
        dysonVal(svg,86,93.5,d.sailConsText,u,'cons',11,'middle',42);
        rect(svg,57.5,82,0.8,19,'#4b6d87');
      } else {
        const sel=dysonSingle(d,p0,p1);
        dysonVal(svg,58,58,sel[0],sel[1],sel[2],18,'middle',98);
      }
      return;
    }
    if (preset===1) {
      disk(svg,40,56,29.5,'#0a263f98');
      dysonGlyph(svg,p0,40,56,20);
      const suf=total?'':' /min';
      if (p0===0 && p1===0) {
        text(svg,70,42,total?t('prodTotal'):t('prodRate'),10.5,'label','start',110,'caption');
        dysonVal(svg,223,42,d.sailProdText,suf,'prod',20.5,'end',112);
        text(svg,70,77,total?t('consTotal'):t('consRate'),10.5,'label','start',110,'caption');
        dysonVal(svg,223,77,d.sailConsText,suf,'cons',20.5,'end',112);
      } else {
        const sel=dysonSingle(d,p0,p1);
        dysonVal(svg,223,58,sel[0],sel[1],sel[2],20,'end',140);
      }
      return;
    }
    if (preset===2) {
      dysonMark(svg,42,68,26);
      // Top summary: three counts + generation | requested power.
      text(svg,88,30,t('sail'),10.5,'label','start',70,'caption');
      text(svg,135,56,d.sailCountText||fmt(d.sailCount),19,'mut','end',50);
      text(svg,182,30,t('structurePoints'),10.5,'label','start',80,'caption');
      text(svg,240,56,d.constructedSpText||fmt(d.constructedSp),19,'mut','end',58);
      text(svg,276,30,t('cellPoints'),10.5,'label','start',80,'caption');
      text(svg,338,56,d.constructedCpText||fmt(d.constructedCp),19,'mut','end',62);
      text(svg,458,30,t('generation')+' | '+t('powerRequire'),10.5,'label','end',120,'caption');
      text(svg,458,50,d.totalPowerText||fmt(d.totalPower),19,'prod','end',108);
      rect(svg,370,64,88,.8,'#dbe9f6aa');
      text(svg,458,80,d.energyReqText||fmt(d.energyReq),19,'cons','end',108);
      // Three detail rows: sail (prod+cons), structure (prod), cell (prod).
      const hist=d.dysonHistory||{};
      const histState=d.dysonHistory===null?'pending':'ready';
      const rowDef=[
        {k:'sail', labelY:120, iconY:152, prodY:141, consY:172, lineY:158, hy:128},
        {k:'structure', labelY:196, iconY:212, prodY:228, hy:198},
        {k:'cell', labelY:273, iconY:290, prodY:305, hy:274}
      ];
      rowDef.forEach((r,i)=>{
        const tone=i===0?'prod':'prod';
        disk(svg,43,r.iconY,28,'#0a263f98');
        dysonGlyph(svg,i,43,r.iconY,17);
        text(svg,88,r.labelY,t(i===0?'sail':i===1?'structurePoints':'cellPoints'),10.5,'label','start',120,'caption');
        const prod = i===0 ? d.sailProdText : (i===1 ? d.structureProdText : d.cellProdText);
        dysonVal(svg,192,r.prodY,prod,total?'':' /min',tone,17,'end',74);
        if (i===0) {
          rect(svg,118,r.lineY,86,.8,'#dbe9f6aa');
          dysonVal(svg,192,r.consY,d.sailConsText,total?'':' /min','cons',17,'end',74);
        }
        const hdat=hist[r.k];
        dysonBars(svg,217,r.hy,239,60,hdat&&hdat.product,hdat&&hdat.consume,hdat?n(hdat.peak):0,t);
      });
      if (histState==='pending') text(svg,278.7,66,t('computing'),10,'label','middle',116,'caption');
      return;
    }
    if (preset===3) {
      // ---- Dyson sphere diagram: concentric layer bands from layersBufferData.
      disk(svg,232,187,128,'#0b2c48');
      node(svg,'circle',{cx:232,cy:187,r:126,fill:'none',stroke:'#dbe9f6','stroke-width':1,'stroke-dasharray':'4 4',opacity:.7});
      const g=d.graph||null;
      const layers=g&&list(g.layersBufferData).length>=80?g.layersBufferData:null;
      if (layers) {
        const base=n(g.innermostLayerRadiuIndex)|0, count=Math.min(10, n(g.layerCount)|0);
        // Band centres follow the game's 10 radial slots (k = innermost + layer).
        // Built structure = cyan (the short arc), built cell = golden (the long arc).
        const rIn=32, rOut=124;
        const palette=['#56e2ff','#3ab7f0','#275a77','#ffd27a','#f7a85a','#5a4a35'];
        const wrap=node(svg,'g',{class:'dyson-layers'});
        for (let j=0;j<count;j++) {
          const k=base+j;
          if (k<0 || k>9) continue;
          const off=k*8;
          const rm=short(rIn+(rOut-rIn)*((k+0.5)/10)), sw=4.4;
          const phase=((n(layers[off+7])%1)+1)%1;
          const cum=[0,n(layers[off]),n(layers[off+1]),n(layers[off+2]),n(layers[off+3]),n(layers[off+4]),n(layers[off+5])];
          const lg=node(wrap,'g',{class:'dyson-layer','data-slot':k});
          for (let s=0;s<6;s++) {
            const portion=Math.max(0,Math.min(1,cum[s+1])-Math.min(1,cum[s]));
            node(lg,'path',{d:arcPath(232,187,rm,cum[s]-phase,portion),fill:'none',stroke:palette[s],
              'stroke-width':sw,'stroke-linecap':'butt'});
          }
        }
        // Swarm sail distribution: 150 radial spokes on a ring (subtle when empty).
        const sw=list(g.swarmBufferData||[]);
        if (sw.length) {
          const maxS=Math.max(720, sw.reduce((m,v)=>Math.max(m,n(v)),0));
          let mx=0; for (let i=0;i<sw.length;i++) mx=Math.max(mx,n(sw[i]));
          if (mx>0) {
            const wg=node(svg,'g',{class:'dyson-swarm'});
            for (let i=0;i<150;i++) {
              const v=n(sw[i]); if (v<=0) continue;
              const a=i/150*2*Math.PI, rr=122+28*v/maxS;
              node(wg,'line',{x1:short(232+Math.sin(a)*122),y1:short(187-Math.cos(a)*122),
                x2:short(232+Math.sin(a)*rr),y2:short(187-Math.cos(a)*rr),stroke:'#ffe4ad','stroke-width':1.4,opacity:.8});
            }
          }
        }
        dysonMark(svg,232,187,28);
      } else {
        dysonMark(svg,232,187,28);
        for (let k=7;k<=9;k++) {
          const rm=26+(116-26)*((k+.5)/10);
          node(svg,'circle',{cx:232,cy:187,r:short(rm),fill:'none',stroke:'#ffd27a','stroke-width':3,opacity:.85});
        }
      }
      rect(svg,14,330,w-28,.8,'#ffffff22');
      // ---- 供电率 ring + 最大发电性能 / 恒星光度系数
      const num=n(d.totalPower), req=n(d.energyReq);
      node(svg,'circle',{cx:75,cy:430,r:48,fill:'none',stroke:'#1c4a66','stroke-width':3});
      node(svg,'path',{d:arcPath(75,430,48,0,req>0?Math.min(1,num/req):(n(d.sufficiency)>=100?1:0)),fill:'none',stroke:'#20aafc','stroke-width':3});
      if (req>0 && num>0) node(svg,'path',{d:arcPath(75,430,48,0,Math.min(1,req/num)),fill:'none',stroke:'#ffb45e','stroke-width':3});
      text(svg,75,425,n(d.sufficiency).toFixed(1)+' %',20,'mut','middle',88,'heading');
      text(svg,75,447,t('sufficiencyRate'),10.5,'label','middle',70,'caption');
      text(svg,214,388,t('maxPower'),10.5,'label','middle',120,'caption');
      text(svg,214,414,d.capacityText||fmt(d.capacity),22,'prod','middle',128,'heading');
      text(svg,214,444,t('luminosityCoef'),10.5,'label','middle',120,'caption');
      text(svg,214,468,d.luminosityText!=null?String(d.luminosityText):fmt(d.luminosity),18,'mut','middle',100,'heading');
      // ---- left legend: requested, swarm, shell, dark fog
      const legend=[
        ['powerRequire', d.energyReqText, '#ffd297'],
        ['swarmGen', d.swarmPowerText, '#9fd6ff'],
        ['shellGen', d.shellPowerText, '#5ce4ff'],
        ['dfhCut', d.dfhRequireText, '#ff9b90']
      ];
      legend.forEach((r,i)=>{
        const y=495+23*i;
        rect(svg,24,y-.7,10,1.5,r[2]);
        text(svg,42,y,t(r[0]),10.5,'label','start',120,'caption');
        text(svg,232,y,r[1]==null?'--':String(r[1]),12,'mut','end',84);
      });
      // ---- right column: nine current info rows
      const info=[
        ['generation', d.totalPowerText],
        ['sailCount', d.sailCountText],
        ['nodeCount', d.nodeCountText],
        ['frameCount', d.frameCountText],
        ['shellCount', d.shellCountText],
        ['builtSp', d.constructedSpText],
        ['remainSp', d.remainSpText],
        ['builtCp', d.constructedCpText],
        ['remainCp', d.remainCpText]
      ];
      info.forEach((r,i)=>{
        const y=382+i*23.4;
        text(svg,272,y,t(r[0]),10.5,'label','start',130,'caption');
        text(svg,452,y,r[1]==null?'--':String(r[1]),12,'mut','end',68);
      });
    }
  }


  // ================================================= remaining dashboard presets
  // transport / atField / veinGroup / singleProducer / singleStorage /
  // singleMonitor. Layout numbers come from the game's UIChart prefab
  // (RectTransform abs, same unit system as the other cards).

  function arrowGlyph(svg, cx, cy) {
    const g=node(svg,'g',{class:'logistics-arrow',fill:'none',stroke:'#dbe9f6','stroke-width':1.4,'stroke-linecap':'round','stroke-linejoin':'round'});
    node(g,'path',{d:`M${short(cx-5)} ${short(cy-2.2)}H${short(cx+5)}M${short(cx+2.5)} ${short(cy-4.4)}L${short(cx+5)} ${short(cy-2.2)}L${short(cx+2.5)} ${short(cy)}`});
    node(g,'path',{d:`M${short(cx+5)} ${short(cy+2.2)}H${short(cx-5)}M${short(cx-2.5)} ${short(cy)}L${short(cx-5)} ${short(cy+2.2)}L${short(cx-2.5)} ${short(cy+4.4)}`});
    return g;
  }
  function shieldGlyph(svg, cx, cy, size) {
    const k=size/24;
    const g=node(svg,'g',{class:'shield-glyph',transform:`translate(${short(cx-12*k)} ${short(cy-12*k)}) scale(${short(k)})`});
    node(g,'path',{d:'M12 2.4L19.6 5.4V11C19.6 16 16.4 20 12 21.8C7.6 20 4.4 16 4.4 11V5.4L12 2.4Z',fill:'#0e2c48',stroke:'#7fd3ff','stroke-width':1.5,'stroke-linejoin':'round'});
    node(g,'path',{d:'M12 7.2V14.6M12 14.6L9.2 11.8M12 14.6L14.8 11.8',fill:'none',stroke:'#7fd3ff','stroke-width':1.5,'stroke-linecap':'round'});
  }
  function warnGlyph(svg, cx, cy, size) {
    const k=size/24;
    const g=node(svg,'g',{class:'warn-glyph',transform:`translate(${short(cx-12*k)} ${short(cy-12*k)}) scale(${short(k)})`});
    node(g,'circle',{cx:12,cy:12,r:9.4,fill:'none',stroke:'#ff8f7a','stroke-width':1.8});
    node(g,'path',{d:'M12 6.6V13.2',stroke:'#ff8f7a','stroke-width':2.2,'stroke-linecap':'round'});
    node(g,'circle',{cx:12,cy:16.8,r:1.3,fill:'#ff8f7a'});
  }
  function wrapCjk(str, maxChars) {
    const out=[]; let line='';
    for (const ch of String(str||'')) { if (line.length>=maxChars) { out.push(line); line=''; } line+=ch; }
    if (line) out.push(line);
    return out.length ? out : [''];
  }
  function trimNum(s) {
    s=String(s);
    if (s.indexOf('.')<0) return s;
    return s.replace(/0+$/,'').replace(/\.$/,'');
  }
  // StringBuilderUtility.WriteKMG(value, blank:true) with truncation to 3
  // significant digits and the U+2009 thin space before the unit letter.
  function kmg3(v) {
    v=Math.round(+v||0);
    if (v===0) return '0';
    const neg=v<0; v=Math.abs(v);
    if (v<10000) return (neg?'-':'')+v+'\u2009';
    const units=['k','M','G','T','P','E'];
    const bases=[1e3,1e6,1e9,1e12,1e15,1e18];
    let ui=0;
    while (ui<units.length-1 && v>=bases[ui]*1000) ui++;
    const num4=bases[ui];
    let x=v, num5=1;
    while (x>=1000) { x=Math.floor(x/10); num5*=10; }
    const out=[];
    while (x>0) { out.push(String(x%10)); x=Math.floor(x/10); num5*=10; if (num5===num4) out.push('.'); }
    return (neg?'-':'')+out.reverse().join('')+'\u2009'+units[ui];
  }

  // ------------------------------------------------------------- transport ---
  function transport(svg, card, w, h, t, fmt) {
    const d=card.data||{}, preset=Number(card.presetIndex), dp=card.displayParams||[0,0];
    const mode=+(dp[0]||0), work=+(dp[1]||0);
    const ratio=o=>{ const ww=n(o&&o.working), tt=n(o&&o.total); return tt>0?ww/tt:0; };
    const pct=r=>(r*100).toFixed(1)+'%';
    const headId=d.isInterstellar?5002:(mode===1?5003:5001);
    const src=d.isInterstellar?d.ships:(mode===1?d.carriers:d.drones);
    const rows=list(d.rows).filter(r=>n(r.throughput)!==0);
    const valText=r=>r.throughputText!=null?String(r.throughputText):fmt(r.throughput);
    function valueAt(x,y,r,limit) {
      const e=text(svg,x,y,valText(r),12,'mut','end',limit);
      node(e,'tspan',{'font-size':10.5,fill:colors.unit},' / min');
    }
    if (preset===0 || preset===2) {
      const baseRows=4, defH=116;
      const rowsMax=baseRows+Math.floor((h-defH+0.5)/20);
      const max=preset===0?rowsMax:rowsMax*2;
      const vis=rows.slice(0,Math.max(1,max));
      if (!vis.length) {
        text(svg,preset===0?58:116,preset===0?69:67,t('noLogistics'),preset===0?14:16,'label','middle',preset===0?96:216,'caption');
        return;
      }
      vis.forEach((r,i)=>{
        const col=preset===0?0:i%2, row=preset===0?i:Math.floor(i/2);
        const gx=8+col*110, y=(preset===0?31:27)+10+row*20;
        arrowGlyph(svg,gx+8,y);
        icon(svg,'item:'+r.itemId,gx+26,y,20,0,r.itemName);
        valueAt(gx+(preset===0?100:106)-2,y,r,preset===0?60:68);
      });
      return;
    }
    if (preset===1) {
      disk(svg,58,58,28,'#0000004c');
      icon(svg,'item:'+headId,58,58,40,0,'');
      if (work===0) {
        text(svg,33,100,String(n(src&&src.working)),14,'ref','middle',48);
        rect(svg,57.5,91,1,18,'#ffffff33');
        text(svg,83,100,String(n(src&&src.total)),14,'prod','middle',48);
      } else text(svg,58,100,pct(ratio(src)),18,'mut','middle',96);
      return;
    }
    if (preset===3) {
      disk(svg,42,66,32,'#0000004c');
      icon(svg,'item:'+headId,42,66,40,0,'');
      text(svg,84,37.6,t('utilization'),10,'label','start',80,'caption');
      text(svg,222,54.8,pct(ratio(src)),20,'#69c7ff','end',138);
      text(svg,84,69.6,t('workingTotal'),10,'label','start',120,'caption');
      text(svg,222,89.9,String(n(src&&src.working))+' / '+String(n(src&&src.total)),18,'mut','end',138);
      return;
    }
    if (preset===4) {
      const blocks=[];
      if (d.isInterstellar) blocks.push({cx:42,ic:5002,bx:78,rx:170,src:d.ships});
      else { blocks.push({cx:42,ic:5001,bx:78,rx:170,src:d.drones}); blocks.push({cx:202,ic:5003,bx:248,rx:340,src:d.carriers}); }
      blocks.forEach(b=>{
        disk(svg,b.cx,63,32,'#0000004c'); icon(svg,'item:'+b.ic,b.cx,63,40,0,'');
        text(svg,b.bx,34.6,t('utilization'),10,'label','start',96,'caption');
        text(svg,b.rx,51.8,pct(ratio(b.src)),20,'#69c7ff','end',92);
        text(svg,b.bx,66.6,t('workingTotal'),10,'label','start',100,'caption');
        text(svg,b.rx,86.9,String(n(b.src&&b.src.working))+' / '+String(n(b.src&&b.src.total)),18,'mut','end',92);
      });
      rect(svg,10,105,328,118,'#00000061');
      const rowsMax=5+Math.floor((h-232+0.5)/20);
      const vis=rows.slice(0,Math.max(1,rowsMax*2));
      if (!vis.length) { text(svg,174,164,t('noLogistics'),16,'label','middle',300,'caption'); return; }
      vis.forEach((r,i)=>{
        const col=i%2, row=Math.floor(i/2);
        const y=124+20*row, x0=19+col*162;
        arrowGlyph(svg,x0+8,y);
        icon(svg,'item:'+r.itemId,x0+26,y,20,0,r.itemName);
        valueAt(x0+146,y,r,110);
      });
    }
  }

  // -------------------------------------------------------------- atField ---
  function atField(svg, card, w, h, t, fmt) {
    const d=card.data||{}, preset=Number(card.presetIndex), dp=card.displayParams||[];
    const layout=+(dp.length?dp[0]:(card.layout||0));
    const T=0.9999499917030334;
    const pctFill0=r=>(r*100).toFixed(r>T?0:1)+'\u2009%';
    const pctFill2=r=>(r*100).toFixed(r>T?0:1)+'%\u2009';
    const pct2=r=>(r*100).toFixed(r>T?1:2)+'\u2009%';
    const pair=(rf,rc)=>(rf*100).toFixed(rf>T?0:1)+'%\u2009/\u2009'+(rc*100).toFixed(rc>T?0:1)+'%';
    const kmg=(txt,val)=>txt!=null?String(txt):fmt(val);
    if (d.valid!==true) {
      if (preset===0 || preset===1) {
        warnGlyph(svg,58,58,40); text(svg,58,98,t('shieldUnavailable'),14,'warn','middle',100,'caption');
      } else if (preset===2) {
        warnGlyph(svg,40,68,40);
        const lines=wrapCjk(t('shieldUnavailableLong'),9);
        lines.forEach((ln,i)=>text(svg,148,68+(i-(lines.length-1)/2)*20,ln,18,'warn','middle',152,'caption'));
      } else if (preset===3) {
        warnGlyph(svg,116,144,80); text(svg,116,210,t('shieldInactive'),20,'warn','middle',196,'caption');
      } else {
        warnGlyph(svg,54,127,80); text(svg,219,127,t('shieldInactive'),20,'warn','middle',242,'caption');
      }
      return;
    }
    const bf=Math.max(0,Math.min(1,n(d.barFillRatio)));
    if (preset===0) {
      disk(svg,58,58,28,'#0000004c'); shieldGlyph(svg,58,58,40);
      if (layout===1) text(svg,58,100,pctFill0(n(d.fillRatio)),18,'prod','middle',96);
      else {
        const e=text(svg,58,100,kmg(d.damageBlockText,d.damageBlock),18,'prod','middle',96);
        node(e,'tspan',{'font-size':12,fill:'#ffffff',opacity:.35},' + '+kmg(d.resistRecoverRateText,d.resistRecoverRate));
      }
      return;
    }
    if (preset===1) {
      text(svg,8,30.6,t('durability'),10,'label','start',60,'caption');
      text(svg,108,51.8,kmg(d.damageBlockText,d.damageBlock),20,'prod','end',58);
      text(svg,108,34.3,'+ '+kmg(d.resistRecoverRateText,d.resistRecoverRate),12,'prod','end',42);
      text(svg,8,75.6,t('fillDegree')+'/',10,'label','start',60,'caption');
      text(svg,8,87.6,t('coveryDegree'),10,'label','start',60,'caption');
      text(svg,108,78,pct2(n(d.fillRatio)),16,'prod','end',58);
      rect(svg,64,89.5,44,1,'#ffffff4d');
      text(svg,108,101,pct2(n(d.coveryRatio)),16,'prod','end',58);
      return;
    }
    if (preset===2) {
      disk(svg,40,66,32,'#0000004c'); shieldGlyph(svg,40,66,40);
      if (layout===0) {
        text(svg,84,39.6,t('durability'),10,'label','start',100,'caption');
        text(svg,222,44.3,'+ '+kmg(d.resistRecoverRateText,d.resistRecoverRate),12,'#69c7ff','end',70);
        text(svg,222,57.0,d.damageBlockCommaText!=null?String(d.damageBlockCommaText):Math.round(n(d.damageBlock)).toLocaleString('en-US'),16,'prod','end',130);
        text(svg,84,71.6,t('fillCoverageSpaced'),10,'label','start',130,'caption');
        text(svg,222,89.0,pair(n(d.fillRatio),n(d.coveryRatio)),16,'prod','end',130);
      } else if (layout===1) {
        text(svg,84,64,t('durability'),14,'label','start',54,'caption');
        text(svg,224,64,kmg(d.damageBlockText,d.damageBlock),32,'#69c7ff','end',118);
        text(svg,224,41.8,'+ '+kmg(d.resistRecoverRateText,d.resistRecoverRate),14,'#69c7ff','end',76);
      } else {
        text(svg,84,64,t('fillDegree'),14,'label','start',54,'caption');
        text(svg,224,64,pctFill2(n(d.fillRatio)),32,'#69c7ff','end',118);
      }
      return;
    }
    // preset 3 (2x3) / 4 (3x2): globe placeholder + bar + four fields.
    if (preset===3) {
      atFieldGlobe(svg,116,120,86,d.energy>0);
      rect(svg,26,210,180,4,'#ffffff1f');
      if (bf>0) rect(svg,26,210,short(180*bf),4,'#58e2ff');
      text(svg,8,233.6,t('durability'),10,'label','start',90,'caption');
      text(svg,108,247.7,'+ '+kmg(d.resistRecoverRateText,d.resistRecoverRate),12,'#69c7ff','end',80);
      text(svg,108,267.6,kmg(d.damageBlockText,d.damageBlock),24,'#69c7ff','end',98);
      text(svg,124,233.6,t('fillCoverage'),10,'label','start',100,'caption');
      text(svg,224,270.9,pair(n(d.fillRatio),n(d.coveryRatio)),18,'#69c7ff','end',104);
      text(svg,8,292.6,t('currentEnergy'),10,'label','start',100,'caption');
      text(svg,108,306.7,'+ '+kmg(d.rechargeCurrentText,d.rechargeCurrent),12,'#69c7ff','end',80);
      text(svg,108,326.6,kmg(d.energyText,d.energy),24,'#69c7ff','end',98);
      text(svg,124,292.6,t('energyPoolMax'),10,'label','start',100,'caption');
      text(svg,224,326.6,kmg(d.energyMaxText,d.energyMax),24,'#69c7ff','end',100);
      return;
    }
    if (preset===4) {
      atFieldGlobe(svg,104,126,86,d.energy>0);
      rect(svg,194,36,4,180,'#ffffff1f');
      if (bf>0) rect(svg,194,short(216-180*bf),4,short(180*bf),'#58e2ff');
      text(svg,206,39.6,t('durability'),10,'label','start',120,'caption');
      text(svg,340,47.7,'+ '+kmg(d.resistRecoverRateText,d.resistRecoverRate),12,'#69c7ff','end',80);
      text(svg,340,67.6,kmg(d.damageBlockText,d.damageBlock),24,'#69c7ff','end',126);
      text(svg,206,85.6,t('fillCoverage'),10,'label','start',120,'caption');
      text(svg,340,115.8,pair(n(d.fillRatio),n(d.coveryRatio)),20,'#69c7ff','end',126);
      text(svg,206,131.6,t('currentEnergy'),10,'label','start',120,'caption');
      text(svg,340,139.7,'+ '+kmg(d.rechargeCurrentText,d.rechargeCurrent),12,'#69c7ff','end',80);
      text(svg,340,159.6,kmg(d.energyText,d.energy),24,'#69c7ff','end',126);
      text(svg,206,177.6,t('energyPoolMax'),10,'label','start',120,'caption');
      text(svg,340,205.6,kmg(d.energyMaxText,d.energyMax),24,'#69c7ff','end',126);
    }
  }
  function atFieldGlobe(svg, cx, cy, r, active) {
    disk(svg,cx,cy,r,'#0a2d47');
    node(svg,'circle',{cx,cy,r:short(r*.985),fill:'none',stroke:active?'#58e2ff':'#2a5a78','stroke-width':1.8,opacity:active?.6:.9});
    for (let k=1;k<=3;k++) node(svg,'ellipse',{cx,cy,rx:short(r*Math.sin(k*Math.PI/4)),ry:r,fill:'none',stroke:'#6bc6e6','stroke-width':.8,opacity:.22});
    node(svg,'ellipse',{cx,cy,rx:r,ry:short(r*.34),fill:'none',stroke:'#6bc6e6','stroke-width':.8,opacity:.25});
  }

  // ------------------------------------------------------------- veinGroup ---
  const VEIN_COLORS={1:'#4c84bf',2:'#bd7562',3:'#66b56d',4:'#aaa3b8',5:'#b2ad86',6:'#bf6e37',
    8:'#6b84bf',9:'#b4b6b8',10:'#4cb866',11:'#87b850',12:'#996dc1',13:'#5ebaba',14:'#ba8c91'};
  function veinGroup(svg, card, w, h, t, fmt) {
    const d=card.data||{}, preset=Number(card.presetIndex), dp=card.displayParams||[0,0];
    const lay=+(dp.length?dp[0]:(card.layout||0));
    const color=VEIN_COLORS[d.veinProtoId]||colors.mut;
    const valid=d.valid===true, count=n(d.veinCount);
    const INF=d.infiniteResource===true;
    const fin=n(d.finiteAmount), all=n(d.totalAmount), min=n(d.minAmount);
    const huge=d.hasHugeAmount===true;
    const vname=d.veinName||'';
    const kmgOrComma=v=>v>=10000000?kmg3(v):Math.round(v).toLocaleString('en-US');
    const active=list(d.rows);
    // --- value block shared by presets 0 and 1 -------------------------
    function valuesBlock() {
      if (!valid || count===0) { text(svg,58,98,t('veinDepleted'),14,'warn','middle',112,'caption'); return; }
      text(svg,6,83,lay===1?t('minReserve'):t('totalReserve'),9,'label','start',100,'caption');
      if (lay===1) {
        if (INF || min>=900000000) text(svg,59,97,'∞',22,'mut','middle',40,'heading');
        else text(svg,59,96,kmgOrComma(min),(huge&&fin<1e7)?14:18,'mut','middle',90,'heading');
      } else {
        if (INF || fin===0) text(svg,59,97,'∞',22,'mut','middle',40,'heading');
        else if (huge) {
          text(svg,19,96,kmgOrComma(fin),fin>=1e7?18:14,'mut','start',70,'heading');
          text(svg,90,97,'∞',16,'mut','middle',28,'heading');
        } else text(svg,59,96,kmgOrComma(all),18,'mut','middle',90,'heading');
      }
    }
    if (preset===0 || preset===1) {
      if (preset===1) {
        icon(svg,'vein:'+d.veinProtoId,26,48,40,0,vname);
        text(svg,50,64,count.toLocaleString('en-US'),16,color,'end',36);
        if (valid && count>0) {
          const ex=list(d.exhausted);
          const n0=Math.min(54, ex.length+active.length);
          for (let i=0;i<n0;i++) {
            const col=i%9, row=Math.floor(i/9);
            const x=51+col*6.923, y=27+row*7.412;
            if (i<ex.length) {
              rect(svg,short(x),short(y),4.615,4.941,'#ff9b90');
              node(svg,'path',{d:`M${short(x+1)} ${short(y+1)}L${short(x+3.6)} ${short(y+3.9)}M${short(x+3.6)} ${short(y+1)}L${short(x+1)} ${short(y+3.9)}`,stroke:'#0a2233','stroke-width':.9});
            } else {
              const amt=n(active[i-ex.length].amount);
              const op=Math.max(.35,Math.min(1,.35+.65*Math.min(1,amt/Math.max(1,n(d.maxAmount)))));
              node(svg,'rect',{x:short(x),y:short(y),width:4.615,height:4.941,fill:color,'fill-opacity':short(op)});
            }
          }
        }
      } else {
        icon(svg,'vein:'+d.veinProtoId,53.5,48,40,0,vname);
        text(svg,78.5,64,count.toLocaleString('en-US'),16,color,'end',40);
      }
      valuesBlock();
      return;
    }
    if (preset===2) {
      icon(svg,'vein:'+d.veinProtoId,37,65,40,0,vname);
      text(svg,61,82,count.toLocaleString('en-US'),16,color,'end',40);
      if (!valid || count===0) { text(svg,151,67,t('veinDepleted'),18,'warn','middle',136,'caption'); return; }
      text(svg,81,42,t('totalReserve'),10,'label','start',100,'caption');
      text(svg,81,82,t('minReserve'),10,'label','start',100,'caption');
      if (INF || fin===0) text(svg,203,53,'∞',28,'mut','middle',54,'heading');
      else if (huge) {
        text(svg,195,fin>=1e7?53:56,kmgOrComma(fin),22,'mut','end',100,'heading');
        text(svg,211,54,'∞',20,'mut','middle',26,'heading');
      } else text(svg,224,56,kmgOrComma(all),22,'mut','end',100,'heading');
      if (INF || min>=900000000) text(svg,203,93,'∞',28,'mut','middle',54,'heading');
      else text(svg,224,96,kmgOrComma(min),22,'mut','end',100,'heading');
      return;
    }
    // preset 3 (2x2): header row + site map / warnings.
    icon(svg,'vein:'+d.veinProtoId,18,33,20,0,vname);
    text(svg,36,41,count.toLocaleString('en-US'),12,color,'end',40);
    if (!valid || count===0) { text(svg,116,146.5,t('veinDepleted'),20,'warn','middle',220,'caption'); return; }
    if (INF || fin===0) text(svg,44,35,'∞',11,'mut','start',30,'heading');
    else {
      const tv=text(svg,44,35,kmgOrComma(huge?fin:all),14,'mut','start',120);
      if (huge) {
        const tw=measure?measure.measureText(''+kmgOrComma(fin)).width:null;
        text(svg,44+(tw!=null?tw:60)+6,35,'∞',11,'mut','start',20,'heading');
      }
    }
    text(svg,181,35,t('minReserve')+' :',10,'label','end',80,'caption');
    if (INF || min>=900000000) text(svg,186,35,'∞',11,'mut','start',20,'heading');
    else text(svg,184,35,kmgOrComma(min),12,'mut','start',60);
    if (count>40) {
      warnGlyph(svg,116,126,40);
      text(svg,116,166,t('overLimit'),14,'warn','middle',196,'caption');
      return;
    }
    // project vein positions to a 2D site map (UIChartVeinGroup.cs:551-652)
    const ex=list(d.exhausted);
    const num0=v=>Number.isFinite(+v)?+v:0;
    const allPts=ex.map(e=>[num0(e.x),num0(e.y),num0(e.z)]).concat(active.map(r=>[num0(r.x),num0(r.y),num0(r.z)]));
    if (!allPts.length) return;
    let m=[0,0,0];
    active.forEach(r=>{ m[0]+=num0(r.x); m[1]+=num0(r.y); m[2]+=num0(r.z); });
    m=m.map(v=>v/Math.max(1,active.length));
    const lhs=[-m[0],-m[1],-m[2]];
    const cross=(a,b)=>[a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]];
    const dot=(a,b)=>a[0]*b[0]+a[1]*b[1]+a[2]*b[2];
    const norm=a=>{const l=Math.hypot(a[0],a[1],a[2])||1; return [a[0]/l,a[1]/l,a[2]/l];};
    let n1,n2;
    if (lhs[0]!==0 && lhs[1]!==0) { n1=norm(cross(lhs,[0,0,1])); n2=norm(cross(lhs,n1)); }
    else { n1=norm(cross(lhs,[0,1,0])); n2=norm(cross(lhs,n1)); }
    const proj=allPts.map(p=>{const q=[p[0]-m[0],p[1]-m[1],p[2]-m[2]]; return [dot(q,n1),dot(q,n2)];});
    let maxR=1e-6; proj.forEach(p=>{maxR=Math.max(maxR,Math.hypot(p[0],p[1]));});
    const s0=Math.max(.4,Math.min(1.8,4.9/maxR));
    const inner=90.5-15*s0;
    const R=inner/1.2, diam=30*(s0*inner/90.5);
    proj.forEach((p,i)=>{
      const cx=116+p[0]/maxR*R, cy=141.5-p[1]/maxR*R;
      if (i<ex.length) {
        disk(svg,short(cx),short(cy),short(diam/2),'#5a7d92');
        const q=diam*.32;
        node(svg,'path',{d:`M${short(cx-q)} ${short(cy-q)}L${short(cx+q)} ${short(cy+q)}M${short(cx+q)} ${short(cy-q)}L${short(cx-q)} ${short(cy+q)}`,stroke:'#0a2233','stroke-width':1.2});
      } else disk(svg,short(cx),short(cy),short(diam/2),'#dfeeff');
    });
  }

  // ----------------------------------------------------------- singleMonitor ---
  function singleMonitor(svg, card, w, h, t, fmt) {
    const d=card.data||{}, preset=Number(card.presetIndex), dp=card.displayParams||[0];
    const valid=d.valid===true;
    const iconRef=(n(d.cargoItemId)>0?'item:'+d.cargoItemId:'item:2030');
    const alt=d.cargoItemName||'';
    if (!valid) {
      if (preset===0) { warnGlyph(svg,58,58,40); text(svg,58,98,t('lostSignal'),14,'warn','middle',100,'caption'); }
      else if (preset===1) { warnGlyph(svg,40,68,40); text(svg,142,68,t('lostSignal'),14,'warn','middle',136,'caption'); }
      else { warnGlyph(svg,40,166,40); text(svg,209,166,t('lostSignal'),14,'warn','middle',258,'caption'); }
      return;
    }
    const flow=n(d.flow).toFixed(1);
    const fcol=d.flowColor||'#969696';
    const op=+(d.passOperator||0);
    const ops=['= ','≠ ','≥ ','> ','≤ ','< '];
    const cond=(ops[op]||'')+trimNum((n(d.targetCargoBytes)/10).toFixed(1))+' / '+trimNum(n(d.periodSeconds).toFixed(2))+' s';
    if (preset===0) {
      disk(svg,58,58,28,'#0000004c'); icon(svg,iconRef,58,58,40,0,alt);
      text(svg,58,100,flow+' / min',14,fcol,'middle',96);
      return;
    }
    if (preset===1) {
      disk(svg,42,66,32,'#0000004c'); icon(svg,iconRef,42,66,40,0,alt);
      if (+(dp[0]||0)===1) {
        text(svg,90,37,t('flowPerMinute'),10,'label','start',100,'caption');
        text(svg,192,56.5,flow,19,fcol,'end',90);
        text(svg,193,56.5,' / min',14,'unit','start');
        text(svg,90,69,t('targetCondition'),10,'label','start',100,'caption');
        text(svg,220,88.5,cond,19,'mut','end',130);
      } else {
        text(svg,90,37,t('targetFlowLabel'),10,'label','start',100,'caption');
        text(svg,180,64,flow,36,fcol,'end',88);
        text(svg,230,61,' / min',20,'unit','end',48);
      }
      return;
    }
    // preset 2 (3x2): flow chart + icon/flow + target condition + colour keys.
    const g=node(svg,'g',{class:'monitor-chart',transform:'translate(16 35)'});
    const series=list(d.flowSeries), bars=list(d.flowBars);
    const maxV=Math.max(1,n(d.beltMaxSpeed),n(d.targetCargoBytes),series.reduce((m,v)=>Math.max(m,n(v)),0));
    const gw=316, gh=60;
    rect(g,0,0,gw,gh,'#061c333f');
    if (series.length) {
      const col=+(d.logicState||0)===2?(d.passColor||'#61d8ff'):(+(d.logicState||0)===1?(d.failColor||'#fd965e'):'#969696');
      let path='';
      series.forEach((v,i)=>{ const x=short(i/(series.length-1||1)*gw), y=short(gh-gh*Math.min(1,n(v)/maxV)); path+=(i?'L':'M')+x+' '+y; });
      node(g,'path',{d:path,fill:'none',stroke:col,'stroke-width':1.2,'stroke-linejoin':'round'});
      if (n(d.targetCargoBytes)>0) {
        const ty=short(gh-gh*Math.min(1,n(d.targetCargoBytes)/maxV));
        node(g,'path',{d:`M0 ${ty}H${gw}`,stroke:'#ffd297','stroke-width':.8,'stroke-dasharray':'3 3',opacity:.8});
      }
    }
    rect(g,0,gh-.6,gw,.6,'#daebfc55');
    disk(svg,56,152,40,'#0000004c'); icon(svg,iconRef,56,152,80,0,alt);
    text(svg,56,206,flow+' / min',18,fcol,'middle',80);
    text(svg,116,119,t('targetConditionColon'),14,'label','start',120,'caption');
    text(svg,332,158,cond,30,'mut','end',236);
    node(svg,'rect',{x:186,y:192,width:24,height:24,fill:d.passColor||'#61d8ff','fill-opacity':.4});
    text(svg,218,204,t('satisfied'),13,'label','start',70,'caption');
    node(svg,'rect',{x:262,y:192,width:24,height:24,fill:d.failColor||'#fd965e','fill-opacity':.4});
    text(svg,294,204,t('notSatisfied'),13,'label','start',60,'caption');
  }

  // ---------------------------------------------------------- singleProducer ---
  function singleProducer(svg, card, w, h, t, fmt) {
    const d=card.data||{}, preset=Number(card.presetIndex);
    if (d.valid===false) {
      const msg=t('lostSignal');
      if (preset===0) { warnGlyph(svg,58,58,40); text(svg,58,98,msg,14,'warn','middle',96,'caption'); }
      else if (preset===1) { warnGlyph(svg,40,68,40); text(svg,142,68,msg,14,'warn','middle',136,'caption'); }
      else { warnGlyph(svg,40,68,40); text(svg,209,68,msg,14,'warn','middle',258,'caption'); }
      return;
    }
    const products=list(d.products);
    const iconRef=products.length&&products[0].itemId?'item:'+products[0].itemId:card.icon;
    const speed=n(d.averageCycleSpeed).toFixed(1)+' / min';
    if (preset===0) {
      rect(svg,30,30,56,56,'#0000004c');
      icon(svg,iconRef,58,58,40,0,d.producerName);
      text(svg,58,100,speed,18,'cons','middle',96);
      return;
    }
    if (preset===1) {
      rect(svg,6,34,64,64,'#00000067');
      disk(svg,38,66,31,'#0000004c');
      icon(svg,iconRef,38,66,40,0,d.producerName);
      node(svg,'path',{d:arcPath(38,66,30,0,Math.max(0,Math.min(1,n(d.progress)))),fill:'none',stroke:'#fd963e', 'stroke-width':2.8,opacity:.8});
      node(svg,'path',{d:arcPath(38,66,25.5,0,Math.max(0,Math.min(1,n(d.extraProgress)))),fill:'none',stroke:'#61d8ff','stroke-width':2.4,opacity:.55});
      const pr=n(d.powerRatio), ptype=+d.producerType||0;
      const pcol=pr===1?'#61d8ff':'#fd965e';
      // power icon (lightning bolt scaled around (126,42))
      const pg=node(svg,'g',{transform:'translate(116 32) scale(1.25)'});
      node(pg,'path',{fill:pr<=0.1&&ptype!==4?'#ff4531':pcol,d:'M8 0H15L11 8H16L4 21L7 11H1Z'});
      text(svg,224,40,d.powerText!=null?String(d.powerText):'',14,pcol==='#61d8ff'?'#61d8ff':'#fd965e','end',74);
      const bm=+d.buffMode||0;
      const bmLabel=bm===1?t('buffProductive'):(bm===2?t('buffLens'):t('buffSpeed'));
      text(svg,188,60,bmLabel,14,pcol,'end',66);
      text(svg,224,60,d.buffValueText!=null?String(d.buffValueText):'',14,pcol,'end',44);
      text(svg,224,94.5,speed,26,'#fd965e','end',130);
      return;
    }
    // preset 2 (3x1): product icons (left) / requires (right) / bars / speed / state / power / buff
    const requires=list(d.requires);
    const prodShown=products.slice(0,10);
    prodShown.forEach((p,i)=>{
      const x=8+32*i;
      icon(svg,'item:'+p.itemId,x+10,38,20,0,p.itemName);
      text(svg,x+21,42.5,String(p.count!=null?p.count:0),10.5,'prod','start',18);
    });
    const reqShown=requires.slice(0,10);
    reqShown.forEach((rq,j)=>{
      const x=308-32*(reqShown.length-1-j);
      if (rq.itemId>0) icon(svg,'item:'+rq.itemId,x+10,38,20,0,rq.itemName);
      text(svg,x+21,42.5,String(rq.served!=null?rq.served:0),10.5,rq.lack?'#ff5d4c':'prod','start',18);
      if (rq.arrowCount>0) {
        const ac=Math.min(3, rq.arrowCount);
        for (let a=0;a<ac;a++) rect(svg,x+16+a*4,28,3.2,3.2,'#fd963e');
      }
    });
    rect(svg,8,51,332,4,'#00000050');
    if (n(d.progress)>0) rect(svg,8,51,short(332*Math.max(0,Math.min(1,n(d.progress)))),4,'#ffb456');
    rect(svg,8,57,332,4,'#00000050');
    if (n(d.extraProgress)>0) rect(svg,8,57,short(332*Math.max(0,Math.min(1,n(d.extraProgress)))),4,'#61d8ff');
    text(svg,8,77,speed,28,'#fd965e','start',110);
    const toneCol=d.stateTone==='off'?'#ff4531':(d.stateTone==='low'?'#fd965e':'#61d8ff');
    text(svg,8,97,d.stateText!=null?String(d.stateText):'',12,toneCol,'start',112,'caption');
    const pg=node(svg,'g',{transform:'translate(230 65) scale(1.25)'});
    node(pg,'path',{fill:n(d.powerRatio)<=0.1&&(+d.producerType||0)!==4?'#ff4531':'#61d8ff',d:'M8 0H15L11 8H16L4 21L7 11H1Z'});
    const pcol=n(d.powerRatio)===1?'#61d8ff':(n(d.powerRatio)>0.1?'#fd965e':'#ff4531');
    text(svg,340,73,d.powerText!=null?String(d.powerText):'',14,pcol,'end',74);
    const bm=+d.buffMode||0;
    const bmLabel=bm===1?t('buffProductive'):(bm===2?t('buffLens'):t('buffSpeed'));
    text(svg,304,93,bmLabel,14,'#61d8ff','end',66);
    text(svg,340,93,d.buffValueText!=null?String(d.buffValueText):'',14,'#61d8ff','end',40);
  }

  // ----------------------------------------------------------- singleStorage ---
  function singleStorage(svg, card, w, h, t, fmt) {
    const d=card.data||{}, preset=Number(card.presetIndex), dp=card.displayParams||[0];
    const facMode=+(dp.length?dp[0]:0)===1;
    const items=list(d.items);
    const storageIcon=card.icon || (n(d.storageItemId)>0?'item:'+d.storageItemId:null);
    if (d.valid===false) {
      if (preset===0) { warnGlyph(svg,58,58,40); text(svg,58,98,t('lostSignal'),12,'warn','middle',96,'caption'); }
      else if (preset===1) { warnGlyph(svg,40,68,40); text(svg,142,68,t('lostSignal'),14,'warn','middle',136,'caption'); }
      else { warnGlyph(svg,40,68,40); text(svg,209,68,t('lostSignal'),14,'warn','middle',258,'caption'); }
      return;
    }
    if (preset===0) {
      if (!items.length) { text(svg,58,h/2+11,t('storageEmpty'),14,'label','middle',92,'caption'); return; }
      if (items.length===1) {
        rect(svg,30,h/2-28,56,56,'#0000004c');
        icon(svg,'item:'+items[0].itemId,58,h/2,40,0,items[0].itemName);
        text(svg,58,h-14,Math.round(n(items[0].count)).toLocaleString('en-US'),14,'mut','middle',100,'heading');
        return;
      }
      rect(svg,8,30,100,h-38,'#0000004c');
      const maxRows=Math.floor((h-36)/22);
      for (let k=0;k<items.length && k<maxRows;k++) {
        const it=items[k], y=30+22*k;
        icon(svg,'item:'+it.itemId,26,y+10,20,0,it.itemName);
        text(svg,100,y+10,Math.round(n(it.count)).toLocaleString('en-US'),12,'mut','end',74);
      }
      return;
    }
    // 2x1 / 3x1 always show the storage building icon
    if (preset===1) {
      rect(svg,8,h/2-24,64,64,'#0000004c');
      if (storageIcon) icon(svg,storageIcon,40,h/2+8,40,0,card.name);
      if (facMode) text(svg,72,h/2+34,String(n(d.facilities)),12,'mut','middle',24);
      rect(svg,80,34,144,h-52,'#0000004d');
      if (!items.length) { text(svg,152,34+(h-52)/2,t('storageEmpty'),14,'label','middle',128,'caption'); return; }
      if (items.length===1) {
        icon(svg,'item:'+items[0].itemId,106,h/2+8,40,0,items[0].itemName);
        text(svg,218,h/2+8,Math.round(n(items[0].count)).toLocaleString('en-US'),24,'#69c7ff','end',88);
        return;
      }
      const maxRows=Math.floor((h-72)/22)+1;
      for (let k=0;k<items.length && k<maxRows*2;k++) {
        const it=items[k], c=k%2, r=Math.floor(k/2);
        const x=80+72*c, y=34+22*r;
        icon(svg,'item:'+it.itemId,x+12,y+10,20,0,it.itemName);
        text(svg,x+70,y+10,Math.round(n(it.count)).toLocaleString('en-US'),12,'mut','end',50);
      }
      return;
    }
    // preset 2 (3x1): icon + stacked share bar 260x64.
    rect(svg,8,34,64,64,'#0000004c');
    if (storageIcon) icon(svg,storageIcon,40,66,40,0,card.name);
    if (facMode) text(svg,72,92,String(n(d.facilities)),12,'mut','middle',24);
    rect(svg,80,34,260,64,'#00000066');
    const cap=n(d.facilities)*n(d.capacity);
    if (cap>0.0001 && items.length) {
      const sorted=items.slice().sort((a,b)=>n(a.itemId)-n(b.itemId));
      const small=1/60;
      let cum=0, other=0, smallCnt=0, lastSmall=0;
      const segs=[];
      sorted.forEach(it=>{
        const share=n(it.count)/cap;
        if (share<small) { other+=share; smallCnt++; lastSmall=n(it.itemId); }
        else { cum+=share; segs.push({id:n(it.itemId),end:Math.min(1,cum)}); }
      });
      if (other>0) { cum+=Math.max(other,small); segs.push({id:smallCnt>1?0:lastSmall,end:Math.min(1,cum)}); }
      const palette=['#61d8ff','#ffd297','#9bffd7','#fffdff','#fcfbcb','#ffd269','#e1fcff','#f8bfff'];
      const total=Math.max(1,cum);
      let px=0;
      segs.forEach((s,i)=>{
        const ww=260*(s.end-(i?segs[i-1].end:0))/total;
        rect(svg,short(80+px),34,short(Math.max(0,ww-1)),64,palette[i%palette.length]);
        px+=ww;
      });
    }
  }

  // Dashboard preset catalogue (generated from the game's ChartPresets assets):
  // map typeName -> preset -> default size in UI units (grid cells * 14.5).
  function presetDims(type, preset) {
    const cat=window.DashboardPresets && window.DashboardPresets.types;
    let found=null;
    if (cat) {
      for (const k in cat) {
        const t=cat[k];
        if (t.type!==type) continue;
        for (let i=0;i<t.presets.length;i++) if (t.presets[i].index===preset) found=t.presets[i];
        break;
      }
    }
    if (found) return [Math.round(found.w*14.5), Math.round(found.h*14.5)];
    // Static fallback if presets.js did not load (kept in sync with presets.json).
    const fallback={
      itemProduction: [[116,116],[232,116],[348,232],[464,116],[464,116],[580,232]],
      power: [[116,116],[232,116],[348,116],[348,348]],
      tech: [[116,116],[232,116],[348,116]],
      storage: [[116,116],[232,116]],
      dyson: [[116,116],[232,116],[464,348],[464,580]],
      resource: [[116,116],[232,232],[348,464]],
      transport: [[116,116],[116,116],[232,116],[232,116],[348,232]],
      atField: [[116,116],[116,116],[232,116],[232,348],[348,232]],
      veinGroup: [[116,116],[116,116],[232,116],[232,232]],
      singleProducer: [[116,116],[232,116],[348,116]],
      singleStorage: [[116,116],[232,116],[348,116]],
      singleMonitor: [[116,116],[232,116],[348,232]]
    };
    return fallback[type] ? (fallback[type][preset]||null) : null;
  }
  const RENDERERS={itemProduction:production, power:power, tech:tech, storage:storage, dyson:dyson, resource:resource,
    transport:transport, atField:atField, veinGroup:veinGroup, singleProducer:singleProducer, singleStorage:singleStorage, singleMonitor:singleMonitor};
  function draw(card, t, fmt, clock, existing, overhaul) {
    const preset=Number(card.presetIndex), d=card.data || {};
    let dims=presetDims(card.type,preset);
    // Resource cards are resizable (min 8 rows high); the default 3x4 card is
    // often dragged down to 3x2. Use its minimum height as the floor, not the default.
    if (dims && card.type==='resource') dims=[dims[0],116];
    const render=RENDERERS[card.type];
    if (!dims || !render || !card.data || card.state==='unsupported' || card.state==='error') return null;
    const w=Math.max(dims[0],units(card.pos.w)), h=Math.max(dims[1],units(card.pos.h));
    const svg=existing || document.createElementNS(NS,'svg');
    svg.setAttribute('viewBox',`0 0 ${w} ${h}`); svg.setAttribute('class','native-chart');
    svg.style.setProperty('--number-font',digits);svg.style.setProperty('--title-font',labels);
    svg.__next = 0;
    const useAbbr=(card.type==='transport'||card.type==='atField'||card.type==='veinGroup')?preset<=1:preset===0;
    const title=useAbbr && card.abbr?card.abbr:card.name||card.id;
    const note=[card.name,d.itemName||d.techName,card.locked?t('locked'):''].filter(Boolean).join(' · ');
    node(svg,'title',{},note);svg.setAttribute('aria-label',note);
    if (card.type==='resource') {
      // Resource cards use the 「总」 badge at the left of the title (not an item icon).
      node(svg,'rect',{x:2.5,y:1.7,width:14.5,height:12.6,rx:1.3,fill:'#2b4e8e',stroke:'#5a7db8','stroke-width':.6});
      text(svg,9.75,8.2,t('resourceTotal'),10,'mut','middle',13,'heading');
      text(svg,20.5,9.5,title,13,'mut','start',w-26,'heading');
    } else {
      text(svg,5,9.5,title,12.6,'mut','start',w-(d.refState && d.refState!=='ready'?44:11),'heading');
    }
    render(svg,card,w,h,t,fmt,clock,overhaul);
    trimChildren(svg);
    return svg;
  }
  return {draw, units};
}());
