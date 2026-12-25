/* OTP Lite · 飞牛原生版前端 */
(function () {
  'use strict';

  var $ = function (s, r) { return (r || document).querySelector(s); };
  var $$ = function (s, r) { return Array.prototype.slice.call((r || document).querySelectorAll(s)); };

  var basePath = location.pathname;
  if (basePath.slice(-1) !== '/') basePath += '/';
  var API = basePath + 'api/';
  var VERSION = '0.1.2-11';
  var GITHUB = 'https://github.com/Hxv1999/OTP-Lite';

  var state = {
    me: null,
    settings: {},
    dataDir: '',
    dataFile: '',
    dataExists: false,
    dataSize: 0,
    dataMtime: 0,
    dirs: [],
    authorized: [],
    locked: false,
    accounts: [],
    syncTs: Math.floor(Date.now() / 1000),
    syncPerf: performance.now(),
    masked: false,
    search: '',
    collapsed: {},
    changelog: [],
    dom: {},
    refreshTimer: null,
    modalDepth: 0
  };

  // ---------------- 基础工具 ----------------
  function esc(s) {
    return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) {
      return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c];
    });
  }
  function icon(name) { return '<svg><use href="#i-' + name + '"/></svg>'; }
  function fmtSize(n) {
    if (!n) return '0 B';
    if (n < 1024) return n + ' B';
    if (n < 1024 * 1024) return (n / 1024).toFixed(1) + ' KB';
    return (n / 1024 / 1024).toFixed(2) + ' MB';
  }
  function fmtTime(sec) {
    if (!sec) return '—';
    var d = new Date(sec * 1000);
    function p(x) { return x < 10 ? '0' + x : '' + x; }
    return d.getFullYear() + '-' + p(d.getMonth() + 1) + '-' + p(d.getDate()) + ' ' + p(d.getHours()) + ':' + p(d.getMinutes());
  }

  function toast(msg, kind) {
    var wrap = $('#toasts');
    var el = document.createElement('div');
    el.className = 'toast';
    el.innerHTML = icon(kind === 'err' ? 'info' : 'check') + '<span>' + esc(msg) + '</span>';
    wrap.appendChild(el);
    setTimeout(function () {
      el.classList.add('out');
      setTimeout(function () { el.remove(); }, 220);
    }, 2200);
  }

  function copyText(text) {
    if (navigator.clipboard && window.isSecureContext) {
      return navigator.clipboard.writeText(text).catch(function () { return legacyCopy(text); });
    }
    return Promise.resolve(legacyCopy(text));
  }
  function legacyCopy(text) {
    try {
      var ta = document.createElement('textarea');
      ta.value = text;
      ta.style.position = 'fixed';
      ta.style.left = '-9999px';
      document.body.appendChild(ta);
      ta.select();
      var ok = document.execCommand('copy');
      ta.remove();
      if (!ok) throw new Error('copy failed');
    } catch (e) {
      toast('复制失败，请手动选择复制', 'err');
    }
  }

  function api(path, opts) {
    opts = opts || {};
    var init = { method: opts.method || 'GET', credentials: 'same-origin', headers: {} };
    if (opts.body !== undefined) {
      init.headers['Content-Type'] = 'application/json';
      init.body = JSON.stringify(opts.body);
    }
    return fetch(API + path, init).then(function (res) {
      return res.text().then(function (txt) {
        var data = null;
        try { data = txt ? JSON.parse(txt) : null; } catch (e) { data = { error: txt }; }
        if (!res.ok) {
          var err = new Error((data && data.error) || ('请求失败 (' + res.status + ')'));
          err.status = res.status;
          err.data = data;
          throw err;
        }
        return data;
      });
    });
  }

  // ---------------- 主题 / 缩放 / 字体 ----------------
  function applyAppearance() {
    var s = state.settings || {};
    var theme = s.theme || 'system';
    document.documentElement.setAttribute('data-theme', theme);
    document.documentElement.style.setProperty('--scale', String((Number(s.scale) || 100) / 100));
    var font = (s.font || '').trim();
    document.body.style.fontFamily = font
      ? '"' + font.replace(/"/g, '') + '", "Segoe UI", "Microsoft YaHei UI", "PingFang SC", system-ui, sans-serif'
      : '';
    var dark = theme === 'dark' || (theme === 'system' && window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches);
    var bi = $('#brandIcon');
    if (bi) bi.src = dark ? 'favicon_dark.png' : 'favicon.png';
  }

  // ---------------- 设置与数据状态 ----------------
  function loadSettings() {
    return api('settings').then(function (d) {
      state.settings = d.settings || {};
      state.dataDir = d.data_dir || '';
      state.dataFile = d.data_file || '';
      state.dataExists = !!d.data_exists;
      state.dataSize = d.data_size || 0;
      state.dataMtime = d.data_mtime || 0;
      state.dirs = d.dirs || [];
      state.authorized = d.authorized || [];
      state.locked = !!d.locked;
      state.changelog = d.changelog || [];
      state.privateDir = d.private_dir || '';
      state.creator = d.creator || '';
      applyAppearance();
      updateChrome();
      return d;
    });
  }

  function updateChrome() {
    var s = state.settings || {};
    var me = state.me || {};
    var name = me.user_name || me.user || '本地';
    $('#userName').textContent = name;
    $('#userAvatar').textContent = Array.from(name)[0] || '?';
    $('#userChip').title = '当前飞牛账号：' + name + '（各账号数据与设置完全隔离）';
    $('#brandSub').textContent = me.gateway ? '飞牛原生应用 · 账号隔离已开启' : '本地 TOTP · 独立端口模式';
    var hasEnc = !!s.encrypt;
    $('#lockQuickBtn').style.display = (hasEnc && !state.locked) ? '' : 'none';
    $('#verBtn').textContent = 'v' + VERSION;
    var masked = state.masked;
    $('#maskLabel').textContent = masked ? '显示验证码' : '隐藏验证码';
    $('#maskBtn').title = masked ? '显示验证码' : '隐藏验证码';
    $('#maskBtn').querySelector('use').setAttribute('href', masked ? '#i-eye' : '#i-eyeoff');
    var p = $('#statusPath');
    p.textContent = state.dataFile || '';
    p.title = '当前数据文件：' + (state.dataFile || '');
  }

  // ---------------- 锁定 / 解锁 ----------------
  function showLock(msg) {
    state.locked = true;
    $('#mainView').classList.add('hidden');
    $('#lockView').classList.remove('hidden');
    $('#lockQuickBtn').style.display = 'none';
    $('#lockErr').textContent = msg || '';
    setTimeout(function () { var inp = $('#lockPwd'); if (inp) inp.focus(); }, 50);
  }
  function hideLock() {
    state.locked = false;
    $('#lockView').classList.add('hidden');
    $('#mainView').classList.remove('hidden');
    updateChrome();
  }
  function doUnlock() {
    var pwd = $('#lockPwd').value;
    if (!pwd) { $('#lockErr').textContent = '请输入主密码'; return; }
    $('#lockBtn').disabled = true;
    api('unlock', { method: 'POST', body: { password: pwd } }).then(function (d) {
      $('#lockErr').textContent = '';
      $('#lockPwd').value = '';
      hideLock();
      setAccounts(d.accounts || [], Math.floor(Date.now() / 1000));
      toast('已解锁');
      return loadSettings();
    }).catch(function (e) {
      $('#lockErr').textContent = e.message || '解锁失败';
    }).then(function () { $('#lockBtn').disabled = false; });
  }

  // ---------------- 分组 / 置顶 ----------------
  var UNGROUPED = '未分组';
  var COLLAPSE_PREFIX = 'otplite.collapsed.';

  // 收起状态存在浏览器本地，按当前飞牛账号分开记（同一台设备切换账号互不影响）
  function meScope() {
    var me = state.me || {};
    return String(me.user || me.user_name || 'local');
  }
  function loadCollapsed() {
    state.collapsed = {};
    try {
      var raw = window.localStorage.getItem(COLLAPSE_PREFIX + meScope());
      var obj = raw ? JSON.parse(raw) : null;
      if (obj && typeof obj === 'object') state.collapsed = obj;
    } catch (e) { state.collapsed = {}; }
  }
  function saveCollapsed() {
    try { window.localStorage.setItem(COLLAPSE_PREFIX + meScope(), JSON.stringify(state.collapsed)); } catch (e) { }
  }
  function groupNameOf(a) { return String((a && a.Group) || '').trim(); }
  function groupKeyOf(name) { return 'g:' + String(name || '').trim().toLowerCase(); }
  function distinctGroups() {
    var seen = {}, out = [];
    state.accounts.forEach(function (a) {
      var g = groupNameOf(a);
      if (!g) return;
      var k = g.toLowerCase();
      if (!seen[k]) { seen[k] = true; out.push(g); }
    });
    return out;
  }

  function togglePin(acc) {
    if (!acc) return;
    var payload = {
      Id: acc.Id, Name: acc.Name, Secret: acc.Secret, Algo: acc.Algo, Digits: acc.Digits, Period: acc.Period,
      Note: acc.Note, Avatar: acc.Avatar, AvatarImage: acc.AvatarImage,
      Group: groupNameOf(acc), Pinned: !acc.Pinned
    };
    api('accounts/update', { method: 'POST', body: payload }).then(function (d) {
      state.syncTs = Math.floor(Date.now() / 1000);
      state.syncPerf = performance.now();
      setAccounts(d.accounts || [], state.syncTs);
      toast(payload.Pinned ? ('已置顶：' + acc.Name) : ('已取消置顶：' + acc.Name));
    }).catch(function (e) {
      toast(e.message || '操作失败', 'err');
      if (e.status === 423) { showLock(); }
    });
  }

  // ---------------- 账号列表 ----------------
  function setAccounts(list, tsSec) {
    state.accounts = (list || []).map(function (a) { return Object.assign({}, a); });
    state.syncTs = tsSec || Math.floor(Date.now() / 1000);
    state.syncPerf = performance.now();
    renderList();
  }

  function avatarInner(a) {
    if (a.AvatarImage) {
      return '<img alt="" src="data:image/png;base64,' + String(a.AvatarImage).replace(/[^A-Za-z0-9+/=]/g, '') + '">';
    }
    var t = a.Avatar || Array.from(a.Name || '?')[0] || '?';
    return esc(Array.from(t).slice(0, 2).join(''));
  }

  function cardHtml(a) {
    return '' +
      '<div class="card" data-id="' + esc(a.Id) + '">' +
        '<div class="avatar">' + avatarInner(a) + '</div>' +
        '<div class="card-main">' +
          '<div class="card-name-row">' +
            '<div class="card-name">' + esc(a.Name) + '</div>' +
            '<div class="card-badge">' + esc(a.Algo) + ' · ' + esc(a.Digits) + '位 · ' + esc(a.Period) + 's</div>' +
          '</div>' +
          '<div class="card-code"></div>' +
          '<div class="card-note">' + esc(a.Note || '') + '</div>' +
        '</div>' +
        '<div class="card-side">' +
          '<div class="ring">' +
            '<svg viewBox="0 0 40 40"><circle class="track" cx="20" cy="20" r="16" fill="none" stroke-width="3.2"/>' +
            '<circle class="bar" cx="20" cy="20" r="16" fill="none" stroke-width="3.2" stroke-linecap="round"/></svg>' +
            '<div class="ring-sec"></div>' +
          '</div>' +
          '<div class="card-actions">' +
            '<button class="mini pin' + (a.Pinned ? ' on' : '') + '" data-act="pin" title="' + (a.Pinned ? '取消置顶' : '置顶') + '">' + icon('pin') + '</button>' +
            '<button class="mini" data-act="qr" title="二维码">' + icon('qr') + '</button>' +
            '<button class="mini" data-act="edit" title="编辑">' + icon('edit') + '</button>' +
            '<button class="mini danger" data-act="del" title="删除">' + icon('trash') + '</button>' +
          '</div>' +
        '</div>' +
      '</div>';
  }

  function renderList() {
    var listEl = $('#list');
    var emptyEl = $('#empty');
    var total = state.accounts.length;
    var q = state.search.trim().toLowerCase();
    var searching = !!q;
    var items = state.accounts.filter(function (a) {
      if (!q) return true;
      return (a.Name || '').toLowerCase().indexOf(q) >= 0
        || (a.Note || '').toLowerCase().indexOf(q) >= 0
        || groupNameOf(a).toLowerCase().indexOf(q) >= 0;
    });

    if (total === 0) {
      listEl.innerHTML = '';
      emptyEl.classList.remove('hidden');
      state.dom = {};
      $('#statusText').textContent = '0 个账号 · 本地离线生成';
      return;
    }
    emptyEl.classList.add('hidden');
    if (items.length === 0) {
      listEl.innerHTML = '<div class="empty" style="padding:30px 16px"><h3 style="font-size:.98em">没有匹配「' + esc(state.search.trim()) + '」的账号</h3><p style="margin:0">换个关键词试试，或清空搜索框。</p></div>';
      state.dom = {};
    } else {
      // 分桶：具名分组（按首次出现顺序）+ 未分组；置顶不单独成组，只在各自分组内部排到最前
      var ungrouped = [], order = [], buckets = {};
      var pinFirst = function (list) {
        // filter 保持原顺序：置顶的在前，未置顶的在后，各自的相对顺序不变
        return list.filter(function (a) { return a.Pinned; }).concat(list.filter(function (a) { return !a.Pinned; }));
      };
      items.forEach(function (a) {
        var g = groupNameOf(a);
        if (!g) { ungrouped.push(a); return; }
        var k = g.toLowerCase();
        if (!buckets[k]) { buckets[k] = { name: g, list: [] }; order.push(k); }
        buckets[k].list.push(a);
      });
      ungrouped = pinFirst(ungrouped);
      order.forEach(function (k) { buckets[k].list = pinFirst(buckets[k].list); });
      // 只要账号里有人设置过分组，就显示分组标题（含「未分组」）；没人用分组时保持原来的平铺列表
      var hasAnyNamed = state.accounts.some(function (a) { return !!groupNameOf(a); });

      var sectionHtml = function (key, name, list) {
        var collapsed = !searching && !!state.collapsed[key];
        return '<section class="group' + (collapsed ? ' collapsed' : '') + '" data-gkey="' + esc(key) + '">' +
          '<button class="group-head" type="button" data-gtoggle="' + (searching ? '' : esc(key)) + '" aria-expanded="' + (collapsed ? 'false' : 'true') + '"' +
            (searching ? ' title="搜索时自动展开全部分组"' : '') + '>' +
            icon('chev') +
            '<span class="group-name">' + esc(name) + '</span>' +
            '<span class="group-count">' + list.length + '</span>' +
          '</button>' +
          '<div class="group-body"><div class="group-body-inner">' + list.map(cardHtml).join('') + '</div></div>' +
        '</section>';
      };

      var html = '';
      if (hasAnyNamed) {
        order.forEach(function (k) {
          var b = buckets[k];
          html += sectionHtml('g:' + k, b.name, b.list);
        });
        if (ungrouped.length) html += sectionHtml(groupKeyOf(UNGROUPED), UNGROUPED, ungrouped);
      } else {
        html += ungrouped.map(cardHtml).join('');   // 没人用分组：平铺列表，置顶账号排最上面
      }

      listEl.innerHTML = html;
      state.dom = {};
      $$('.card', listEl).forEach(function (el) {
        state.dom[el.getAttribute('data-id')] = {
          el: el,
          code: $('.card-code', el),
          sec: $('.ring-sec', el),
          ring: $('.ring', el),
          bar: $('.bar', el)
        };
      });
    }

    var groups = distinctGroups();
    var pinnedCount = state.accounts.filter(function (a) { return a.Pinned; }).length;
    var extra = '';
    if (groups.length) extra += ' · ' + groups.length + ' 个分组';
    if (pinnedCount) extra += ' · ' + pinnedCount + ' 个置顶';
    $('#statusText').textContent = (q
      ? '找到 ' + items.length + ' / ' + total + ' 个账号'
      : total + ' 个账号') + extra + ' · 本地离线生成';
    updateLive(true);
  }

  var CIRC = 2 * Math.PI * 16;
  function updateLive(forceText) {
    if (state.locked || !state.accounts.length) return;
    var now = state.syncTs + (performance.now() - state.syncPerf) / 1000;
    var needRefresh = false;
    for (var i = 0; i < state.accounts.length; i++) {
      var a = state.accounts[i];
      var rem = a.period - (now % a.period);
      if (rem <= 0.06 && !a._pending) { a._pending = true; needRefresh = true; }
      if (rem > 0.5) a._pending = false;
      a.remaining = rem;
      var refs = state.dom[a.Id];
      if (!refs) continue;
      if (forceText || refs._code !== a.code || refs._masked !== state.masked) {
        refs._code = a.code;
        refs._masked = state.masked;
        var dots = '';
        for (var d = 0; d < (Number(a.Digits) || 6); d++) dots += '•';
        refs.code.textContent = state.masked ? dots : (a.code || '------');
      }
      var frac = Math.max(0, Math.min(1, rem / a.period));
      refs.bar.style.strokeDasharray = (CIRC * frac).toFixed(2) + ' ' + CIRC.toFixed(2);
      var secs = Math.ceil(rem);
      if (refs._sec !== secs) {
        refs._sec = secs;
        refs.sec.textContent = secs >= 60 ? Math.round(secs) : String(secs);
      }
      var warn = rem <= 5;
      if (refs._warn !== warn) {
        refs._warn = warn;
        refs.ring.classList.toggle('warn', warn);
      }
    }
    if (needRefresh) scheduleCodesRefresh();
  }

  function scheduleCodesRefresh() {
    if (state.refreshTimer) return;
    state.refreshTimer = setTimeout(function () {
      state.refreshTimer = null;
      api('codes').then(function (d) {
        var list = d.accounts || [];
        // 顺序/数量没变则原地更新，避免重建卡片闪烁
        var same = list.length === state.accounts.length && list.every(function (a, i) { return state.accounts[i] && state.accounts[i].Id === a.Id; });
        var prevDom = state.dom;
        state.syncTs = d.ts || Math.floor(Date.now() / 1000);
        state.syncPerf = performance.now();
        if (same) {
          state.accounts = list.map(function (a) { return Object.assign({}, a); });
          state.dom = prevDom;
          updateLive(true);
        } else {
          setAccounts(list, state.syncTs);
        }
      }).catch(function (e) {
        if (e.status === 423) showLock();
      });
    }, 160);
  }

  function loadAccounts(force) {
    return api('accounts' + (force ? '?reload=1' : '')).then(function (d) {
      state.locked = false;
      setAccounts(d.accounts || [], d.ts);
    }).catch(function (e) {
      if (e.status === 423) { showLock(); return; }
      toast(e.message || '加载账号失败', 'err');
    });
  }

  // ---------------- 弹窗基础 ----------------
  function closeModal() {
    var root = $('#modalRoot');
    root.innerHTML = '';
    state.modalDepth = 0;
  }
  function openOverlay(innerHtml, nested) {
    var root = $('#modalRoot');
    if (!nested) root.innerHTML = '';
    var ov = document.createElement('div');
    ov.className = 'overlay';
    if (nested) ov.style.zIndex = String(100 + root.children.length * 2);
    ov.innerHTML = innerHtml;
    root.appendChild(ov);
    ov.addEventListener('mousedown', function (e) {
      if (e.target === ov) {
        if (nested) ov.remove(); else closeModal();
      }
    });
    $$('[data-close]', ov).forEach(function (b) {
      b.addEventListener('click', function () { if (nested) ov.remove(); else closeModal(); });
    });
    return ov;
  }

  function confirmDialog(opts) {
    return new Promise(function (resolve) {
      var ov = openOverlay(
        '<div class="dialog narrow">' +
          '<div class="dlg-head"><h3>' + esc(opts.title || '确认') + '</h3></div>' +
          '<div class="dlg-body"><div style="font-size:.92em;line-height:1.7;color:var(--sub);white-space:pre-wrap">' + esc(opts.text || '') + '</div></div>' +
          '<div class="dlg-foot">' +
            '<button class="btn" data-a="no">' + esc(opts.cancelText || '取消') + '</button>' +
            '<button class="btn ' + (opts.danger ? 'danger' : 'primary') + '" data-a="yes">' + esc(opts.okText || '确定') + '</button>' +
          '</div>' +
        '</div>', true);
      function done(v) { ov.remove(); resolve(v); }
      ov.querySelector('[data-a="no"]').onclick = function () { done(false); };
      ov.querySelector('[data-a="yes"]').onclick = function () { done(true); };
      ov.querySelector('[data-a="yes"]').focus();
    });
  }

  function promptDialog(title, desc, opts) {
    opts = opts || {};
    return new Promise(function (resolve) {
      var ov = openOverlay(
        '<div class="dialog narrow">' +
          '<div class="dlg-head"><h3>' + esc(title) + '</h3></div>' +
          '<div class="dlg-body">' +
            (desc ? '<div class="hint" style="margin-bottom:10px;font-size:.86em">' + esc(desc) + '</div>' : '') +
            '<input class="input" id="promptInput" type="' + (opts.type || 'password') + '" placeholder="' + esc(opts.placeholder || '') + '" autocomplete="off">' +
            '<div class="hint danger" id="promptErr" style="min-height:16px;margin-top:6px"></div>' +
          '</div>' +
          '<div class="dlg-foot">' +
            '<button class="btn" data-a="no">取消</button>' +
            '<button class="btn primary" data-a="yes">' + esc(opts.okText || '确定') + '</button>' +
          '</div>' +
        '</div>', true);
      var inp = $('#promptInput', ov);
      setTimeout(function () { inp.focus(); }, 40);
      function done(v) { ov.remove(); resolve(v); }
      ov.querySelector('[data-a="no"]').onclick = function () { done(null); };
      ov.querySelector('[data-a="yes"]').onclick = function () {
        var v = inp.value;
        if (opts.required && !v.trim()) { $('#promptErr', ov).textContent = opts.requiredMsg || '不能为空'; return; }
        done(v);
      };
      inp.addEventListener('keydown', function (e) {
        if (e.key === 'Enter') ov.querySelector('[data-a="yes"]').click();
      });
    });
  }

  // ---------------- 账号 添加 / 编辑 ----------------
  function parseOtpUri(uri) {
    try {
      if (!/^otpauth:\/\//i.test(uri.trim())) return null;
      var u = new URL(uri.trim());
      var label = decodeURIComponent(u.pathname.replace(/^\//, ''));
      var q = {};
      u.searchParams.forEach(function (v, k) { q[k] = v; });
      var issuer = q.issuer || '';
      var name = label;
      if (label.indexOf(':') >= 0) {
        var i = label.indexOf(':');
        if (!issuer) issuer = label.slice(0, i).trim();
        name = label.slice(i + 1).trim();
      }
      var algo = (q.algorithm || 'SHA1').toUpperCase().replace(/-/g, '');
      algo = algo === 'SHA256' ? 'SHA-256' : (algo === 'SHA512' ? 'SHA-512' : 'SHA-1');
      var digits = parseInt(q.digits || '6', 10) || 6;
      var period = parseInt(q.period || '30', 10) || 30;
      if (digits !== 6 && digits !== 8) digits = 6;
      if (period <= 0) period = 30;
      return { Name: name || issuer || '未命名', Secret: (q.secret || '').replace(/\s+/g, ''), Algo: algo, Digits: digits, Period: period, Note: issuer };
    } catch (e) { return null; }
  }

  function otpAuthUrl(a) {
    var name = a.Name || 'OTP';
    var note = a.Note || '';
    var label = encodeURIComponent(note ? note + ':' + name : name);
    var algo = (a.Algo || 'SHA-1').toUpperCase().replace(/-/g, '');
    return 'otpauth://totp/' + label + '?secret=' + encodeURIComponent(a.Secret || '') +
      '&issuer=' + encodeURIComponent(note) + '&algorithm=' + algo +
      '&digits=' + (Number(a.Digits) || 6) + '&period=' + (Number(a.Period) || 30);
  }

  function openAccountModal(acc) {
    var isEdit = !!acc;
    var a = Object.assign({ Name: '', Secret: '', Algo: 'SHA-1', Digits: 6, Period: 30, Note: '', Avatar: '', AvatarImage: '', Group: '', Pinned: false }, acc || {});
    var avatarImage = a.AvatarImage || '';
    var groups = distinctGroups();
    var ov = openOverlay(
      '<div class="dialog">' +
        '<div class="dlg-head"><h3>' + (isEdit ? '编辑账号' : '添加账号') + '</h3><div class="spacer"></div>' +
          '<button class="iconbtn" data-close>' + icon('x') + '</button></div>' +
        '<div class="dlg-body">' +
          '<div class="field"><label>名称</label><input class="input" id="fName" maxlength="60" placeholder="例如：GitHub" value="' + esc(a.Name) + '"></div>' +
          '<div class="field"><label>分组<span class="hint" style="font-weight:400">可选，留空为未分组</span></label>' +
            '<input class="input" id="fGroup" maxlength="24" placeholder="例如：工作 / 公司 / 个人，可手输新分组" autocomplete="off" value="' + esc(a.Group || '') + '">' +
            (groups.length ? '<div class="gchips" id="fGroupChips">' + groups.map(function (g) {
              return '<button type="button" class="chip" data-g="' + esc(g) + '">' + esc(g) + '</button>';
            }).join('') + '</div>' : '') +
          '</div>' +
          '<label class="checkrow" style="margin:-2px 0 12px"><input type="checkbox" id="fPinned"' + (a.Pinned ? ' checked' : '') + '><span>置顶显示（固定在列表最上方）</span></label>' +
          '<div class="field"><label>密钥（Base32）<button class="btn sm ghost" type="button" id="genSecret">随机生成</button></label>' +
            '<input class="input" id="fSecret" spellcheck="false" autocomplete="off" placeholder="JBSWY3DPEHPK3PXP" style="font-family:Consolas,monospace" value="' + esc(a.Secret) + '"></div>' +
          '<div class="row3">' +
            '<div class="field"><label>算法</label><select class="input" id="fAlgo">' +
              ['SHA-1', 'SHA-256', 'SHA-512'].map(function (x) { return '<option' + (a.Algo === x ? ' selected' : '') + '>' + x + '</option>'; }).join('') +
            '</select></div>' +
            '<div class="field"><label>位数</label><select class="input" id="fDigits">' +
              [6, 8].map(function (x) { return '<option value="' + x + '"' + (Number(a.Digits) === x ? ' selected' : '') + '>' + x + ' 位</option>'; }).join('') +
            '</select></div>' +
            '<div class="field"><label>周期（秒）</label><input class="input" id="fPeriod" type="number" min="1" max="3600" value="' + esc(a.Period) + '"></div>' +
          '</div>' +
          '<div class="field"><label>备注 / 发行方</label><input class="input" id="fNote" maxlength="80" placeholder="可选" value="' + esc(a.Note) + '"></div>' +
          '<div class="field"><label>头像</label>' +
            '<div class="avatarrow">' +
              '<div class="preview" id="avatarPrev"></div>' +
              '<input class="input grow" id="fAvatar" maxlength="2" placeholder="文字头像（1~2 个字）" value="' + esc(a.Avatar) + '">' +
              '<button class="btn sm" type="button" id="pickAvatar">图片</button>' +
              '<button class="btn sm ghost" type="button" id="clearAvatar" title="清除图片头像">清除</button>' +
            '</div>' +
          '</div>' +
          '<div class="section" style="margin-top:4px">' +
            '<div class="section-title">从二维码 / 链接导入</div>' +
            '<div class="inline" style="margin-bottom:8px">' +
              '<button class="btn sm" type="button" id="qrPickBtn">' + icon('qr') + '识别二维码图片</button>' +
              '<span class="hint">支持 PNG / JPG / 截图</span>' +
            '</div>' +
            '<textarea class="input" id="uriInput" placeholder="或粘贴 otpauth://totp/... 链接，自动填入上面的字段"></textarea>' +
            '<div class="inline" style="margin-top:8px"><button class="btn sm" type="button" id="uriApply">解析链接</button></div>' +
          '</div>' +
        '</div>' +
        '<div class="dlg-foot">' +
          '<button class="btn" data-close>取消</button>' +
          '<button class="btn primary" id="saveAcc">' + (isEdit ? '保存' : '添加') + '</button>' +
        '</div>' +
      '</div>');

    var imgInput = document.createElement('input');
    imgInput.type = 'file'; imgInput.accept = 'image/*'; imgInput.style.display = 'none';
    document.body.appendChild(imgInput);

    function updateAvatarPrev() {
      var prev = $('#avatarPrev', ov);
      if (avatarImage) {
        prev.innerHTML = '<img alt="" src="data:image/png;base64,' + avatarImage + '">';
      } else {
        var t = $('#fAvatar', ov).value.trim() || $('#fName', ov).value.trim();
        prev.textContent = Array.from(t || '?').slice(0, 2).join('');
      }
    }
    updateAvatarPrev();
    $$('#fGroupChips .chip', ov).forEach(function (b) {
      b.onclick = function () { $('#fGroup', ov).value = b.getAttribute('data-g') || ''; };
    });
    $('#fAvatar', ov).addEventListener('input', updateAvatarPrev);
    $('#fName', ov).addEventListener('input', updateAvatarPrev);
    $('#clearAvatar', ov).onclick = function () { avatarImage = ''; updateAvatarPrev(); };
    $('#pickAvatar', ov).onclick = function () { imgInput.value = ''; imgInput.click(); };
    imgInput.onchange = function () {
      var f = imgInput.files && imgInput.files[0];
      if (!f) return;
      var reader = new FileReader();
      reader.onload = function () {
        var im = new Image();
        im.onload = function () {
          try {
            var s = Math.min(im.width, im.height);
            var c = document.createElement('canvas'); c.width = 96; c.height = 96;
            var ctx = c.getContext('2d');
            ctx.imageSmoothingQuality = 'high';
            ctx.drawImage(im, (im.width - s) / 2, (im.height - s) / 2, s, s, 0, 0, 96, 96);
            avatarImage = c.toDataURL('image/png').split(',')[1] || '';
            updateAvatarPrev();
          } catch (e) { toast('读取图片失败', 'err'); }
        };
        im.onerror = function () { toast('读取图片失败', 'err'); };
        im.src = reader.result;
      };
      reader.readAsDataURL(f);
    };

    $('#genSecret', ov).onclick = function () {
      var alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
      var arr = new Uint8Array(20);
      (window.crypto || window.msCrypto).getRandomValues(arr);
      var s = '';
      for (var i = 0; i < arr.length; i++) s += alphabet[arr[i] % 32];
      $('#fSecret', ov).value = s;
    };

    function applyParsed(p) {
      if (!p || !p.Secret) { toast('链接格式不正确', 'err'); return; }
      $('#fName', ov).value = p.Name || '';
      $('#fSecret', ov).value = p.Secret || '';
      $('#fAlgo', ov).value = p.Algo || 'SHA-1';
      $('#fDigits', ov).value = String(p.Digits || 6);
      $('#fPeriod', ov).value = String(p.Period || 30);
      $('#fNote', ov).value = p.Note || '';
      updateAvatarPrev();
      toast('已识别：' + (p.Name || '账号'));
    }

    $('#uriApply', ov).onclick = function () {
      var p = parseOtpUri($('#uriInput', ov).value);
      if (!p) { toast('二维码内容不是 otpauth:// 链接', 'err'); return; }
      applyParsed(p);
    };

    var qrInput = document.createElement('input');
    qrInput.type = 'file'; qrInput.accept = 'image/*'; qrInput.style.display = 'none';
    document.body.appendChild(qrInput);
    $('#qrPickBtn', ov).onclick = function () { qrInput.value = ''; qrInput.click(); };
    qrInput.onchange = function () {
      var f = qrInput.files && qrInput.files[0];
      if (!f) return;
      var reader = new FileReader();
      reader.onload = function () {
        var im = new Image();
        im.onload = function () {
          try {
            var maxW = 1400;
            var scale = Math.min(1, maxW / Math.max(im.width, im.height));
            var w = Math.max(1, Math.round(im.width * scale));
            var h = Math.max(1, Math.round(im.height * scale));
            var c = document.createElement('canvas'); c.width = w; c.height = h;
            var ctx = c.getContext('2d', { willReadFrequently: true });
            ctx.drawImage(im, 0, 0, w, h);
            var imgData = ctx.getImageData(0, 0, w, h);
            var res = window.jsQR ? window.jsQR(imgData.data, w, h) : null;
            if (!res || !res.data) { toast('没识别出二维码，请换一张更清晰的图片', 'err'); return; }
            if (!/^otpauth:\/\//i.test(res.data.trim())) { toast('二维码内容不是 otpauth:// 链接', 'err'); return; }
            applyParsed(parseOtpUri(res.data));
          } catch (e) { toast('识别失败：' + e.message, 'err'); }
        };
        im.onerror = function () { toast('读取图片失败', 'err'); };
        im.src = reader.result;
      };
      reader.readAsDataURL(f);
    };

    $('#saveAcc', ov).onclick = function () {
      var name = $('#fName', ov).value.trim();
      var secret = $('#fSecret', ov).value.replace(/\s+/g, '');
      if (!name) { toast('请填写名称', 'err'); $('#fName', ov).focus(); return; }
      if (!secret) { toast('请填写密钥', 'err'); $('#fSecret', ov).focus(); return; }
      var period = parseInt($('#fPeriod', ov).value, 10);
      if (!period || period < 1) { toast('周期需为正整数', 'err'); return; }
      var payload = {
        Id: a.Id || '',
        Name: name,
        Secret: secret,
        Algo: $('#fAlgo', ov).value,
        Digits: parseInt($('#fDigits', ov).value, 10) || 6,
        Period: period,
        Note: $('#fNote', ov).value.trim(),
        Avatar: $('#fAvatar', ov).value.trim(),
        AvatarImage: avatarImage,
        Group: $('#fGroup', ov).value.trim(),
        Pinned: $('#fPinned', ov).checked
      };
      var btn = $('#saveAcc', ov);
      btn.disabled = true;
      api(isEdit ? 'accounts/update' : 'accounts', { method: 'POST', body: payload }).then(function (d) {
        closeModal();
        state.syncTs = Math.floor(Date.now() / 1000);
        state.syncPerf = performance.now();
        setAccounts(d.accounts || [], state.syncTs);
        toast(isEdit ? '已保存' : '已添加账号');
      }).catch(function (e) {
        toast(e.message || '保存失败', 'err');
        if (e.status === 423) { closeModal(); showLock(); }
      }).then(function () { btn.disabled = false; });
    };

    setTimeout(function () { $('#fName', ov).focus(); }, 60);
  }

  // ---------------- 二维码导出 ----------------
  function drawQr(canvas, text) {
    if (!window.qrcode) return;
    var qr = window.qrcode(0, 'M');
    qr.addData(text);
    qr.make();
    var n = qr.getModuleCount();
    var quiet = 3;
    var cell = 6;
    var size = (n + quiet * 2) * cell;
    canvas.width = size; canvas.height = size;
    var ctx = canvas.getContext('2d');
    ctx.fillStyle = '#ffffff';
    ctx.fillRect(0, 0, size, size);
    ctx.fillStyle = '#111827';
    for (var r = 0; r < n; r++) {
      for (var c = 0; c < n; c++) {
        if (qr.isDark(r, c)) ctx.fillRect((c + quiet) * cell, (r + quiet) * cell, cell, cell);
      }
    }
  }

  function openQrModal(acc) {
    var uri = otpAuthUrl(acc);
    var ov = openOverlay(
      '<div class="dialog narrow">' +
        '<div class="dlg-head"><h3>二维码</h3><div class="sub">' + esc(acc.Name) + '</div><div class="spacer"></div>' +
          '<button class="iconbtn" data-close>' + icon('x') + '</button></div>' +
        '<div class="dlg-body" style="text-align:center">' +
          '<div class="qrbox"><canvas id="qrCanvas"></canvas></div>' +
          '<div class="uri" style="text-align:left">' + esc(uri) + '</div>' +
        '</div>' +
        '<div class="dlg-foot">' +
          '<button class="btn sm" id="qrCopy">' + icon('copy') + '复制链接</button>' +
          '<button class="btn sm" id="qrDl">' + icon('download') + '下载 PNG</button>' +
          '<button class="btn sm primary" data-close>关闭</button>' +
        '</div>' +
      '</div>');
    var cv = $('#qrCanvas', ov);
    drawQr(cv, uri);
    $('#qrCopy', ov).onclick = function () { copyText(uri).then(function () { toast('链接已复制'); }); };
    $('#qrDl', ov).onclick = function () {
      try {
        var a = document.createElement('a');
        a.href = cv.toDataURL('image/png');
        a.download = 'OTP-Lite-' + (acc.Name || 'qr').replace(/[\\/:*?"<>|]/g, '_') + '.png';
        document.body.appendChild(a); a.click(); a.remove();
        toast('已保存二维码图片');
      } catch (e) { toast('保存失败：' + e.message, 'err'); }
    };
  }

  // ---------------- 导入 / 导出备份 ----------------
  function bufToBase64(buf) {
    var bytes = new Uint8Array(buf), chunk = 0x8000, parts = [];
    for (var i = 0; i < bytes.length; i += chunk) {
      parts.push(String.fromCharCode.apply(null, bytes.subarray(i, i + chunk)));
    }
    return btoa(parts.join(''));
  }

  function pickAndImport() {
    var inp = document.createElement('input');
    inp.type = 'file';
    inp.accept = '.2fas,.json,.dat,.txt,application/json,text/plain';
    inp.onchange = function () {
      var f = inp.files && inp.files[0];
      if (!f) return;
      var reader = new FileReader();
      reader.onload = function () {
        var b64 = bufToBase64(reader.result);
        doImport(b64, '');
      };
      reader.readAsArrayBuffer(f);
    };
    inp.click();
  }

  function doImport(b64, pwd) {
    api('import', { method: 'POST', body: { base64: b64, password: pwd } }).then(function (d) {
      state.syncTs = Math.floor(Date.now() / 1000);
      state.syncPerf = performance.now();
      setAccounts(d.accounts || [], state.syncTs);
      toast('已导入 ' + d.added + ' 个账号');
    }).catch(function (e) {
      if (e.status === 401) {
        promptDialog('备份文件密码', '该备份已加密，请输入制作备份时的主密码。', { placeholder: '备份文件密码' }).then(function (p) {
          if (p) doImport(b64, p);
        });
      } else if (e.status === 400 && e.data && e.data.code === '2fas_password') {
        promptDialog('2FAS 备份密码', e.data.error || '该 2FAS 备份开启了密码保护，请输入导出时设置的备份密码。', {
          placeholder: '2FAS 备份密码（导出时设置）', okText: '解密并导入'
        }).then(function (p) {
          if (p !== null) doImport(b64, p);
        });
      } else if (e.status === 423) {
        showLock();
      } else {
        toast(e.message || '导入失败', 'err');
      }
    });
  }

  function downloadFromApi(path, fallbackName) {
    fetch(API + path, { credentials: 'same-origin' }).then(function (res) {
      if (!res.ok) return res.json().then(function (d) { throw new Error(d.error || '导出失败'); });
      var cd = res.headers.get('Content-Disposition') || '';
      var m = /filename="?([^";]+)"?/.exec(cd);
      var name = m ? m[1] : fallbackName;
      return res.blob().then(function (blob) {
        var url = URL.createObjectURL(blob);
        var a = document.createElement('a');
        a.href = url; a.download = name;
        document.body.appendChild(a); a.click(); a.remove();
        setTimeout(function () { URL.revokeObjectURL(url); }, 4000);
        toast('已导出：' + name);
      });
    }).catch(function (e) {
      if (String(e.message || '').indexOf('解锁') >= 0 || String(e.message || '').indexOf('加密') >= 0) {
        toast(e.message, 'err');
      } else {
        toast(e.message || '导出失败', 'err');
      }
    });
  }

  // ---------------- 设置弹窗 ----------------
  var settingsTab = 'appearance';

  function openSettings(tab) {
    settingsTab = tab || 'appearance';
    var ov = openOverlay(
      '<div class="dialog wide settings-dlg">' +
        '<div class="dlg-head"><h3>设置</h3><div class="spacer"></div>' +
          '<button class="iconbtn" data-close title="关闭">' + icon('x') + '</button></div>' +
        '<div class="settings">' +
          '<nav class="snav">' +
            '<button data-tab="appearance">' + icon('palette') + '外观</button>' +
            '<button data-tab="data">' + icon('database') + '数据与备份</button>' +
            '<button data-tab="security">' + icon('key') + '安全与加密</button>' +
            '<button data-tab="about">' + icon('info') + '关于</button>' +
          '</nav>' +
          '<div class="spane" id="spane"></div>' +
        '</div>' +
      '</div>');
    $$('.snav button', ov).forEach(function (b) {
      b.onclick = function () {
        settingsTab = b.getAttribute('data-tab');
        renderSettingsTab(ov);
      };
    });
    renderSettingsTab(ov);
  }

  function markTab(ov) {
    $$('.snav button', ov).forEach(function (b) {
      b.classList.toggle('on', b.getAttribute('data-tab') === settingsTab);
    });
  }

  function renderSettingsTab(ov) {
    markTab(ov);
    var pane = $('#spane', ov);
    if (settingsTab === 'appearance') renderAppearance(pane);
    else if (settingsTab === 'data') renderData(pane, ov);
    else if (settingsTab === 'security') renderSecurity(pane, ov);
    else renderAbout(pane);
  }

  function saveSetting(patch, cb) {
    api('settings', { method: 'POST', body: patch }).then(function (d) {
      state.settings = d.settings || state.settings;
      applyAppearance();
      updateChrome();
      if (cb) cb();
    }).catch(function (e) { toast(e.message || '保存失败', 'err'); });
  }

  function renderAppearance(pane) {
    var s = state.settings;
    var themes = [['system', '跟随系统'], ['light', '浅色'], ['dark', '深色']];
    var scales = [90, 100, 110, 125];
    pane.innerHTML =
      '<h4>外观</h4><p class="desc">调整界面主题、缩放与字体。强调色跟随系统 / 飞牛主题，窗口背景模糊由浏览器亚克力效果实现。</p>' +
      '<div class="section">' +
        '<div class="section-title">主题模式</div>' +
        '<div class="seg" id="segTheme">' + themes.map(function (t) {
          return '<button data-v="' + t[0] + '"' + (s.theme === t[0] ? ' class="on"' : '') + '>' + t[1] + '</button>';
        }).join('') + '</div>' +
      '</div>' +
      '<div class="section">' +
        '<div class="section-title">界面缩放</div>' +
        '<div class="seg" id="segScale">' + scales.map(function (v) {
          return '<button data-v="' + v + '"' + (Number(s.scale) === v ? ' class="on"' : '') + '>' + v + '%</button>';
        }).join('') + '</div>' +
      '</div>' +
      '<div class="section">' +
        '<div class="section-title">界面字体</div>' +
        '<div class="inline">' +
          '<input class="input grow" id="fontInput" placeholder="留空使用系统默认字体，例如：微软雅黑" value="' + esc(s.font || '') + '">' +
          '<button class="btn" id="fontSave">保存</button>' +
        '</div>' +
        '<div class="hint" style="margin-top:8px">字体需为本机或访问设备已安装的字体；留空即使用系统默认。</div>' +
      '</div>' +
      '<div class="section">' +
        '<div class="section-title">验证码显示</div>' +
        '<label class="switch"><input type="checkbox" id="chkHide"' + (s.hideCodes ? ' checked' : '') + '><span class="track2"></span>' +
        '<span>打开页面时默认隐藏验证码（也可随时点工具条的隐藏按钮）</span></label>' +
      '</div>';

    $$('#segTheme button', pane).forEach(function (b) {
      b.onclick = function () {
        saveSetting({ theme: b.getAttribute('data-v') }, function () {
          $$('#segTheme button', pane).forEach(function (x) { x.classList.toggle('on', x === b); });
        });
      };
    });
    $$('#segScale button', pane).forEach(function (b) {
      b.onclick = function () {
        saveSetting({ scale: Number(b.getAttribute('data-v')) }, function () {
          $$('#segScale button', pane).forEach(function (x) { x.classList.toggle('on', x === b); });
        });
      };
    });
    $('#fontSave', pane).onclick = function () {
      saveSetting({ font: $('#fontInput', pane).value.trim() }, function () { toast('字体已保存'); });
    };
    $('#fontInput', pane).addEventListener('keydown', function (e) { if (e.key === 'Enter') $('#fontSave', pane).click(); });
    $('#chkHide', pane).onchange = function () {
      saveSetting({ hideCodes: this.checked });
    };
  }

  function renderData(pane, ov) {
    var s = state.settings;
    var current = s.data_path || '';
    var dirOpts = '<option value="">应用私有目录（默认，按账号隔离）</option>';
    var seen = {};
    state.dirs.forEach(function (d) {
      if (seen[d]) return;
      seen[d] = true;
      dirOpts += '<option value="' + esc(d) + '"' + (current === d ? ' selected' : '') + '>' + esc(d) + '</option>';
    });
    pane.innerHTML =
      '<h4>数据与备份</h4><p class="desc">每个飞牛账号的数据与设置完全隔离：账号 B 无法查看账号 A 的账号、设置或自选目录。数据文件格式与 Windows 端完全一致，可借飞牛同步双向同步。</p>' +
      '<div class="section">' +
        '<div class="section-title">当前数据文件</div>' +
        '<div class="kv"><code id="dfPath">' + esc(state.dataFile || '') + '</code><button class="btn sm ghost" id="copyDf" title="复制路径">' + icon('copy') + '</button></div>' +
        '<div class="hint" style="margin-top:7px" id="dfMeta">' + (state.dataExists ? ('已存在 · ' + fmtSize(state.dataSize) + ' · 修改于 ' + fmtTime(state.dataMtime)) : '尚未创建（添加第一个账号后自动生成）') + '</div>' +
      '</div>' +
      '<div class="section">' +
        '<div class="section-title">数据存放位置</div>' +
        '<div class="inline">' +
          '<select class="input grow" id="dirSel">' + dirOpts + '</select>' +
          '<button class="btn" id="dirSave">保存</button>' +
          '<button class="btn ghost sm" id="dirRefresh" title="刷新可选目录">' + icon('refresh') + '</button>' +
        '</div>' +
        '<div class="hint" style="margin-top:8px">先在飞牛「应用中心 → OTP Lite → 应用设置 → 访问权限」授权共享文件夹（如飞牛同步的目录），这里才会出现可选路径。为了多账号互不可见，选择目录后实际数据写入 <code>&lt;所选目录&gt;/users/&lt;账号哈希&gt;/</code>，切换位置会自动把现有数据迁入新目录。</div>' +
        (current ? '<div class="hint" style="margin-top:6px">当前已选：<code>' + esc(current) + '</code></div>' : '') +
      '</div>' +
      '<div class="section">' +
        '<div class="section-title">与 Windows 端同步（飞牛同步）</div>' +
        '<ol class="steps">' +
          '<li>在飞牛应用中心给 OTP Lite 授权一个共享文件夹（例如「飞牛同步 / OTP」）。</li>' +
          '<li>在上面「数据存放位置」选中该文件夹并保存，本应用会把数据写入其下的 <code>users/&lt;账号哈希&gt;/</code> 子目录。</li>' +
          '<li>在电脑上用飞牛同步把该共享文件夹同步到本地。</li>' +
          '<li>打开 Windows 端 OTP Lite → 设置 → 数据与备份 → 数据目录，选择同步后的 <code>users/&lt;账号哈希&gt;</code> 文件夹（可点下面按钮复制本端路径，按同步位置找到同名子目录）。</li>' +
          '<li>两端数据文件同名（<code>accounts.json</code> 或加密后的 <code>accounts.dat</code>），修改任意一端后飞牛同步会自动带到另一端。开启加密时两端必须使用同一个主密码。</li>' +
        '</ol>' +
        '<div class="inline" style="margin-top:10px">' +
          '<button class="btn sm" id="copyWinPath">' + icon('copy') + '复制本端数据目录</button>' +
          '<button class="btn sm" id="reloadNow">' + icon('refresh') + '立即重新读取（检测同步改动）</button>' +
        '</div>' +
      '</div>' +
      '<div class="section">' +
        '<div class="section-title">备份与迁移</div>' +
        '<div class="inline" style="flex-wrap:wrap">' +
          '<button class="btn sm" id="expBackup">' + icon('download') + '导出备份文件</button>' +
          '<button class="btn sm" id="expSecrets">' + icon('download') + '导出密钥文本</button>' +
          '<button class="btn sm" id="impBtn">' + icon('upload') + '导入备份 / 密钥</button>' +
        '</div>' +
        '<div class="hint" style="margin-top:8px">导出的备份就是当前数据文件（未加密为 .json，加密后为 .dat），可直接拿到 Windows 端导入；导入支持 2FAS 备份（.2fas，开启密码保护的会提示输入备份密码解密）/ .json / .dat / .txt / otpauth 链接文本。</div>' +
      '</div>';

    $('#copyDf', pane).onclick = function () { copyText(state.dataFile).then(function () { toast('数据文件路径已复制'); }); };
    $('#copyWinPath', pane).onclick = function () { copyText(state.dataDir).then(function () { toast('数据目录路径已复制'); }); };
    $('#dirSave', pane).onclick = function () {
      var v = $('#dirSel', pane).value;
      api('data-dir', { method: 'POST', body: { path: v } }).then(function (d) {
        state.dataDir = d.data_dir; state.dataFile = d.data_file; state.settings.data_path = d.data_path; state.dirs = d.dirs || state.dirs;
        updateChrome();
        loadSettings().then(function () {
          if (state.locked) {
            // 切到的目录里已有加密数据（例如飞牛同步自 Windows 的 accounts.dat）：直接弹解锁页
            closeModal();
            showLock();
            return;
          }
          renderSettingsTab(ov);
          loadAccounts(true);
        });
        toast('数据存放位置已保存');
      }).catch(function (e) { toast(e.message || '保存失败', 'err'); });
    };
    $('#dirRefresh', pane).onclick = function () {
      loadSettings().then(function () { renderSettingsTab(ov); toast('目录列表已刷新'); });
    };
    $('#reloadNow', pane).onclick = function () {
      loadSettings().then(function () {
        return loadAccounts(true);
      }).then(function () {
        renderSettingsTab(ov);
        toast('已重新读取数据文件');
      });
    };
    $('#expBackup', pane).onclick = function () { downloadFromApi('export?type=backup', 'otp-backup.json'); };
    $('#expSecrets', pane).onclick = function () { downloadFromApi('export?type=secrets', 'otp-secrets.txt'); };
    $('#impBtn', pane).onclick = function () {
      pickAndImport();
    };
  }

  function renderSecurity(pane, ov) {
    var enc = !!state.settings.encrypt;
    pane.innerHTML =
      '<h4>安全与加密</h4><p class="desc">开启后数据以 OTPENC01 格式加密保存（AES-256-CBC + HMAC-SHA256，PBKDF2-SHA1 12 万次），与 Windows 端逐字节兼容：同一个 accounts.dat 两端都能打开，主密码必须一致。主密码只用于加解密，不会保存在 NAS 上。</p>' +
      '<div class="section">' +
        '<div class="section-title">当前状态</div>' +
        '<div class="inline"><span class="pill ' + (enc ? 'ok' : '') + '">' + (enc ? '已启用主密码加密' : '未加密（明文 accounts.json）') + '</span>' +
          (enc ? '<span class="pill">' + (state.locked ? '已锁定' : '本次会话已解锁') + '</span>' : '') + '</div>' +
      '</div>' +
      (enc ? (
        '<div class="section">' +
          '<div class="section-title">修改主密码</div>' +
          '<div class="field"><label>原主密码</label><input class="input" id="pOld" type="password" autocomplete="current-password"></div>' +
          '<div class="row2">' +
            '<div class="field"><label>新主密码（至少 4 位）</label><input class="input" id="pNew" type="password" autocomplete="new-password"></div>' +
            '<div class="field"><label>确认新主密码</label><input class="input" id="pNew2" type="password" autocomplete="new-password"></div>' +
          '</div>' +
          '<button class="btn primary" id="chgPwdBtn">修改主密码</button>' +
        '</div>' +
        '<div class="section">' +
          '<div class="section-title">关闭加密</div>' +
          '<div class="inline">' +
            '<input class="input grow" id="pClose" type="password" placeholder="当前主密码" autocomplete="current-password">' +
            '<button class="btn danger" id="closeEncBtn">关闭加密</button>' +
          '</div>' +
          '<div class="hint warn" style="margin-top:8px">关闭后数据以明文 accounts.json 保存（与 Windows 端关闭加密后的行为一致）。</div>' +
        '</div>' +
        '<div class="section">' +
          '<div class="section-title">会话</div>' +
          '<button class="btn" id="lockNowBtn">' + icon('lock') + '立即锁定</button>' +
          '<div class="hint" style="margin-top:8px">锁定后需重新输入主密码才能查看账号与验证码；服务重启或长时间无操作也会自动锁定。</div>' +
        '</div>'
      ) : (
        '<div class="section">' +
          '<div class="section-title">开启主密码加密</div>' +
          '<div class="row2">' +
            '<div class="field"><label>主密码（至少 4 位）</label><input class="input" id="pSet" type="password" autocomplete="new-password"></div>' +
            '<div class="field"><label>确认主密码</label><input class="input" id="pSet2" type="password" autocomplete="new-password"></div>' +
          '</div>' +
          '<div class="hint" style="margin-bottom:10px">如果 Windows 端已经开启加密，请直接填写 Windows 端的同一个主密码；开启后现有明文数据会自动加密为 accounts.dat。</div>' +
          '<button class="btn primary" id="setEncBtn">' + icon('key') + '开启加密</button>' +
        '</div>'
      ));

    function reloadAll() {
      return loadSettings().then(function () {
        if (!state.locked) return loadAccounts(true);
      }).then(function () {
        if (document.body.contains(pane)) renderSettingsTab(ov);
      });
    }

    if (enc) {
      $('#chgPwdBtn', pane).onclick = function () {
        var oldP = $('#pOld', pane).value, n1 = $('#pNew', pane).value, n2 = $('#pNew2', pane).value;
        if (n1.length < 4) { toast('新主密码至少需要 4 位', 'err'); return; }
        if (n1 !== n2) { toast('两次输入的新主密码不一致', 'err'); return; }
        api('password', { method: 'POST', body: { oldPassword: oldP, newPassword: n1 } }).then(function () {
          toast('主密码已修改');
          reloadAll();
        }).catch(function (e) { toast(e.message || '修改失败', 'err'); });
      };
      $('#closeEncBtn', pane).onclick = function () {
        var p = $('#pClose', pane).value;
        confirmDialog({ title: '关闭加密', text: '关闭后数据将以明文 accounts.json 保存，确定继续？', okText: '关闭加密', danger: true }).then(function (ok) {
          if (!ok) return;
          api('encrypt', { method: 'POST', body: { encrypt: false, password: p } }).then(function () {
            toast('已关闭加密');
            reloadAll();
          }).catch(function (e) { toast(e.message || '关闭失败', 'err'); });
        });
      };
      $('#lockNowBtn', pane).onclick = function () {
        api('lock', { method: 'POST', body: {} }).then(function () {
          closeModal();
          showLock();
        });
      };
    } else {
      $('#setEncBtn', pane).onclick = function () {
        var p1 = $('#pSet', pane).value, p2 = $('#pSet2', pane).value;
        if (p1.length < 4) { toast('主密码至少需要 4 位', 'err'); return; }
        if (p1 !== p2) { toast('两次输入的主密码不一致', 'err'); return; }
        api('encrypt', { method: 'POST', body: { encrypt: true, password: p1 } }).then(function () {
          toast('已开启加密');
          reloadAll();
        }).catch(function (e) { toast(e.message || '开启失败', 'err'); });
      };
    }
  }

  function versionParts(v) {
    v = String(v || '').trim().replace(/^v/i, '');
    if (!v) return null;
    var m = /^(\d+)\.(\d+)\.(\d+)(?:[.\-](\d+))?/.exec(v);
    if (!m) return null;
    return [parseInt(m[1], 10), parseInt(m[2], 10), parseInt(m[3], 10), parseInt(m[4] || '0', 10)];
  }
  function cmpVersion(a, b) {
    for (var i = 0; i < 4; i++) { if (a[i] !== b[i]) return a[i] > b[i] ? 1 : -1; }
    return 0;
  }

  var WIN_DOWNLOAD_URL = GITHUB + '/releases/latest';

  function renderAbout(pane) {
    var logs = state.changelog || [];
    pane.innerHTML =
      '<div class="about-head">' +
        '<img src="favicon.png" alt="" id="aboutIcon">' +
        '<div><h3>OTP Lite</h3><div class="hint">版本 v' + VERSION + ' · 飞牛 fnOS 原生应用</div>' +
        '<div class="hint">作者：少年如故（Hxv1999）</div></div>' +
      '</div>' +
      '<div class="about-links">' +
        '<a class="btn sm" href="' + GITHUB + '" target="_blank" rel="noopener">' + icon('external') + 'GitHub 主页</a>' +
        '<a class="btn sm" href="' + GITHUB + '/issues" target="_blank" rel="noopener">' + icon('external') + '问题反馈</a>' +
        '<button class="btn sm primary" id="checkUpdBtn">' + icon('refresh') + '检查更新</button>' +
      '</div>' +
      '<div class="hint" id="updStatus" style="margin:8px 0 4px;min-height:18px">点击「检查更新」查询 GitHub 最新版本（NAS 需能访问网络）。</div>' +
      '<div class="section">' +
        '<div class="section-title">Windows 桌面端下载</div>' +
        '<div class="hint" style="margin-bottom:8px">Windows 端为单文件桌面程序，与飞牛端共用同一份数据（accounts.json / accounts.dat），配合飞牛同步可两端共用同一批账号。点下方按钮会打开 GitHub 最新 Release 页面，下载其中的 <code>OTP-Lite-…-setup.exe</code> 安装包即可。</div>' +
        '<div class="kv" style="margin-bottom:8px"><code id="winDlUrl">' + esc(WIN_DOWNLOAD_URL) + '</code></div>' +
        '<div class="about-links" style="margin-top:0">' +
          '<a class="btn sm primary" href="' + WIN_DOWNLOAD_URL + '" target="_blank" rel="noopener">' + icon('download') + '下载 Windows 版</a>' +
          '<button class="btn sm" type="button" id="copyWinUrl">' + icon('copy') + '复制下载地址</button>' +
        '</div>' +
      '</div>' +
      '<div class="section">' +
        '<div class="section-title">更新日志</div>' +
        '<div id="logList">' + logs.map(function (x, i) {
          var tags = '';
          if (i === 0) tags += '<span class="pill">当前版本</span>';
          return '<div class="logitem"><div class="loghead"><b>' + esc(x.tag) + '</b>' + tags + '<span class="date">' + esc(x.date || '') + '</span></div>' +
            '<div class="logbody">' + esc(x.body || '') + '</div></div>';
        }).join('') + '</div>' +
      '</div>';

    $('#copyWinUrl', pane).onclick = function () {
      copyText(WIN_DOWNLOAD_URL).then(function () { toast('Windows 版下载地址已复制'); });
    };

    $('#checkUpdBtn', pane).onclick = function () {
      var st = $('#updStatus', pane);
      st.textContent = '正在检查…';
      api('check-update').then(function (d) {
        if (!d.ok) { st.textContent = '检查失败（' + (d.error || '离线或无法访问 GitHub') + '），当前版本 v' + VERSION; return; }
        var tag = (d.tag || '').replace(/^v/i, '');
        // 版本比较：fnOS 版用 x.y.z-N（N 作为修订号），GitHub 旧版用 x.y.z.w，统一成数字数组比较
        var cur = versionParts(VERSION), latest = versionParts(tag);
        if (latest && cmpVersion(latest, cur) > 0) {
          st.innerHTML = '发现新版本 <b>v' + esc(tag) + '</b> · <a href="' + esc(d.url || (GITHUB + '/releases')) + '" target="_blank" rel="noopener">前往查看</a>';
        } else {
          st.textContent = '已是最新版本（v' + VERSION + '）';
        }
      });
    };
  }

  // ---------------- 事件绑定 ----------------
  function bindEvents() {
    $('#addBtn').onclick = function () { openAccountModal(null); };
    $('#emptyAddBtn').onclick = function () { openAccountModal(null); };
    $('#emptyImportBtn').onclick = pickAndImport;
    $('#settingsBtn').onclick = function () { openSettings('appearance'); };
    $('#verBtn').onclick = function () { openSettings('about'); };
    $('#lockQuickBtn').onclick = function () {
      api('lock', { method: 'POST', body: {} }).then(function () { showLock(); });
    };
    $('#maskBtn').onclick = function () {
      state.masked = !state.masked;
      updateChrome();
      updateLive(true);
      $$('.card', $('#list')).forEach(function (el) {
        var id = el.getAttribute('data-id');
        var a = state.accounts.filter(function (x) { return x.Id === id; })[0];
        if (!a) return;
        var codeEl = $('.card-code', el);
        var dots = '';
        for (var i = 0; i < (Number(a.Digits) || 6); i++) dots += '•';
        codeEl.textContent = state.masked ? dots : a.code;
      });
      var refs = state.dom;
      Object.keys(refs).forEach(function (k) { refs[k]._masked = state.masked; refs[k]._code = null; });
    };
    $('#searchInput').addEventListener('input', function () {
      state.search = this.value;
      renderList();
    });
    $('#list').addEventListener('click', function (e) {
      var gHead = e.target.closest('[data-gtoggle]');
      if (gHead) {
        var gkey = gHead.getAttribute('data-gtoggle');
        if (!gkey) return;
        // 原地切换折叠类名，让 CSS 高度 / 透明度过渡动画完整播放（不整表重绘）
        var collapsing = !state.collapsed[gkey];
        if (collapsing) state.collapsed[gkey] = true;
        else delete state.collapsed[gkey];
        saveCollapsed();
        var sec = gHead.closest('.group');
        if (sec) sec.classList.toggle('collapsed', collapsing);
        gHead.setAttribute('aria-expanded', collapsing ? 'false' : 'true');
        gHead.title = collapsing ? '点击展开分组' : '点击收起分组';
        return;
      }
      var actBtn = e.target.closest('[data-act]');
      if (actBtn) {
        e.stopPropagation();
        var card = actBtn.closest('.card');
        var id = card.getAttribute('data-id');
        var acc = state.accounts.filter(function (x) { return x.Id === id; })[0];
        if (!acc) return;
        var act = actBtn.getAttribute('data-act');
        if (act === 'qr') openQrModal(acc);
        else if (act === 'edit') openAccountModal(acc);
        else if (act === 'pin') togglePin(acc);
        else if (act === 'del') {
          confirmDialog({ title: '删除账号', text: '确定删除「' + acc.Name + '」？此操作不可撤销。', okText: '删除', danger: true }).then(function (ok) {
            if (!ok) return;
            api('accounts/delete', { method: 'POST', body: { id: acc.Id } }).then(function (d) {
              state.syncTs = Math.floor(Date.now() / 1000);
              state.syncPerf = performance.now();
              setAccounts(d.accounts || [], state.syncTs);
              toast('已删除');
            }).catch(function (er) { toast(er.message || '删除失败', 'err'); });
          });
        }
        return;
      }
      var cardEl = e.target.closest('.card');
      if (!cardEl) return;
      var cid = cardEl.getAttribute('data-id');
      var a = state.accounts.filter(function (x) { return x.Id === cid; })[0];
      if (!a) return;
      copyText(a.code).then(function () { toast('已复制验证码：' + a.Name); });
    });

    $('#lockBtn').onclick = doUnlock;
    $('#lockPwd').addEventListener('keydown', function (e) { if (e.key === 'Enter') doUnlock(); });

    document.addEventListener('keydown', function (e) {
      if (e.key === 'Escape') {
        var root = $('#modalRoot');
        if (root.children.length > 1) root.lastElementChild.remove();
        else if (root.children.length === 1) closeModal();
      }
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'f') {
        if ($('#modalRoot').children.length) return;
        e.preventDefault();
        $('#searchInput').focus();
      }
    });

    if (window.matchMedia) {
      try {
        window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', function () {
          if ((state.settings.theme || 'system') === 'system') applyAppearance();
        });
      } catch (e) { }
    }

    document.addEventListener('visibilitychange', function () {
      if (!document.hidden && !state.locked && state.settings.syncOnStart !== false) {
        loadAccounts(true);
      }
    });
  }

  // ---------------- 启动 ----------------
  function boot() {
    bindEvents();
    api('me').then(function (me) { state.me = me; }).catch(function () { }).then(function () {
      loadCollapsed();
      return loadSettings();
    }).then(function () {
      // 每次打开时刷新远端最新版本号（仅用于展示，失败不影响使用）
      api('changelog').then(function (d) { if (d && d.version) VERSION = d.version; }).catch(function () { });
      if (state.settings.hideCodes) state.masked = true;
      if (state.locked) { showLock(); return; }
      return loadAccounts(false);
    }).catch(function (e) {
      if (e && e.status === 401) { location.reload(); return; }
      toast((e && e.message) || '初始化失败', 'err');
    });
    setInterval(function () { updateLive(false); }, 100);
  }

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', boot);
  else boot();
})();
