/* ==========================================================================
   DashboardWeb · 星区仪表盘（网页版）前端
   - 纯静态、零外部依赖（无 CDN / 外链字体 / 外链图片）
   - 契约：docs/contract/web-ui-spec.md + docs/contract/snapshot-sample.json
   - 每秒轮询同源 /api/v1/snapshot：上一次完成后才发下一次，序列号 + AbortController
     双重校验丢弃旧响应；失败时保留上一帧画面并醒目标注离线。
   ========================================================================== */
(function () {
  'use strict';

  var POLL_MS = 1000;
  var POLL_MS_OFFLINE = 2000;
  var TIMEOUT_MS = 5000;
  var NARROW_MAX = 900;
  var PAGE_STORE_KEY = 'dashboardweb.page';
  var MAX_HIST_BARS = 60;
  var ICON_RETRY_MS = 15000;
  var ICON_MAX_TRIES = 3;

  /* ------------------------------------------------------------- 文案表 --- */
  var DICT = {
    zh: {
      title: '星区仪表盘',
      subtitle: 'DASHBOARD',
      waiting: '等待游戏',
      connected: '已连接', preview: '快照回放 · 含示例数据',
      paused: '已暂停',
      offline: '离线',
      export: '导出本页 JSON',
      fullscreen: '全屏',
      exitFullscreen: '退出全屏',
      lastUpdate: '最后更新',
      lanHint: '局域网 {url}',
      offlineBanner: '离线 · 已停止刷新，保留最后画面；最后更新 {time}',
      offlineBannerUnknown: '离线 · 还没有收到任何快照',
      refStale: '参考待刷新',
      computing: '计算中',
      unsupportedBadge: '暂不支持',
      unsupportedChart: '暂不支持此图表',
      noData: '暂无数据',
      waitingGame: '等待游戏数据…',
      pageSwitchFail: '页签切换失败：{msg}',
      exportDone: '已导出 {name}',
      exportEmpty: '还没有可导出的快照',
      fullscreenFail: '无法进入全屏',
      locked: '已锁定',
      justNow: '刚刚',
      secAgo: '{n} 秒前',
      minAgo: '{n} 分钟前',
      hourAgo: '{n} 小时前',
      dayAgo: '{n} 天前',
      prodRate: '生产速率',
      consRate: '消耗速率',
      refRate: '参考速率',
      prodTotal: '生产总量',
      consTotal: '消耗总量',
      importRate: '进口速率',
      exportRate: '出口速率',
      importStore: '进口储存区',
      exportStore: '出口储存区',
      storageCount: '仓储数量',
      trashCount: '垃圾数量',
      prodRef: '生产/参考', consRef: '消耗/参考', importTotal: '进口总量', exportTotal: '出口总量',
      plotPending: '正在采集', plotDisabled: '历史图已关闭', plotMissing: '暂无历史', detailPending: '暂无明细', unavailable: '无法监控',
      noResearch: '未进行研究', researchStopped: '研究已暂停', grid: '游戏画布', estimated: '估算',
      generation: '发电性能', consumption: '耗电需求', discharging: '放电', charging: '充电',
      shieldPower: '行星护盾充能', accumulated: '总蓄电量', energyConsumption: '总计耗能',
      capacity: '容量',
      sufficiency: '充足率',
      sail: '太阳帆',
      node: '节点',
      frame: '框架',
      shell: '壳层',
      plannedSp: '计划 SP',
      builtSp: '已建 SP',
      plannedCp: '计划 CP',
      builtCp: '已建 CP',
      luminosity: '光度',
      progress: '进度',
      remain: '剩余时间',
      uploadRate: '上传速率',
      total: '总量',
      facilities: '设施数',
      ships: '飞船',
      vessels: '运输机',
      trains: '运输船',
      throughput: '吞吐合计',
      veins: '矿脉数',
      reserve: '储量',
      coord: '坐标',
      mining: '采集',
      buried: '掩埋',
      shieldEnergy: '护盾能量',
      shieldMax: '能量上限',
      damageBlocked: '伤害阻挡',
      coverage: '覆盖率',
      fillRate: '填充率',
      flow: '流量',
      limit: '上限',
      period: '周期',
      pass: '通过',
      fail: '未通过',
      working: '工作中',
      idle: '待机',
      state: '状态',
      sec: '秒',
      whStorage: '仓储', whLogistics: '物流仓储', whPath: '传送带', whPlayer: '伊卡洛斯', whOther: '其他设施',
      structurePoints: '结构点数', cellPoints: '细胞点数', powerRequire: '请求功率',
      maxPower: '最大发电性能', luminosityCoef: '恒星光度系数', sufficiencyRate: '供电率', powerRatio: '供电率',
      swarmGen: '戴森云发电性能', shellGen: '戴森壳发电性能', dfhCut: '黑雾巢穴截取',
      sailCount: '太阳帆数量', nodeCount: '节点数', frameCount: '框架数', shellCount: '壳面数',
      builtSp: '已建成结构点数', remainSp: '待建造结构点数', builtCp: '已建成细胞点数', remainCp: '待建造细胞点数',
      resourceTotal: '总', resourceExplore: '宇宙探索等级不间断', resourceLoading: '剩余 {n} 个星球',
      drones: '运输机', carriers: '运输船',
      noLogistics: '无物流记录', utilization: '利用率', workingTotal: '工作中\u2009/\u2009总量',
      shieldUnavailable: '行星护盾不存在', shieldInactive: '没有被激活的行星护盾',
      shieldUnavailableLong: '该行星不存在行星护盾，可能所有行星护盾发生器或者电力建筑已被摧毁',
      durability: '耐久度', fillDegree: '填充度', coveryDegree: '覆盖度',
      fillCoverage: '全球填充度/防御覆盖度', fillCoverageSpaced: '全球填充度 / 防御覆盖度',
      currentEnergy: '当前蓄能', energyPoolMax: '能量池容量',
      veinDepleted: '矿脉已枯竭', totalReserve: '总储量', minReserve: '最少储量', overLimit: '超出上限',
      lostSignal: '已失去建筑信号', flowPerMinute: '每分钟流量', targetCondition: '目标条件',
      targetConditionColon: '目标条件 :', targetFlowLabel: '目标流量', satisfied: '满足', notSatisfied: '不满足',
      storageEmpty: '未储存物品', buffSpeed: '加速模式 :', buffProductive: '增产模式 :', buffLens: '透镜加速 :'
    },
    en: {
      title: 'Sector Dashboard',
      subtitle: 'DASHBOARD',
      waiting: 'Waiting for game',
      connected: 'Connected', preview: 'Replay · sample data',
      paused: 'Paused',
      offline: 'Offline',
      export: 'Export JSON',
      fullscreen: 'Fullscreen',
      exitFullscreen: 'Exit fullscreen',
      lastUpdate: 'Updated',
      lanHint: 'LAN {url}',
      offlineBanner: 'Offline — refresh stopped, last frame kept; updated {time}',
      offlineBannerUnknown: 'Offline — no snapshot received yet',
      refStale: 'Ref stale',
      computing: 'Computing',
      unsupportedBadge: 'Unsupported',
      unsupportedChart: 'This chart is not supported yet',
      noData: 'No data',
      waitingGame: 'Waiting for game data…',
      pageSwitchFail: 'Page switch failed: {msg}',
      exportDone: 'Exported {name}',
      exportEmpty: 'No snapshot to export yet',
      fullscreenFail: 'Fullscreen is unavailable',
      locked: 'Locked',
      justNow: 'just now',
      secAgo: '{n}s ago',
      minAgo: '{n}m ago',
      hourAgo: '{n}h ago',
      dayAgo: '{n}d ago',
      prodRate: 'Production',
      consRate: 'Consumption',
      refRate: 'Reference',
      prodTotal: 'Total produced',
      consTotal: 'Total consumed',
      importRate: 'Import rate',
      exportRate: 'Export rate',
      importStore: 'Import storage',
      exportStore: 'Export storage',
      storageCount: 'Stock',
      trashCount: 'Trash',
      prodRef: 'Prod/Ref', consRef: 'Use/Ref', importTotal: 'Total imported', exportTotal: 'Total exported',
      plotPending: 'Sampling', plotDisabled: 'History disabled', plotMissing: 'No history', detailPending: 'No breakdown yet', unavailable: 'Unavailable',
      noResearch: 'No active research', researchStopped: 'Research paused', grid: 'Game canvas', estimated: 'estimated',
      generation: 'Generation', consumption: 'Demand', discharging: 'Discharge', charging: 'Charging',
      shieldPower: 'Shield charge', accumulated: 'Stored energy', energyConsumption: 'Consumed',
      capacity: 'Capacity',
      sufficiency: 'Coverage',
      sail: 'Sails',
      node: 'Nodes',
      frame: 'Frames',
      shell: 'Shells',
      plannedSp: 'Planned SP',
      builtSp: 'Built SP',
      plannedCp: 'Planned CP',
      builtCp: 'Built CP',
      luminosity: 'Luminosity',
      progress: 'Progress',
      remain: 'Remaining',
      uploadRate: 'Upload',
      total: 'Total',
      facilities: 'Facilities',
      ships: 'Ships',
      vessels: 'Vessels',
      trains: 'Trains',
      throughput: 'Throughput',
      veins: 'Veins',
      reserve: 'Reserve',
      coord: 'Coord',
      mining: 'Mining',
      buried: 'Buried',
      shieldEnergy: 'Shield energy',
      shieldMax: 'Shield max',
      damageBlocked: 'Damage blocked',
      coverage: 'Coverage',
      fillRate: 'Fill rate',
      flow: 'Flow',
      limit: 'Limit',
      period: 'Period',
      pass: 'Pass',
      fail: 'Fail',
      working: 'Working',
      idle: 'Idle',
      state: 'State',
      sec: 's',
      whStorage: 'Storage', whLogistics: 'Logistics', whPath: 'Conveyor', whPlayer: 'Icarus', whOther: 'Other',
      structurePoints: 'Structure', cellPoints: 'Cells', powerRequire: 'Requested',
      maxPower: 'Max generation', luminosityCoef: 'Luminosity', sufficiencyRate: 'Supply', powerRatio: 'Supply',
      swarmGen: 'Swarm generation', shellGen: 'Shell generation', dfhCut: 'Dark Fog cut',
      sailCount: 'Sail count', nodeCount: 'Node count', frameCount: 'Frame count', shellCount: 'Shell count',
      builtSp: 'Structure built', remainSp: 'Structure pending', builtCp: 'Cells built', remainCp: 'Cells pending',
      resourceTotal: 'ALL', resourceExplore: 'Universe exploration level ', resourceLoading: 'Loading {n} stars',
      drones: 'Drones', carriers: 'Carriers',
      noLogistics: 'No logistics records', utilization: 'Utilization', workingTotal: 'Working / total',
      shieldUnavailable: 'No planetary shield', shieldInactive: 'No active planetary shield',
      shieldUnavailableLong: 'This planet has no planetary shield; its generators or power may have been destroyed',
      durability: 'Durability', fillDegree: 'Fill', coveryDegree: 'Coverage',
      fillCoverage: 'Global fill/defense coverage', fillCoverageSpaced: 'Global fill / defense coverage',
      currentEnergy: 'Current energy', energyPoolMax: 'Energy pool',
      veinDepleted: 'Vein depleted', totalReserve: 'Total reserve', minReserve: 'Min reserve', overLimit: 'Over limit',
      lostSignal: 'Building signal lost', flowPerMinute: 'Flow per minute', targetCondition: 'Target condition',
      targetConditionColon: 'Target condition :', targetFlowLabel: 'Target flow', satisfied: 'Satisfied', notSatisfied: 'Not satisfied',
      storageEmpty: 'No items stored', buffSpeed: 'Speedup :', buffProductive: 'Productive :', buffLens: 'Lens speedup :'
    }
  };

  /* ------------------------------------------------------------- 小工具 --- */
  function t(key, vars) {
    var table = DICT[S.lang] || DICT.zh;
    var text = table[key];
    if (text == null) text = DICT.zh[key] != null ? DICT.zh[key] : key;
    if (!vars) return text;
    return String(text).replace(/\{(\w+)\}/g, function (match, name) {
      return vars[name] != null ? String(vars[name]) : match;
    });
  }

  function h(tag, cls, text) {
    var el = document.createElement(tag);
    if (cls) el.className = cls;
    if (text != null) el.textContent = String(text);
    return el;
  }

  function asArray(value) {
    return Array.isArray(value) ? value : [];
  }

  function num(value) {
    var n = Number(value);
    return isFinite(n) ? n : 0;
  }

  function hasNum(value) {
    if (value === null || value === undefined || value === '') return false;
    return isFinite(Number(value));
  }

  function clamp(value, lo, hi) {
    return value < lo ? lo : (value > hi ? hi : value);
  }

  function clamp01(value) {
    return clamp(num(value), 0, 1);
  }

  function trimZeros(text) {
    if (text.indexOf('.') < 0) return text;
    return text.replace(/0+$/, '').replace(/\.$/, '');
  }

  var KMG_UNITS = ['', 'k', 'M', 'G', 'T', 'P', 'E'];

  /** 游戏 KMG 数字格式：< 10000 千分位原样；否则 k/M/G/T/P/E 保留 3 位有效数字。 */
  function fmtNumber(value) {
    if (!hasNum(value)) return '--';
    var n = Number(value);
    var sign = n < 0 ? '-' : '';
    n = Math.abs(n);
    if (n < 10000) {
      if (n < 100 && Math.abs(n - Math.round(n)) > 0.005) return sign + trimZeros(n.toFixed(2));
      return sign + Math.round(n).toLocaleString('en-US');
    }
    var index = 0;
    var scaled = n;
    while (scaled >= 1000 && index < KMG_UNITS.length - 1) {
      scaled /= 1000;
      index += 1;
    }
    var digits = scaled >= 100 ? 0 : (scaled >= 10 ? 1 : 2);
    var text = scaled.toFixed(digits);
    if (Number(text) >= 1000 && index < KMG_UNITS.length - 1) {
      index += 1;
      text = (Number(text) / 1000).toFixed(2);
    }
    return sign + text + KMG_UNITS[index];
  }

  function fmtPct(value) {
    if (!hasNum(value)) return '--';
    var n = Number(value) * 100;
    var digits = Math.abs(n) < 10 ? 1 : 0;
    return trimZeros(n.toFixed(digits)) + '%';
  }

  function fmtMMSS(value) {
    if (!hasNum(value)) return '--';
    var total = Math.max(0, Math.round(Number(value)));
    function pad(n) { return (n < 10 ? '0' : '') + n; }
    if (total >= 3600) {
      return Math.floor(total / 3600) + ':' + pad(Math.floor((total % 3600) / 60)) + ':' + pad(total % 60);
    }
    return pad(Math.floor(total / 60)) + ':' + pad(total % 60);
  }

  function pad2(n) {
    return (n < 10 ? '0' : '') + n;
  }

  function stamp() {
    var d = new Date();
    return String(d.getFullYear()) + pad2(d.getMonth() + 1) + pad2(d.getDate()) +
      '-' + pad2(d.getHours()) + pad2(d.getMinutes()) + pad2(d.getSeconds());
  }

  function absTime(ms) {
    var d = new Date(ms);
    return d.getFullYear() + '-' + pad2(d.getMonth() + 1) + '-' + pad2(d.getDate()) + ' ' +
      pad2(d.getHours()) + ':' + pad2(d.getMinutes()) + ':' + pad2(d.getSeconds());
  }

  function parseTime(text) {
    if (!text) return null;
    var date = new Date(text);
    return isNaN(date.getTime()) ? null : date;
  }

  function relTime(ms) {
    if (!ms) return '--';
    var diff = Date.now() - ms;
    if (diff < 0) diff = 0;
    var sec = Math.floor(diff / 1000);
    if (sec < 2) return t('justNow');
    if (sec < 60) return t('secAgo', { n: sec });
    var min = Math.floor(sec / 60);
    if (min < 60) return t('minAgo', { n: min });
    var hour = Math.floor(min / 60);
    if (hour < 24) return t('hourAgo', { n: hour });
    return t('dayAgo', { n: Math.floor(hour / 24) });
  }

  /* ------------------------------------------------------------- 状态 --- */
  var S = {
    lang: 'zh',
    grid: { x: 12, y: 7 },
    stack: false,
    layoutKey: '',
    boardW: 0,
    boardH: 0,
    native: false,
    scale: 1,
    tabKey: '',
    scrollKey: '',
    session: '',
    pageId: null,
    renderedPage: null,
    pages: [],
    snapshot: null,
    sampledAt: 0,
    lastSuccessAt: 0,
    offline: false,
    lastError: '',
    seq: 0,
    inFlight: false,
    abort: null,
    pollTimer: 0,
    cardNodes: new Map(),
    iconFail: {},
    toastTimer: 0,
    resizeTimer: 0
  };

  var els = {};

  function collectEls() {
    els.status = document.getElementById('status');
    els.statusText = document.getElementById('statusText');
    els.sampled = document.getElementById('sampled');
    els.sampledText = document.getElementById('sampledText');
    els.lanHint = document.getElementById('lanHint');
    els.btnExport = document.getElementById('btnExport');
    els.btnFull = document.getElementById('btnFull');
    els.offlineBar = document.getElementById('offlineBar');
    els.offlineText = document.getElementById('offlineText');
    els.tabs = document.getElementById('tabs');
    els.gridSize = document.getElementById('gridSize');
    els.viewport = document.getElementById('viewport');
    els.plane = document.getElementById('plane');
    els.stage = document.getElementById('stage');
    els.board = document.getElementById('board');
    els.toast = document.getElementById('toast');
  }

  /* --------------------------------------------------------- 图标/字形 --- */
  var SVGNS = 'http://www.w3.org/2000/svg';

  var GLYPHS = {
    cube: '<path d="M12 2.7 20.3 7.3v9.4L12 21.3 3.7 16.7V7.3z"/><path d="M3.7 7.3 12 12l8.3-4.7"/><path d="M12 12v9.3"/>',
    tech: '<path d="M9.5 2.8h5"/><path d="M10.5 2.8v5.4L5.6 17a2.6 2.6 0 0 0 2.2 3.9h8.4a2.6 2.6 0 0 0 2.2-3.9l-4.9-8.8V2.8"/><path d="M7.6 14.4h8.8"/>',
    bolt: '<path d="M13.2 2.5 4.6 13.7h5.5l-1.1 7.8 8.8-11.4h-5.5z"/>',
    dyson: '<circle cx="12" cy="12" r="4.1"/><ellipse cx="12" cy="12" rx="10" ry="3.8" transform="rotate(-28 12 12)"/><ellipse cx="12" cy="12" rx="9.2" ry="3" opacity=".55" transform="rotate(36 12 12)"/>',
    ore: '<path d="M2.8 19.6h18.4"/><path d="M5.2 19.6 11 7.4l3.2 5.6 2-3 3.6 9.6"/>',
    mountain: '<path d="M2.8 19.6h18.4"/><path d="M4.4 19.6 10.2 9l3 4.6 2.2-3.2 3.8 9.2"/>',
    box: '<path d="M4 8.4 12 4l8 4.4v7.2L12 20l-8-4.4z"/><path d="M4 8.4 12 12.8l8-4.4"/><path d="M12 12.8V20"/>',
    alert: '<path d="M12 3.4 21 19.6H3z"/><path d="M12 9.2v4.8"/><circle cx="12" cy="17" r=".95" fill="currentColor" stroke="none"/>',
    pulse: '<path d="M2.6 12h3.9l2.2-6.2 3.7 12.6 2.3-6.4h6.7"/>',
    gear: '<circle cx="12" cy="12" r="3.2"/><path d="M12 2.6v2.5M12 18.9v2.5M2.6 12h2.5M18.9 12h2.5M5.4 5.4l1.8 1.8M16.8 16.8l1.8 1.8M18.6 5.4l-1.8 1.8M7.2 16.8l-1.8 1.8"/>',
    arrows: '<path d="M3.4 8.6h13.2M13 5.2l3.4 3.4-3.4 3.4"/><path d="M20.6 15.4H7.4M11 12l-3.6 3.4L11 18.8"/>',
    shield: '<path d="M12 2.8 19.4 5.6v6.1c0 4.2-2.9 7.7-7.4 9.4-4.5-1.7-7.4-5.2-7.4-9.4V5.6z"/><path d="M12 8.2v5.6"/>',
    hex: '<path d="M12 2.8 20 7.4v9.2L12 21.2 4 16.6V7.4z"/><circle cx="12" cy="12" r="2.6"/>',
    lock: '<path d="M7.5 10.5V8a4.5 4.5 0 0 1 9 0v2.5"/><rect x="5.5" y="10.5" width="13" height="9.4" rx="1.8"/>'
  };

  function svgIcon(paths) {
    var svg = document.createElementNS(SVGNS, 'svg');
    svg.setAttribute('viewBox', '0 0 24 24');
    svg.setAttribute('fill', 'none');
    svg.setAttribute('stroke', 'currentColor');
    svg.setAttribute('stroke-width', '1.5');
    svg.setAttribute('stroke-linecap', 'round');
    svg.setAttribute('stroke-linejoin', 'round');
    svg.setAttribute('aria-hidden', 'true');
    svg.innerHTML = paths;
    return svg;
  }

  function glyphKind(ref, type) {
    var text = String(ref == null ? '' : ref).toLowerCase();
    var path = '';
    if (text.indexOf('item:') === 0) {
      path = 'cube';
    } else if (text.indexOf('tech:') === 0) {
      path = 'tech';
    } else if (text.indexOf('type:') === 0) {
      var name = text.slice(5);
      if (/dyson/.test(name)) path = 'dyson';
      else if (/resource|vein|mining/.test(name)) path = 'ore';
      else if (/storage|stack/.test(name)) path = 'box';
      else if (/warning|alert/.test(name)) path = 'alert';
      else if (/monitor|flow/.test(name)) path = 'pulse';
      else if (/producer|factory|assembler/.test(name)) path = 'gear';
      else if (/logistic|transport/.test(name)) path = 'arrows';
      else if (/shield|field/.test(name)) path = 'shield';
      else if (/research|tech/.test(name)) path = 'tech';
      else if (/power|energy|astro/.test(name)) path = 'bolt';
      else path = 'hex';
    }
    if (!path) {
      var byType = {
        itemProduction: 'cube',
        power: 'bolt',
        tech: 'tech',
        dyson: 'dyson',
        storage: 'box',
        transport: 'arrows',
        resource: 'ore',
        veinGroup: 'mountain',
        atField: 'shield',
        singleMonitor: 'pulse',
        singleProducer: 'gear',
        singleStorage: 'box',
        warning: 'alert'
      };
      path = byType[type] || 'hex';
    }
    return path;
  }

  function glyphNode(ref, type) {
    return svgIcon(GLYPHS[glyphKind(ref, type)] || GLYPHS.hex);
  }

  function iconUnavailable(ref) {
    var record = S.iconFail[ref];
    if (!record) return false;
    if (record.tries >= ICON_MAX_TRIES) return true;
    return (Date.now() - record.at) < ICON_RETRY_MS;
  }

  function iconNode(ref, type) {
    var wrap = h('div', 'ico');
    if (ref && !iconUnavailable(ref)) {
      var img = document.createElement('img');
      img.alt = '';
      img.decoding = 'async';
      img.addEventListener('error', function () {
        var previous = S.iconFail[ref];
        S.iconFail[ref] = { at: Date.now(), tries: (previous ? previous.tries : 0) + 1 };
        if (img.parentNode === wrap) {
          wrap.removeChild(img);
          wrap.appendChild(glyphNode(ref, type));
        }
      }, { once: true });
      img.addEventListener('load', function () {
        // 真实 MOD 的图标可能第一次 404（还没解码好），加载成功就清掉失败记录
        if (S.iconFail[ref]) delete S.iconFail[ref];
      }, { once: true });
      img.src = localAsset('/api/v1/icon?ref=' + encodeURIComponent(ref));
      wrap.appendChild(img);
    } else {
      wrap.appendChild(glyphNode(ref, type));
    }
    return wrap;
  }

  function lockNode() {
    var span = h('span', 'lock');
    span.title = t('locked');
    span.appendChild(svgIcon(GLYPHS.lock));
    return span;
  }

  /* ------------------------------------------------------- 通用小构件 --- */
  function cell(label, text, opts) {
    opts = opts || {};
    var box = h('div', 'mc');
    box.appendChild(h('span', 'ml', label));
    var value = h('span', 'mv' + (opts.cls ? ' ' + opts.cls : '') + (opts.small ? ' sm' : ''));
    value.appendChild(document.createTextNode(text));
    if (opts.unit) value.appendChild(h('i', 'u', opts.unit));
    box.title = label + ' ' + text + (opts.unit ? ' ' + opts.unit : '');
    box.appendChild(value);
    return box;
  }

  function cellNum(label, value, opts) {
    return cell(label, fmtNumber(value), opts);
  }

  function barNode(ratio, cls) {
    var bar = h('div', 'bar' + (cls ? ' ' + cls : ''));
    var fill = document.createElement('i');
    fill.style.width = (clamp(num(ratio), 0, 1) * 100).toFixed(1) + '%';
    bar.appendChild(fill);
    return bar;
  }

  function rowsNode(rows, cls) {
    var box = h('div', 'rows' + (cls ? ' ' + cls : ''));
    rows.forEach(function (row) {
      var line = h('div', 'row');
      line.appendChild(h('span', 'rn', row.name));
      line.appendChild(h('span', 'rv' + (row.cls ? ' ' + row.cls : ''), row.value));
      box.appendChild(line);
    });
    return box;
  }

  function ringNode(ratio, text) {
    var radius = 40;
    var circumference = 2 * Math.PI * radius;
    var pct = clamp(num(ratio), 0, 1);
    var svg = document.createElementNS(SVGNS, 'svg');
    svg.setAttribute('viewBox', '0 0 100 100');
    svg.setAttribute('class', 'ring');
    var track = document.createElementNS(SVGNS, 'circle');
    track.setAttribute('cx', '50');
    track.setAttribute('cy', '50');
    track.setAttribute('r', String(radius));
    track.setAttribute('fill', 'none');
    track.setAttribute('stroke-width', '8');
    track.setAttribute('class', 'ring-track');
    svg.appendChild(track);
    var arc = document.createElementNS(SVGNS, 'circle');
    arc.setAttribute('cx', '50');
    arc.setAttribute('cy', '50');
    arc.setAttribute('r', String(radius));
    arc.setAttribute('fill', 'none');
    arc.setAttribute('stroke', 'currentColor');
    arc.setAttribute('stroke-width', '8');
    arc.setAttribute('stroke-linecap', 'round');
    arc.setAttribute('transform', 'rotate(-90 50 50)');
    arc.setAttribute('stroke-dasharray', (circumference * pct).toFixed(2) + ' ' + circumference.toFixed(2));
    svg.appendChild(arc);
    var label = document.createElementNS(SVGNS, 'text');
    label.setAttribute('x', '50');
    label.setAttribute('y', '57');
    label.setAttribute('text-anchor', 'middle');
    label.textContent = text;
    svg.appendChild(label);
    return svg;
  }

  // Old sample grids also use a fixed midline, not stacked bars.
  function histNode(history) {
    if (!history) return null;
    var prod = asArray(history.product), cons = asArray(history.consume);
    if (!prod.length || prod.length !== cons.length) return null;
    var box = h('div', 'hist');
    var scale = Math.max.apply(null, [1, num(history.peak)].concat(prod, cons));
    for (var i = 0; i < Math.min(prod.length, MAX_HIST_BARS); i++) {
      var bar = h('div', 'hb');
      var positive = h('i', 's-prod'), negative = h('i', 's-cons');
      positive.style.height = (num(prod[i]) * 50 / scale) + '%';
      negative.style.height = (num(cons[i]) * 50 / scale) + '%';
      bar.appendChild(positive); bar.appendChild(negative); box.appendChild(bar);
    }
    return box;
  }

  function ratioText(value) {
    if (value == null) return null;
    if (typeof value === 'number') return fmtPct(value);
    if (typeof value === 'string') return value;
    if (typeof value === 'object') {
      var working = hasNum(value.working) ? num(value.working) : num(value.used != null ? value.used : value.active);
      var total = hasNum(value.total) ? num(value.total) : num(value.capacity != null ? value.capacity : value.max);
      if (total > 0) {
        return fmtNumber(working) + '/' + fmtNumber(total);
      }
      if (value.ratio != null) return fmtPct(value.ratio);
      if (value.percent != null) return fmtPct(value.percent);
    }
    return null;
  }

  /* ----------------------------------------------------------- 渲染器 --- */
  var RENDER = {};

  /* 1. 物品生产统计 */
  RENDER.itemProduction = function (card, ctx) {
    var d = card.data || {};
    var isTotal = d.isTotal === true || Number(d.timeLevel) === 5;
    var pending = d.refState === 'pending';
    var valueUnit = typeof d.valueUnit === 'string' ? d.valueUnit : (isTotal ? '' : '/ min');
    var refUnit = pending ? '' : (typeof d.refUnit === 'string' ? d.refUnit : ' / min');
    function numText(text, value) { return text != null && text !== '' ? String(text) : fmtNumber(value); }
    var cells = [
      cell(isTotal ? t('prodTotal') : t('prodRate'), numText(d.prodText, d.production), { cls: 'prod', unit: valueUnit }),
      cell(isTotal ? t('consTotal') : t('consRate'), numText(d.consText, d.consumption), { cls: 'cons', unit: valueUnit }),
      cell(t('refRate'), pending ? '--' : numText(d.refProdText, d.refProduction), { cls: 'ref', unit: refUnit }),
      cell(t('refRate'), pending ? '--' : numText(d.refConsText, d.refConsumption), { cls: 'ref', unit: refUnit }),
      cell(t('importStore'), numText(d.importStoreText, d.importStorage)),
      cell(t('exportStore'), numText(d.exportStoreText, d.exportStorage)),
      cell(t('storageCount'), numText(d.storageText, d.storage)),
      cell(t('trashCount'), numText(d.trashText, d.trash), { cls: num(d.trash) > 0 ? 'warn' : '' }),
      cell(t('importRate'), numText(d.importText, d.importRate), { unit: '/ min' }),
      cell(t('exportRate'), numText(d.exportText, d.exportRate), { unit: '/ min' })
    ];
    return {
      icon: card.icon,
      subtitle: d.itemName,
      cells: cells,
      hist: histNode(d.history)
    };
  };

  /* 2. 电力统计 */
  RENDER.power = function (card) {
    var d = card.data || {};
    var unit = d.powerUnit || 'W';
    function numText(text, value) { return text != null && text !== '' ? String(text) : fmtNumber(value); }
    var cells = [
      cell(t('generation'), numText(d.generationText, d.generation), { cls: 'prod', unit: unit }),
      cell(t('consumption'), numText(d.consumptionText, d.consumption), { cls: 'cons', unit: unit }),
      cell(t('discharging'), numText(d.dischargingText, d.discharging), { cls: num(d.discharging) > 0 ? 'prod' : '', unit: unit }),
      cell(t('charging'), numText(d.chargingText, d.charging), { unit: unit }),
      cell(t('shieldPower'), numText(d.shieldPowerText, d.shieldPower), { unit: unit }),
      cell(t('accumulated'), numText(d.accumulatedText, d.accumulated), { unit: d.energyUnit || 'J' }),
      cell(t('energyConsumption'), numText(d.energyConsumptionText, d.energyConsumption), { unit: d.energyUnit || 'J' }),
      cell(t('capacity'), numText(d.capacityText, d.capacity), { unit: unit }),
      cell(t('sufficiency'), fmtPct(d.sufficiency), { cls: num(d.sufficiency) >= 1 ? 'ok' : 'warn' })
    ];
    var ring = null;
    if (hasNum(d.sufficiency)) ring = { ratio: num(d.sufficiency), text: fmtPct(d.sufficiency) };
    return { icon: card.icon, cells: cells, ring: ring };
  };

  /* 3. 科技研究 */
  RENDER.tech = function (card, ctx) {
    var d = card.data || {};
    var pct = clamp01(d.progress);
    var compact = ctx && (ctx.vTier === 'xs' || ctx.vTier === 'sm');
    var node = h('div', 'tech');
    if (d.techName) node.appendChild(h('div', 'tech-name', d.techName));
    node.appendChild(barNode(pct, 'prod'));
    var rows = [];
    // 进度条已经表达百分比，紧凑卡片里不再重复一行
    if (!compact) rows.push({ name: t('progress'), value: fmtPct(pct), cls: 'prod' });
    if (hasNum(d.remainSeconds)) rows.push({ name: t('remain'), value: d.remainText || fmtMMSS(d.remainSeconds) });
    var hashText = d.speedText != null && d.speedText !== '' ? String(d.speedText) : fmtNumber(d.speed != null ? d.speed : d.hashRate);
    if (hasNum(d.speed) || hasNum(d.hashRate)) rows.push({ name: t('uploadRate'), value: hashText + ' Hash/s', cls: 'prod' });
    node.appendChild(rowsNode(rows));
    return { icon: card.icon, node: node };
  };

  /* 4. 戴森球 */
  RENDER.dyson = function (card) {
    var d = card.data || {};
    var unit = d.unit || 'W';
    var generated = num(d.swarmPower) + num(d.cellPower);
    if (!generated && hasNum(d.structurePower)) generated = num(d.structurePower);
    var cells = [
      cellNum(t('generation'), generated, { cls: 'prod', unit: unit }),
      cellNum(t('sail'), d.sailCount),
      cellNum(t('node'), d.nodeCount),
      cellNum(t('frame'), d.frameCount),
      cellNum(t('shell'), d.shellCount),
      cellNum(t('plannedSp'), d.plannedSp),
      cellNum(t('builtSp'), d.constructedSp),
      cellNum(t('plannedCp'), d.plannedCp),
      cellNum(t('builtCp'), d.constructedCp),
      cell(t('luminosity'), fmtNumber(d.luminosity), {}),
      cell(t('sufficiency'), fmtPct(d.sufficiency), { cls: num(d.sufficiency) >= 1 ? 'ok' : 'warn' })
    ];
    return { icon: card.icon, cells: cells };
  };

  /* 5. 仓储统计 */
  RENDER.storage = function (card) {
    var d = card.data || {};
    var capacity = num(d.capacity);
    var total = hasNum(d.totalCount) ? num(d.totalCount) : num(d.itemCount);
    if (!hasNum(d.totalCount) && !hasNum(d.itemCount)) total = asArray(d.items).reduce(function (a, it) { return a + num(it.count != null ? it.count : it.total); }, 0);
    var list = asArray(d.items).slice(0, 4).map(function (item) {
      return {
        name: item.itemName || item.name || ('#' + (item.itemId != null ? item.itemId : '?')),
        value: fmtNumber(item.count != null ? item.count : item.total)
      };
    });
    return {
      icon: card.icon,
      subtitle: d.itemName,
      cells: [
        cell(t('total'), d.totalText || fmtNumber(total), { cls: 'prod' }),
        cellNum(t('capacity'), capacity),
        cellNum(t('facilities'), d.facilities)
      ],
      bar: capacity > 0 ? barNode(total / capacity) : null,
      list: list
    };
  };

  /* 6. 物流吞吐 */
  RENDER.transport = function (card) {
    var d = card.data || {};
    var source = asArray(d.rows || d.items);
    var total = 0;
    var list = source.map(function (row) {
      var rate = hasNum(row.throughput) ? num(row.throughput) : (hasNum(row.rate) ? num(row.rate) : (hasNum(row.count) ? num(row.count) : num(row.value)));
      total += rate;
      return {
        name: row.itemName || row.name || ('#' + (row.itemId != null ? row.itemId : '?')),
        value: fmtNumber(rate) + ' / min'
      };
    });
    var cells = [cellNum(t('throughput'), total, { cls: 'prod', unit: '/ min' })];
    [['ships', t('ships')], ['drones', t('drones')], ['carriers', t('carriers')]].forEach(function (pair) {
      var text = ratioText(d[pair[0]]);
      if (text) cells.push(cell(pair[1], text, {}));
    });
    return { icon: card.icon, cells: cells, list: list };
  };

  /* 7. 资源统计 */
  RENDER.resource = function (card) {
    var d = card.data || {};
    var source = asArray(d.rows || d.items);
    var veins = 0;
    var reserve = 0;
    var list = source.map(function (row) {
      var count = num(row.count);
      var value = num(row.value);
      veins += count;
      reserve += value;
      var text;
      if (row.type === 'vein') text = fmtNumber(count) + ' · ' + fmtNumber(value);
      else if (value > 0) text = fmtNumber(count) + ' · ' + fmtNumber(value);
      else text = fmtNumber(count);
      return {
        name: row.name || row.itemName || ('#' + (row.protoId != null ? row.protoId : '?')),
        value: text,
        cls: row.type === 'oil' ? 'warn' : (row.type === 'gas' ? 'cons' : '')
      };
    });
    return {
      icon: card.icon,
      cells: [cellNum(t('veins'), veins), cellNum(t('reserve'), reserve)],
      list: list
    };
  };

  /* 8. 矿脉组 */
  RENDER.veinGroup = function (card) {
    var d = card.data || {};
    var source = asArray(d.rows || d.items);
    var totals = [0, 0, 0];
    var list = source.map(function (row) {
      var name = row.name;
      if (!name && row.x != null && row.y != null) name = t('coord') + ' (' + row.x + ', ' + row.y + ')';
      if (!name) name = '#' + (row.id != null ? row.id : '?');
      var count = hasNum(row.amount) ? num(row.amount) : num(row.count);
      var mining = hasNum(row.collecting) ? num(row.collecting) : (hasNum(row.miningCount) ? num(row.miningCount) : num(row.mining));
      var buried = num(row.buried);
      totals[0] += count;
      totals[1] += mining;
      totals[2] += buried;
      return { name: name, value: [fmtNumber(count), fmtNumber(mining), fmtNumber(buried)].join(' / ') };
    });
    return {
      icon: card.icon,
      subtitle: d.veinName,
      cells: [
        cellNum(t('veins'), totals[0]),
        cellNum(t('mining'), totals[1]),
        cellNum(t('buried'), totals[2])
      ],
      list: list
    };
  };

  /* 9. 行星护盾（力场） */
  RENDER.atField = function (card) {
    var d = card.data || {};
    var current = hasNum(d.shieldEnergy) ? num(d.shieldEnergy)
      : (hasNum(d.energy) ? num(d.energy) : num(d.current));
    var max = hasNum(d.shieldEnergyMax) ? num(d.shieldEnergyMax)
      : (hasNum(d.energyMax) ? num(d.energyMax) : (hasNum(d.maxEnergy) ? num(d.maxEnergy) : num(d.capacity)));
    var unit = d.unit || 'J';
    var cells = [
      cellNum(t('shieldEnergy'), current, { cls: 'prod', unit: unit }),
      cellNum(t('shieldMax'), max, { unit: unit }),
      cellNum(t('damageBlocked'), d.damageBlocked != null ? d.damageBlocked : d.damageBlock),
      cell(t('coverage'), fmtPct(d.coverage != null ? d.coverage : d.coveryRatio), {}),
      cell(t('fillRate'), fmtPct(d.fillRate != null ? d.fillRate : (d.fillRatio != null ? d.fillRatio : d.fill)), {})
    ];
    return { icon: card.icon, cells: cells, bar: max > 0 ? barNode(current / max) : null };
  };

  /* 10. 单点监控 */
  RENDER.singleMonitor = function (card) {
    var d = card.data || {};
    var pass = null;
    if (d.pass != null) pass = !!d.pass;
    else if (d.passed != null) pass = !!d.passed;
    else if (d.success != null) pass = !!d.success;
    var unit = d.unit || '/ min';
    var cells = [
      cellNum(t('flow'), d.value != null ? d.value : d.flow, { cls: 'prod', unit: unit }),
      cellNum(t('limit'), d.max != null ? d.max : (d.limit != null ? d.limit : d.targetCargoBytes), { unit: unit }),
      cell(t('period'), hasNum(d.period) ? fmtNumber(d.period) + ' ' + t('sec') : (hasNum(d.periodSeconds) ? fmtNumber(d.periodSeconds) + ' ' + t('sec') : '--'), {}),
      cell(t('state'), pass === null ? '--' : t(pass ? 'pass' : 'fail'),
        { cls: pass ? 'ok' : (pass === null ? '' : 'err'), small: true })
    ];
    return { icon: card.icon, subtitle: d.name || d.cargoItemName, cells: cells };
  };

  /* 11. 单点生产 */
  RENDER.singleProducer = function (card) {
    var d = card.data || {};
    var working = d.working != null ? !!d.working : null;
    var pct = clamp01(d.progress);
    var list = asArray(d.products || d.outputs || d.items).slice(0, 4).map(function (item) {
      return {
        name: item.itemName || item.name || ('#' + (item.itemId != null ? item.itemId : '?')),
        value: fmtNumber(item.count != null ? item.count : item.amount)
      };
    });
    return {
      icon: card.icon,
      subtitle: d.deviceName || d.producerName || d.name,
      cells: [
        cell(t('state'), working === null ? '--' : t(working ? 'working' : 'idle'),
          { cls: working ? 'ok' : '', small: true }),
        cell(t('progress'), fmtPct(pct), { cls: 'prod' })
      ],
      bar: barNode(pct, working ? 'prod' : 'warn'),
      list: list
    };
  };

  /* 12. 单点仓储 */
  RENDER.singleStorage = function (card) {
    var d = card.data || {};
    var capacity = num(d.capacity);
    var total = hasNum(d.totalCount) ? num(d.totalCount) : num(d.itemCount);
    if (!hasNum(d.totalCount) && !hasNum(d.itemCount)) total = asArray(d.items).reduce(function (a, it) { return a + num(it.count != null ? it.count : it.total); }, 0);
    var list = asArray(d.items).slice(0, 4).map(function (item) {
      return {
        name: item.itemName || item.name || ('#' + (item.itemId != null ? item.itemId : '?')),
        value: fmtNumber(item.count != null ? item.count : item.total)
      };
    });
    return {
      icon: card.icon,
      cells: [cell(t('total'), d.totalText != null ? String(d.totalText) : fmtNumber(total), { cls: 'prod' }), cellNum(t('capacity'), capacity)],
      bar: capacity > 0 ? barNode(total / capacity) : null,
      list: list
    };
  };

  /* 13. 警报 / 其它 */
  RENDER.warning = function (card) {
    return { icon: card.icon, unsupported: true, note: card.note };
  };

  /* ----------------------------------------------------------- 卡片构建 --- */
  function pctOf(value, total) {
    return (num(value) / (total || 1) * 100).toFixed(4) + '%';
  }

  function setCardBox(el, pos) {
    if (S.native) {
      ['x', 'y', 'w', 'h'].forEach(function (key) {
        el.style.setProperty('--' + key, (DashboardCharts.units(pos[key]) * S.scale) + 'px');
      });
      return;
    }
    var gx = S.grid.x || 12;
    var gy = S.grid.y || 7;
    el.style.setProperty('--x', pctOf(pos.x, gx));
    el.style.setProperty('--y', pctOf(pos.y, gy));
    el.style.setProperty('--w', pctOf(pos.w, gx));
    el.style.setProperty('--h', pctOf(pos.h, gy));
  }

  function metricGrid(cells, ctx, hasHist) {
    var count = cells.length;
    var iconW = (ctx.vTier === 'xs' ? 2.2 : 2.6) * ctx.basePx;
    var histW = hasHist && ctx.vTier !== 'lg' ? ctx.cardW * 0.20 : 0;
    var avail = Math.max(ctx.cardW - iconW - histW - 2.0 * ctx.basePx, 2 * ctx.basePx);
    var minCol = 3.2 * ctx.basePx;
    var maxCols = Math.max(1, Math.min(4, Math.floor(avail / minCol)));
    var rowsMax = ctx.ch >= 11 ? 3 : 2;
    if (ctx.ch < 6) maxCols = Math.min(maxCols, 2);
    if (ctx.ch < 12) maxCols = Math.min(maxCols, 3);
    var cols = Math.min(maxCols, Math.max(1, count));
    if (count > cols * rowsMax) {
      cols = Math.min(maxCols, Math.ceil(count / rowsMax));
    }
    cols = Math.max(1, cols);
    var shown = Math.min(count, cols * rowsMax);
    var rows = Math.max(1, Math.ceil(shown / cols));
    var grid = h('div', 'metrics');
    grid.style.setProperty('--cols', String(cols));
    grid.style.setProperty('--rows', String(rows));
    for (var i = 0; i < shown; i += 1) grid.appendChild(cells[i]);
    return grid;
  }

  function badgesNode(card) {
    var data = card.data || {};
    var badges = [];
    if (card.state === 'unsupported') badges.push({ cls: 'gray', text: t('unsupportedBadge') });
    if (data.refState === 'stale') badges.push({ cls: 'warn', text: t('refStale') });
    if (card.state === 'pending' || data.refState === 'pending') badges.push({ cls: 'busy', text: t('computing') });
    if (!badges.length) return null;
    var box = h('span', 'badges');
    var seen = {};
    badges.forEach(function (badge) {
      if (seen[badge.text]) return;
      seen[badge.text] = true;
      box.appendChild(h('span', 'badge ' + badge.cls, badge.text));
    });
    return box;
  }

  /**
   * 从卡片在 board 上的真实像素尺寸推导排版档位。
   * 档位只看「这张卡有多大」，与 grid.x / grid.y 是 12 还是 152 无关，
   * 所以 12×7 样例和 152×80 真实数据都能自动排好。
   */
  function cardMetrics(pos) {
    var gx = S.grid.x || 12;
    var gy = S.grid.y || 7;
    var cardW;
    var cardH;
    if (S.stack) {
      cardW = S.stackCardW || 360;
      cardH = 0;
    } else {
      cardW = (S.boardW || 1200) * (num(pos.w) || 1) / gx;
      cardH = (S.boardH || 700) * (num(pos.h) || 1) / gy;
    }
    // 非原生卡型与旧版样例的通用排版。
    var basePx = S.stack ? 14 : clamp(Math.min(cardW * 0.056, cardH * 0.19), 7, 22);
    var cw = cardW / basePx;
    var ch = S.stack ? 12 : cardH / basePx;
    return {
      cardW: cardW,
      cardH: cardH,
      basePx: basePx,
      cw: cw,
      ch: ch,
      tier: (cw < 7.5 || cardW < 92) ? 'micro' : (cw < 12.2 ? 'narrow' : (cw < 20 ? 'normal' : 'wide')),
      vTier: S.stack ? 'md' : (ch < 6.4 ? 'xs' : (ch < 9.2 ? 'sm' : (ch < 13 ? 'md' : 'lg')))
    };
  }

  function buildCard(card, index) {
    var pos = card.pos || {};
    var size = cardMetrics(pos);
    var ctx = {
      cardW: size.cardW,
      cardH: size.cardH,
      basePx: size.basePx,
      cw: size.cw,
      ch: size.ch,
      tier: size.tier,
      vTier: size.vTier,
      stack: S.stack
    };
    var el = h('article', 'card');
    el.dataset.id = String(card.id == null ? '' : card.id);
    el.dataset.type = String(card.type || 'unknown');
    el.dataset.preset = String(card.presetIndex);
    el.style.fontSize = size.basePx + 'px';
    if (card.state === 'stale') el.classList.add('is-stale');
    if (!S.stack) setCardBox(el, pos);
    if (S.native) {
      try {
        var svg = DashboardCharts.draw(card, t, fmtNumber, fmtMMSS, null, !!(S.snapshot && S.snapshot.overhaul));
        if (svg) {
          el.classList.add('slot');
          el.style.setProperty('--shade', String(clamp(num(pos.y) / S.grid.y, 0, 1)));
          el.style.setProperty('--shape', svg.getAttribute('viewBox').split(' ').slice(2).join(' / '));
          el.style.setProperty('--head-part', String(1550 / svg.viewBox.baseVal.width));
          el.appendChild(svg);
          el.__chartSvg = svg;
          return el;
        }
      } catch (err) {
        if (window.console) console.warn('[dashboard] chart fallback:', card.id, err);
      }
    }
    var renderer = RENDER[card.type];
    var res = null;
    if (typeof renderer === 'function') {
      try {
        res = renderer(card, ctx);
      } catch (err) {
        if (window.console && console.warn) console.warn('[dashboard] renderer failed:', card.type, err);
        res = null;
      }
    }
    if (!res) res = { icon: card.icon, unsupported: true, note: card.note };

    el.classList.add('tier-' + size.tier, 'h-' + size.vTier);
    var unsupported = res.unsupported === true || card.state === 'unsupported';
    if (unsupported) el.classList.add('is-unsupported');
    var micro = size.tier === 'micro';
    var inner = h('div', 'card-inner');
    var head = h('header', 'card-head');
    if (micro) head.appendChild(iconNode(res.icon || card.icon, card.type));
    if (card.locked) head.appendChild(lockNode());
    var title = h('span', 'ct', card.name || String(card.id || ''));
    title.title = card.name || '';
    head.appendChild(title);
    if (res.subtitle && size.cw >= 13) head.appendChild(h('span', 'ct-sub', res.subtitle));
    var badges = badgesNode(card);
    if (badges && size.cw >= 13) head.appendChild(badges);
    inner.appendChild(head);

    var body = h('div', 'card-body');
    var cells = asArray(res.cells);
    if (unsupported) {
      var wrap = h('div', 'unsupported');
      wrap.appendChild(iconNode(res.icon || card.icon, card.type));
      var textBox = h('div', 'unsup-text');
      textBox.appendChild(h('div', 'unsup-title', t('unsupportedChart')));
      var note = card.note || res.note;
      if (note) textBox.appendChild(h('div', 'unsup-note', note));
      wrap.appendChild(textBox);
      body.appendChild(wrap);
    } else if (micro) {
      var microBox = h('div', 'cb-micro');
      for (var mi = 0; mi < Math.min(cells.length, 2); mi += 1) microBox.appendChild(cells[mi]);
      if (!cells.length && res.node) microBox.appendChild(res.node);
      body.appendChild(microBox);
    } else {
      var top = h('div', 'cb-top');
      top.appendChild(iconNode(res.icon || card.icon, card.type));
      if (res.node) top.appendChild(res.node);
      else if (cells.length) top.appendChild(metricGrid(cells, ctx, !!res.hist));
      if (res.ring && size.vTier !== 'xs' && size.cw >= 18) {
        top.appendChild(ringNode(res.ring.ratio, res.ring.text));
      }
      var histBottom = !!res.hist && size.vTier === 'lg' && !S.stack;
      if (res.hist && !histBottom) {
        res.hist.classList.add('side');
        top.appendChild(res.hist);
      }
      body.appendChild(top);
      if (res.bar && size.vTier !== 'xs') body.appendChild(res.bar);
      var list = asArray(res.list);
      if (list.length && size.ch >= 9) {
        body.classList.add('with-list');
        body.appendChild(rowsNode(list));
      }
      if (histBottom) {
        res.hist.classList.add('bottom');
        body.appendChild(res.hist);
      }
    }
    inner.appendChild(body);
    el.appendChild(inner);
    return el;
  }

  function cardSignature(card) {
    return [
      card.id, card.type, card.name, card.abbr, card.state, card.note, card.icon, card.locked,
      card.presetIndex, card.layout, card.depth,
      card.pos ? [card.pos.x, card.pos.y, card.pos.w, card.pos.h].join(',') : '',
      card.data ? JSON.stringify(card.data) : ''
    ].join('|');
  }

  // Structure that must stay fixed for an in-place SVG update. Values may change
  // every poll without touching this key; geometry, preset, name, icon and state may not.
  function cardStruct(card) {
    var p = card.pos || {};
    var d = card.data || {};
    var dp = card.displayParams || [];
    var variant = (d.valid === false ? 'invalid' : '') +
      (card.type === 'tech' ? (d.techId ? '|tech' : '|no-tech') + (d.speed === 0 ? '|stopped' : '|running') : '') +
      (card.type === 'power' ? '|g' + (dp[0] || 0) + '|l' + (dp[1] || 0) : '') +
      (card.type === 'storage' ? '|l' + (card.layout || 0) : '') +
      (card.type === 'dyson' ? '|p' + (dp[0] || 0) + ',' + (dp[1] || 0) +
        '|h' + (d.dysonHistory ? '1' : '0') + '|g' + (d.graph ? '1' : '0') : '') +
      (card.type === 'resource' ? '|m' + (d.mode || 0) + '|' + (d.observed ? '1' : '0') +
        '|' + ((d.detail && d.detail.kind) || '') + '|' + ((d.rows && d.rows.length) || 0) +
        '|' + (d.loading ? '1' : '0') : '') +
      (card.type === 'transport' ? '|i' + (d.isInterstellar ? 1 : 0) + '|m' + (dp[0] || 0) + '|w' + (dp[1] || 0) +
        '|r' + ((d.rows && d.rows.length) || 0) : '') +
      (card.type === 'atField' ? '|v' + (d.valid === false ? '0' : '1') + '|l' + (dp[0] || 0) : '') +
      (card.type === 'veinGroup' ? '|v' + (d.valid === true ? '1' : '0') + '|l' + (dp[0] || 0) +
        '|c' + (d.veinCount || 0) + '|h' + (d.hasHugeAmount ? '1' : '0') + '|i' + (d.infiniteResource ? '1' : '0') : '') +
      (card.type === 'singleProducer' ? '|v' + (d.valid === false ? '0' : '1') + '|t' + (d.producerType || 0) +
        '|b' + (d.buffMode || 0) + '|p' + ((d.products && d.products.length) || 0) +
        '|q' + ((d.requires && d.requires.length) || 0) : '') +
      (card.type === 'singleStorage' ? '|v' + (d.valid === false ? '0' : '1') + '|f' + (dp[0] || 0) +
        '|n' + ((d.items && d.items.length) || 0) : '') +
      (card.type === 'singleMonitor' ? '|v' + (d.valid === false ? '0' : '1') + '|l' + (d.logicState || 0) +
        '|m' + (dp[0] || 0) + '|s' + ((d.flowSeries && d.flowSeries.length) || 0) : '');
    return [S.layoutKey, card.id, card.type, card.presetIndex, card.layout, card.name,
      card.abbr, card.icon, card.locked, card.state, card.note, card.data ? 'd' : '0', variant,
      p.x, p.y, p.w, p.h].join('|');
  }

  /* ----------------------------------------------------------- 版面/渲染 --- */
  function px(value) { return value + 'px'; }

  function layout() {
    const g = S.grid;
    const native = g.x % 8 === 0 && g.y % 8 === 0;
    const stack = window.innerWidth < NARROW_MAX || window.innerHeight > window.innerWidth;
    const stage = els.stage, board = els.board, viewport = els.viewport, plane = els.plane;
    const sw = window.innerWidth, sh = window.innerHeight;
    const width = Math.max(g.x * 14.5, num(g.width)), height = Math.max(g.y * 14.5, num(g.height));
    const left = Math.max(0, num(g.left)), top = Math.max(0, num(g.top));
    const right = Math.max(0, num(g.right)), bottom = Math.max(0, num(g.bottom));
    const toolbar = clamp(Math.min(sh / (height+top+bottom), sw / (width+left+right)) * (top || 44), 35, 82);
    document.documentElement.style.setProperty('--toolbar', px(!stack && native ? toolbar : 42));
    S.stack = stack;
    S.native = native;
    stage.classList.toggle('stack', stack);
    board.classList.toggle('stack', stack);
    board.classList.toggle('game-grid', native && !stack);
    const availW = stage.clientWidth, availH = stage.clientHeight;
    const viewKey = [S.session, S.pageId, native, stack, availW, availH, JSON.stringify(g)].join('|');
    if (stack) {
      viewport.style.cssText = ''; plane.style.cssText = ''; board.style.cssText = '';
      stage.style.removeProperty('--gutter');
      S.stackCardW = Math.max(200, (availW-20) / (availW >= 660 ? 2 : 1));
      S.boardW = availW; S.boardH = 0; S.scale = 1;
    } else {
      // Only the game rectangle determines the scale. Outlying cards can be
      // scrolled into view without enlarging the grid, even with negative positions.
      const scale = native ? Math.min(availW/(width+left+right),availH/(height+bottom))
        : Math.min((availW-16)/g.x,(availH-12)/g.y);
      S.scale = Math.max(.001, scale);
      const unit = native ? 14.5 : 1;
      const vw = native ? width : g.x, vh = native ? height : g.y;
      S.boardW = g.x*unit*S.scale; S.boardH = g.y*unit*S.scale;
      const ox = native ? (hasNum(g.originX)?num(g.originX):Math.round((width-g.x*unit)/2)) : 0;
      const oy = native ? (hasNum(g.originY)?num(g.originY):Math.round((height-g.y*unit)/2)) : 0;
      let x0 = 0, y0 = 0, x1 = vw, y1 = vh;
      if (native) asArray(S.snapshot && S.snapshot.cards).forEach(function (card) {
        const pos = card.pos || {}, ui = DashboardCharts.units;
        const x = ox+ui(pos.x), y = oy+ui(pos.y);
        x0 = Math.min(x0,x); y0 = Math.min(y0,y);
        x1 = Math.max(x1,x+ui(pos.w)); y1 = Math.max(y1,y+ui(pos.h));
      });
      const gutter = native ? (availW-(vw+left+right)*S.scale)/2+left*S.scale : (availW-S.boardW)/2;
      stage.style.setProperty('--gutter',px(gutter));
      Object.assign(viewport.style,{left:px(gutter),top:px((availH-(vh+(native?bottom:0))*S.scale)/2),
        width:px(vw*S.scale),height:px(vh*S.scale),overflowX:x0<0||x1>vw?'auto':'hidden',overflowY:y0<0||y1>vh?'auto':'hidden'});
      Object.assign(plane.style,{width:px((x1-x0)*S.scale),height:px((y1-y0)*S.scale)});
      Object.assign(board.style,{left:px((ox-x0)*S.scale),top:px((oy-y0)*S.scale),width:px(S.boardW),height:px(S.boardH)});
      board.style.setProperty('--cgap',native?'0px':'6px');
      board.style.setProperty('--gx',String(g.x));board.style.setProperty('--gy',String(g.y));
      board.style.setProperty('--pitch',px(116*S.scale));
      board.style.setProperty('--ui',px(S.scale));
      const anchor = viewKey+'|'+x0+'|'+y0;
      if (S.scrollKey!==anchor) {
        viewport.scrollLeft = -x0*S.scale; viewport.scrollTop = -y0*S.scale;
        S.scrollKey=anchor;
      }
    }
    const changed = viewKey !== S.layoutKey;
    S.layoutKey = viewKey;
    return changed;
  }

  function renderBoard() {
    const board = els.board, snap = S.snapshot;
    const cards = asArray(snap && snap.cards).slice();
    board.classList.toggle('mixed', S.stack && S.native && cards.some(c=>c.type==='itemProduction' && +c.presetIndex===0));
    if (S.stack) cards.sort((a,b) => num(a.pos && a.pos.y)-num(b.pos && b.pos.y) || num(a.pos && a.pos.x)-num(b.pos && b.pos.x));
    else cards.sort((a,b) => num(a.depth)-num(b.depth));
    if (!cards.length) {
      S.cardNodes.clear();
      const empty = h('div','board-empty');
      empty.appendChild(h('b',null,t(!snap || ['menu','waiting'].includes(snap.state) ? 'waitingGame' : 'noData')));
      board.replaceChildren(empty);
      return;
    }
    const keep = new Map();
    cards.forEach(function (card,index) {
      const cached = S.cardNodes.get(card.id);
      const struct = cardStruct(card);
      let el = null;
      let sig = null;
      if (S.native && cached && cached.el && cached.el.__chartSvg && cached.struct === struct) {
        el = cached.el;
        try {
          if (!DashboardCharts.draw(card, t, fmtNumber, fmtMMSS, el.__chartSvg, !!(S.snapshot && S.snapshot.overhaul))) el = null;
        } catch (err) {
          el = null;
          if (window.console) console.warn('[dashboard] chart update fallback:', card.id, err);
        }
      }
      if (!el) {
        sig = S.layoutKey + '|' + cardSignature(card);
        el = cached && cached.sig===sig ? cached.el : buildCard(card,index);
      }
      if (!S.stack) el.style.zIndex=String(index+1);
      if (board.children[index] !== el) {
        if (board.children[index]) board.children[index].replaceWith(el);
        else board.appendChild(el);
      }
      if (card.id!=null) keep.set(card.id,{sig:sig,struct:struct,el});
    });
    while (board.children.length>cards.length) board.lastChild.remove();
    S.cardNodes=keep;
  }

  /* --------------------------------------------------------- 页签/顶栏 --- */
  function highlightTabs() {
    var nodes = els.tabs.querySelectorAll('.tab');
    for (var i = 0; i < nodes.length; i += 1) {
      var selected = nodes[i].getAttribute('data-page') === S.pageId;
      nodes[i].setAttribute('aria-selected', selected ? 'true' : 'false');
      nodes[i].tabIndex = selected ? 0 : -1;
    }
  }

  function renderTabs() {
    var nav = els.tabs;
    var signature = JSON.stringify(S.pages);
    if (S.tabKey === signature) {
      highlightTabs();
      return;
    }
    S.tabKey = signature;
    while (nav.firstChild) nav.removeChild(nav.firstChild);
    S.pages.forEach(function (page, index) {
      var btn = h('button', 'tab');
      btn.type = 'button';
      btn.title = page.name || page.id;
      btn.setAttribute('role', 'tab');
      btn.setAttribute('data-page', String(page.id));
      btn.setAttribute('aria-selected', page.id === S.pageId ? 'true' : 'false');
      btn.tabIndex = page.id === S.pageId ? 0 : -1;
      btn.appendChild(document.createTextNode(page.name || page.id || ('#' + (index + 1))));
      btn.addEventListener('click', function () { switchPage(page.id); });
      nav.appendChild(btn);
    });
    highlightTabs();
    var active = nav.querySelector('[aria-selected="true"]');
    if (active && typeof active.scrollIntoView === 'function') {
      try {
        active.scrollIntoView({ block: 'nearest', inline: 'nearest' });
      } catch (err) { /* 忽略：旧内核不支持参数 */ }
    }
  }

  function updateStatus() {
    if (!els.status) return;
    var snap = S.snapshot;
    var cls = 'status';
    var text = t('waiting');
    var title = '';
    if (S.offline) {
      cls += ' is-offline';
      text = t('offline');
      title = S.lastError || '';
    } else if (!snap) {
      cls += ' is-waiting';
      text = t('waiting');
    } else {
      var state = String(snap.state || '');
      if (state === 'menu' || state === 'waiting') {
        cls += ' is-waiting';
        text = t('waiting');
      } else if (state === 'paused') {
        cls += ' is-waiting';
        text = t('paused');
      } else {
        cls += ' is-online';
        text = t(snap.preview ? 'preview' : 'connected');
      }
      title = 'sequence ' + (snap.sequence != null ? snap.sequence : '?') +
        (snap.gameVersion ? ' · ' + snap.gameVersion : '');
    }
    els.status.className = cls;
    els.statusText.textContent = text;
    els.status.title = title;
  }

  function updateSampled() {
    var snap = S.snapshot;
    if (!snap || !snap.sampledAt) {
      els.sampledText.textContent = '--';
      S.sampledAt = 0;
      return;
    }
    var date = parseTime(snap.sampledAt);
    if (!date) {
      els.sampledText.textContent = '--';
      S.sampledAt = 0;
      return;
    }
    S.sampledAt = date.getTime();
    els.sampledText.textContent = relTime(S.sampledAt);
    els.sampled.title = absTime(S.sampledAt);
  }

  function updateLan(snap) {
    var hint = snap && (snap.lanUrl || snap.lanHint || snap.lan || snap.lanAddress);
    if (typeof hint === 'string' && hint) {
      els.lanHint.hidden = false;
      els.lanHint.textContent = /^https?:\/\//i.test(hint) ? t('lanHint', { url: hint }) : hint;
      els.lanHint.title = hint;
    } else {
      els.lanHint.hidden = true;
      els.lanHint.textContent = '';
    }
  }

  function updateOfflineText() {
    if (!els.offlineText) return;
    if (S.lastSuccessAt) {
      els.offlineText.textContent = t('offlineBanner', { time: relTime(S.lastSuccessAt) }) +
        '（' + absTime(S.lastSuccessAt) + '）';
    } else {
      els.offlineText.textContent = t('offlineBannerUnknown');
    }
  }

  function toast(message, isError) {
    if (!els.toast) return;
    els.toast.textContent = message;
    els.toast.className = 'toast' + (isError ? ' is-error' : '');
    els.toast.hidden = false;
    clearTimeout(S.toastTimer);
    S.toastTimer = setTimeout(function () { els.toast.hidden = true; }, 2600);
  }

  function applyLang() {
    document.documentElement.lang = S.lang === 'en' ? 'en' : 'zh-CN';
    document.title = t('title') + ' · ' + t('subtitle');
    var nodes = document.querySelectorAll('[data-i18n]');
    for (var i = 0; i < nodes.length; i += 1) {
      var key = nodes[i].getAttribute('data-i18n');
      if (key && DICT[S.lang][key] != null) nodes[i].textContent = t(key);
    }
    updateStatus();
    updateSampled();
    if (S.offline) updateOfflineText();
    onFullscreenChange();
  }

  /* ------------------------------------------------------------ 快照流 --- */
  function savePage(id) {
    try {
      if (id) localStorage.setItem(PAGE_STORE_KEY, id);
    } catch (err) { /* 隐私模式忽略 */ }
  }

  function setQueryPage(id) {
    if (!window.history || !history.replaceState) return;
    try {
      var q = new URLSearchParams(location.search);
      if (id) q.set('page', id); else q.delete('page');
      var search = q.toString();
      history.replaceState(null, '', location.pathname + (search ? '?' + search : '') + location.hash);
    } catch (err) { /* 忽略 */ }
  }

  function cancelPoll() {
    if (S.pollTimer) {
      clearTimeout(S.pollTimer);
      S.pollTimer = 0;
    }
  }

  function scheduleNext() {
    cancelPoll();
    // A hidden/minimised tab cannot be seen. Stop polling and let the server's
    // five-second watch lease expire; resume with a fresh fetch when visible.
    if (document.hidden) return;
    var delay = S.offline ? POLL_MS_OFFLINE : POLL_MS;
    S.pollTimer = setTimeout(function () {
      S.pollTimer = 0;
      if (document.hidden) return;
      if (S.inFlight) {
        scheduleNext();
        return;
      }
      startFetch({ page: S.pageId });
    }, delay);
  }

  function startFetch(ctx) {
    ctx = ctx || {};
    // page 为空串 = 让服务端用「当前/第一张有效页」，不能在这里提前返回
    var page = (ctx.page != null ? ctx.page : S.pageId) || '';
    cancelPoll();
    if (S.abort) {
      try { S.abort.abort(); } catch (err) { /* 忽略 */ }
      S.abort = null;
    }
    var token = S.seq + 1;
    S.seq = token;
    var controller = new AbortController();
    S.abort = controller;
    S.inFlight = true;
    var url = '/api/v1/snapshot' + (page ? '?page=' + encodeURIComponent(page) + '&history=1' : '?history=1');
    var timeout = setTimeout(function () {
      try { controller.abort(); } catch (err) { /* 忽略 */ }
    }, TIMEOUT_MS);

    var params = new URLSearchParams(location.search);
    if (params.get('sample') === '1') url += '&sample=1';
    var headers = { Accept: 'application/json' };
    if (params.get('token')) headers['X-DashboardWeb-Token'] = params.get('token');
    fetch(url, { signal: controller.signal, cache: 'no-store', headers: headers })
      .then(function (res) {
        if (!res.ok) throw new Error('HTTP ' + res.status);
        return res.json();
      })
      .then(function (json) {
        if (token !== S.seq) { clearTimeout(timeout); return; }
        clearTimeout(timeout);
        S.inFlight = false;
        S.abort = null;
        applySnapshot(json, ctx);
        scheduleNext();
      })
      .catch(function (err) {
        if (token !== S.seq) { clearTimeout(timeout); return; }
        clearTimeout(timeout);
        S.inFlight = false;
        S.abort = null;
        handleFetchError(err, ctx);
        scheduleNext();
      });
  }

  function handleFetchError(err, ctx) {
    var message = err && err.message ? err.message : String(err);
    if (err && err.name === 'AbortError') message = 'timeout';
    if (ctx && ctx.fallback && S.pageId !== ctx.fallback && S.renderedPage) {
      S.pageId = S.renderedPage;
      highlightTabs();
      savePage(S.pageId);
      setQueryPage(S.pageId);
      toast(t('pageSwitchFail', { msg: message }), true);
    }
    markOffline(message);
  }

  function markOffline(message) {
    S.offline = true;
    els.btnExport.disabled = true;
    S.lastError = message || '';
    els.offlineBar.hidden = false;
    updateOfflineText();
    updateStatus();
  }

  function applySnapshot(json) {
    if (!json || typeof json !== 'object') {
      markOffline('bad payload');
      return;
    }
    // A waiting/timeout fallback has no page and no cards. Never let that erase a
    // previously complete page; menu/waiting transitions are allowed to clear it.
    if (!json.page && S.snapshot && S.snapshot.page &&
        json.sessionId === S.snapshot.sessionId &&
        json.state !== 'menu' && json.state !== 'waiting') {
      S.offline = false;
      S.lastError = '';
      els.offlineBar.hidden = true;
      S.lastSuccessAt = Date.now();
      return;
    }
    if (S.session !== (json.sessionId || '')) {
      S.session = json.sessionId || '';
      S.cardNodes.clear();
      S.scrollKey = '';
    }
    if (S.snapshot && S.snapshot.sessionId === json.sessionId && num(json.sequence) < num(S.snapshot.sequence)) return;
    S.snapshot = json;
    S.lastSuccessAt = Date.now();
    S.offline = false;
    S.lastError = '';
    els.offlineBar.hidden = true;

    var grid = json.grid || {};
    S.grid = Object.assign({},grid,{
      x: clamp(Number(grid.x) || 12, 1, 1024),
      y: clamp(Number(grid.y) || 7, 1, 1024)
    });
    var dimensions = S.grid.x + ' × ' + S.grid.y;
    els.gridSize.hidden = !json.page;
    els.gridSize.textContent = (grid.source==='bounds' || grid.source==='scaled' ? '≈ ' : '') + dimensions;
    els.gridSize.title = t('grid') + ': ' + dimensions + (grid.uiHeight ? ' · UI ' + grid.uiHeight : '') +
      (grid.source && grid.source!=='game' ? ' · ' + t('estimated') : '');
    els.btnExport.disabled = !json.page || !asArray(json.cards).length;
    S.pages = Array.isArray(json.pages) ? json.pages.slice() : [];

    var serverPage = json.page && json.page.id ? String(json.page.id) : null;
    S.renderedPage = serverPage || S.pageId;
    S.pageId = S.renderedPage;
    if (S.pages.length && !S.pages.some(function (page) { return page.id === S.pageId; })) {
      S.pageId = S.pages[0].id;
      S.renderedPage = S.pageId;
    }
    savePage(S.pageId);
    setQueryPage(S.pageId);

    renderTabs();
    updateStatus();
    updateSampled();
    updateLan(json);
    layout();
    renderBoard();
  }

  /* ------------------------------------------------------------ 交互 --- */
  function switchPage(id) {
    if (!id) return;
    if (S.snapshot && id === S.pageId) return;
    S.pageId = id;
    highlightTabs();
    var tab = els.tabs.querySelector('[aria-selected="true"]');
    if (tab) tab.scrollIntoView({block:'nearest', inline:'nearest'});
    if (S.stack) els.stage.scrollTop = 0;
    savePage(id);
    setQueryPage(id);
    startFetch({ page: id, fallback: S.renderedPage });
  }

  function movePage(delta) {
    if (!S.pages || S.pages.length < 2) return;
    var index = -1;
    for (var i = 0; i < S.pages.length; i += 1) {
      if (S.pages[i].id === S.pageId) { index = i; break; }
    }
    if (index < 0) index = 0;
    var next = (index + delta + S.pages.length) % S.pages.length;
    switchPage(S.pages[next].id);
  }

  function exportCurrent() {
    var snap = S.snapshot;
    if (!snap || S.offline || !snap.page || !asArray(snap.cards).length) {
      toast(t('exportEmpty'), true);
      return;
    }
    var pageName = (snap.page && snap.page.name) || S.pageId || 'page';
    var safe = String(pageName).replace(/[\\/:*?"<>|\s]+/g, '_').replace(/^_+|_+$/g, '') || 'page';
    var text = JSON.stringify(snap, null, 2);
    var blob = new Blob([text], { type: 'application/json;charset=utf-8' });
    var name = 'dashboard-' + safe + '-' + stamp() + '.json';
    var url = URL.createObjectURL(blob);
    var link = document.createElement('a');
    link.href = url;
    link.download = name;
    link.style.display = 'none';
    document.body.appendChild(link);
    link.click();
    setTimeout(function () {
      if (link.parentNode) link.parentNode.removeChild(link);
      URL.revokeObjectURL(url);
    }, 2000);
    window.__dashboardLastExport = { name: name, bytes: blob.size, page: S.pageId, at: new Date().toISOString() };
    if (window.console && console.info) console.info('[dashboard] export', name, blob.size + 'B');
    toast(t('exportDone', { name: name }));
  }

  function onFullscreenChange() {
    var active = !!(document.fullscreenElement || document.webkitFullscreenElement);
    if (els.btnFull) {
      els.btnFull.textContent = t(active ? 'exitFullscreen' : 'fullscreen');
      els.btnFull.title = t(active ? 'exitFullscreen' : 'fullscreen');
    }
  }

  function toggleFullscreen() {
    var doc = document;
    var active = !!(doc.fullscreenElement || doc.webkitFullscreenElement);
    if (!active) {
      var root = doc.documentElement;
      var request = root.requestFullscreen || root.webkitRequestFullscreen;
      if (!request) { toast(t('fullscreenFail'), true); return; }
      try {
        var result = request.call(root);
        if (result && typeof result.catch === 'function') {
          result.catch(function () { toast(t('fullscreenFail'), true); });
        }
      } catch (err) {
        toast(t('fullscreenFail'), true);
      }
    } else {
      var exit = doc.exitFullscreen || doc.webkitExitFullscreen;
      if (!exit) return;
      try {
        var out = exit.call(doc);
        if (out && typeof out.catch === 'function') out.catch(function () {});
      } catch (err) { /* 忽略 */ }
    }
  }

  function onKeyDown(event) {
    if (event.ctrlKey || event.metaKey || event.altKey) return;
    var tag = event.target && event.target.tagName ? event.target.tagName.toUpperCase() : '';
    if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return;
    if (event.key === 'ArrowLeft' || event.key === 'ArrowRight') {
      event.preventDefault();
      movePage(event.key === 'ArrowRight' ? 1 : -1);
    } else if (event.key === 'f' || event.key === 'F') {
      event.preventDefault();
      toggleFullscreen();
    }
  }

  function handleResize() {
    clearTimeout(S.resizeTimer);
    S.resizeTimer = setTimeout(function () {
      if (layout()) renderBoard();
    }, 60);
  }

  function tick() {
    if (document.hidden) return;
    if (S.sampledAt) {
      var text = relTime(S.sampledAt);
      if (els.sampledText.textContent !== text) els.sampledText.textContent = text;
    }
    if (S.offline) updateOfflineText();
  }

  function onVisibilityChange() {
    if (document.hidden) {
      cancelPoll();
      return;
    }
    startFetch({ page: S.pageId });
  }

  /* -------------------------------------------------------------- 启动 --- */
  function readInitialPage() {
    try {
      var q = new URLSearchParams(location.search);
      var page = q.get('page');
      if (/^p[1-9]$/.test(page) || (page === 'demo' && q.get('sample') === '1')) return page;
      var saved = localStorage.getItem(PAGE_STORE_KEY);
      if (/^p[1-9]$/.test(saved)) return saved;
    } catch (err) { /* 忽略 */ }
    return '';
  }

  function bindUi() {
    if (els.btnExport) els.btnExport.addEventListener('click', exportCurrent);
    if (els.btnFull) els.btnFull.addEventListener('click', toggleFullscreen);
    document.addEventListener('fullscreenchange', onFullscreenChange);
    document.addEventListener('webkitfullscreenchange', onFullscreenChange);
    document.addEventListener('visibilitychange', onVisibilityChange);
    document.addEventListener('keydown', onKeyDown);
    window.addEventListener('resize', handleResize);
    if (window.ResizeObserver) {
      try {
        var observer = new ResizeObserver(function () { handleResize(); });
        observer.observe(els.stage);
      } catch (err) { /* 忽略 */ }
    }
  }

  function init() {
    collectEls();
    els.btnExport.disabled = true;
    var params = new URLSearchParams(location.search);
    S.lang = /^en/i.test(params.get('lang') || '') ? 'en' : 'zh';
    S.grid = { x: 12, y: 7 };
    applyLang();
    els.tabs.setAttribute('aria-label', t('title'));
    var logo = document.querySelector('.brand-logo');
    logo.title=t('title'); logo.setAttribute('aria-label',t('title'));
    bindUi();
    S.pageId = readInitialPage() || null;
    renderTabs();
    updateStatus();
    layout();
    renderBoard();
    startFetch({ page: S.pageId });
    setInterval(tick, 500);
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', init);
  } else {
    init();
  }
}());
