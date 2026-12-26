const $ = (s) => document.querySelector(s),
  $$ = (s) => Array.from(document.querySelectorAll(s))
const esc = (v) =>
  String(v ?? '').replace(
    /[&<>"']/g,
    (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c],
  )
const ic = (n, s = 18, fill = false) =>
  `<svg aria-hidden="true" width="${s}" height="${s}" viewBox="0 0 24 24" fill="${fill ? 'currentColor' : 'none'}" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round">${icons[n]}</svg>`
const btn = (action, label, cls = '', title = '', arg = '', extra = '') =>
  `<button type="button" data-do="${action}" data-val="${esc(arg)}" class="${cls}" ${title ? 'title="' + esc(title) + '" aria-label="' + esc(title) + '"' : ''} ${extra}>${label}</button>`
const icon = (action, name, title, val = '', cls = '', size = 17) =>
  btn(action, ic(name, size, cls.includes('filled')), 'icon ' + cls, title, val)
const pill = (action, val, text, active) =>
  btn(action, esc(text), 'pill' + (active ? ' active' : ''), '', val, 'aria-pressed="' + active + '"')
const fld = (label, html) => '<label class="field"><span>' + label + '</span>' + html + '</label>'
const input = (id, v = '', ph = '', max = 100) =>
  `<input type="text" id="${id}" placeholder="${esc(ph)}" value="${esc(v)}" maxlength="${max}" autocomplete="off">`
const select = (key, opt, cur) =>
  '<select aria-label="' +
  key +
  '" data-select="' +
  key +
  '">' +
  Object.entries(opt)
    .map(
      ([k, v]) =>
        '<option value="' + esc(k) + '" ' + (String(cur) === k ? 'selected' : '') + '>' + esc(v) + '</option>',
    )
    .join('') +
  '</select>'
const toggle = (key, on, title) =>
  btn('toggle', '<i></i>', 'switch ' + (on ? 'on' : ''), title, key, 'role="switch" aria-checked="' + !!on + '"')
const uid = () => Date.now().toString(36) + Math.random().toString(36).slice(2, 8)
const formatSpeed = (n) => n.toFixed(2).replace(/(\.\d)0$/, '$1')
const languages = { C: '中文', J: '日文', E: '英文' }
const providers = { d: '豆包', m: 'MiniMax', l: '本地', g: 'GPT-SoVITS' }
let db = null
const voices = () => db.voices
const getV = (id) => voices().find((v) => v.id === id) || voices()[0]
const cur = () => getV(db.voice),
  local = () => cur().src === 'l'
const cfg = () => db.config
let mini = false,
  tab = 'history',
  draft = '',
  filter = '',
  query = '',
  search = false,
  page = '',
  aside = '',
  editor = null,
  folder = '',
  voiceFilter = 'all',
  vQuery = '',
  popup = '',
  playing = null,
  job = null,
  toastT,
  model = '未加载',
  ready = null
function toast(msg, ms = 2500) {
  clearTimeout(toastT)
  const el = $('#toast')
  el.textContent = msg
  el.classList.add('visible')
  toastT = setTimeout(() => el.classList.remove('visible'), ms)
}
function speaker(id, size = 34) {
  if (voices().some(v => v.id === id && v.src === 'g')) id = 'v5'
  return '<img class="avatar" src="' + portrait(id) + '" width="' + size + '" height="' + size + '" alt="">'
}
function badge(id) {
  let s = getV(id).src
  return '<span class="badge ' + s + '">' + providers[s] + '</span>'
}
const isStar = (r) => db.favs.some((f) => f.id === r.id)
const item = (id) =>
  (tab === 'favs' ? db.favs.find((r) => r.id === id) : null) ||
  db.history.find((r) => r.id === id) ||
  db.favs.find((r) => r.id === id) ||
  db.quick.find((q) => q.clip?.id === id)?.clip ||
  (id === ready?.id ? ready : null)
const audioOf = (r) => !!r?.key
const duration = (r) => r.seconds || 0
const tr = (r) => r.translated || ''
const timing = (val) =>
  new Date(val).toLocaleTimeString('zh-CN', { hour: '2-digit', minute: '2-digit', hour12: false })
function pixel(id) {
  const glyphs = [
    [
      '.............',
      '..........gg.',
      '.........gGg.',
      '........gGg..',
      '.......gGg...',
      '..gg..gGg....',
      '..gGggGg.....',
      '...gGGg......',
      '....gg.......',
      '.............',
    ],
    [
      '.....yy......',
      '.....yYy.....',
      '.....yYy.....',
      '....yYYy.....',
      '..yyYYYYyyy..',
      'y.yYYYYYYYYy.',
      'y.yYYYYYYYYy.',
      'y.yYYYYYYYy..',
      'y.yYYYYYYYy..',
      'y..yyyyyyy...',
    ],
    [
      '.............',
      '..rr....rr...',
      '..rRr..rRr...',
      '...rRrrRr....',
      '....rRRr.....',
      '...rRrrRr....',
      '..rRr..rRr...',
      '..rr....rr...',
      '.............',
    ],
    [
      '......woo....',
      '.....woo.....',
      '....wooo.....',
      '...wooo......',
      '..wooooooo...',
      '.....oOOo....',
      '.....oOo.....',
      '....oOo......',
      '....oo.......',
      '...o.........',
    ],
  ]
  const palette = {
    g: '#4fd6a0',
    G: '#a3f4ad',
    r: '#f47d8b',
    R: '#ffadb0',
    y: '#ffbc5e',
    Y: '#ffd587',
    w: '#ffe898',
    o: '#ffac4a',
    O: '#ff793a',
  }
  if (!glyphs[id]) return ic('audio-lines', 17)
  let paths = ''
  glyphs[id].forEach((row, y) =>
    [...row].forEach((k, x) => {
      if (palette[k]) paths += '<rect width="1" height="1" x="' + x + '" y="' + y + '" fill="' + palette[k] + '"/>'
    }),
  )
  return (
    '<svg aria-hidden="true" width="21" height="20" viewBox="0 -1 12 12" shape-rendering="crispEdges">' +
    paths +
    '</svg>'
  )
}
function languagesBar() {
  return cfg().languages
    ? '<div class="seg langs">' +
        Object.entries(languages)
          .map(([l, n]) =>
            btn(
              'lang',
              n,
              l === db.lang ? 'selected' : '',
              local() && l !== 'C' ? '四时小路仅支持中文' : '',
              l,
              (local() && l !== 'C' ? 'disabled ' : '') + 'aria-pressed="' + (l === db.lang) + '"',
            ),
          )
          .join('') +
        '</div>'
    : db.lang !== 'C'
      ? btn('settings', languages[db.lang], 'soft small', '更改默认语言', 'lang')
      : ''
}
function mark() {
  return '<svg width="30" height="30" viewBox="0 0 30 30" aria-hidden="true"><rect width="30" height="30" rx="9" fill="#b39aff"/><path d="M6 14v3m4.5-7v11M15 6v18m4.5-14v10M24 13v4" stroke="#201833" stroke-width="2.6" stroke-linecap="round"/></svg>'
}
function titlebar() {
  return (
    '<header>' +
    mark() +
    '<strong>Type2Voice</strong><span class="version">2.1</span><div class="grow"></div>' +
    btn(
      'mini',
      ic(mini ? 'expand' : 'picture-in-picture-2', 16) + (mini ? '展开' : '迷你模式'),
      'textbtn miniBtn',
      mini ? '展开主窗口' : '迷你模式',
    ) +
    icon('pin', 'pin', cfg().top ? '取消置顶' : '窗口置顶', '', cfg().top ? 'accent' : '') +
    icon('settings', 'settings', '设置', 'appearance') +
    '<b class="vr"></b>' +
    icon('collapse', 'minus', '收起到托盘') +
    icon('close', 'x', '关闭', '', 'close') +
    '</header>'
  )
}
function hero() {
  let v = cur(),
    show = cfg().voices,
    has = show || cfg().languages || db.lang !== 'C' || local()
  if (!has) return ''
  const vv = show
    ? btn(
        'library',
        speaker(v.id, mini ? 32 : 58) +
          '<span class="currentName"><strong><span>' +
          esc(v.name) +
          '</span>' +
          ic('chevron-down', 17) +
          '</strong><span class="vinfo">' +
          badge(v.id) +
          '<span>' +
          esc(v.type) +
          '</span></span></span>',
        'picker',
        '选择音色',
      )
    : ''
  return (
    '<section class="hero" style="--sky:url(' +
    skyline +
    ')">' +
    vv +
    (show && !mini
      ? icon('audition', playing?.id === 'v' + v.id ? 'square' : 'play', '试听当前音色', v.id, 'heroPlay', 14)
      : '') +
    (show && cfg().languages ? '<b class="vr"></b>' : '') +
    languagesBar() +
    (local() ? btn('moods', esc(db.mood) + '语气' + ic('chevron-down', 13), 'mood', '切换语气') : '') +
    '</section>'
  )
}
function footer() {
  return (
    '<footer><div id="progress"></div><span class="indicator"></span><span id="live" role="status">' +
    esc(stateLabel()) +
    '</span>' +
    (cfg().device
      ? '<span class="vr"></span>' +
        btn(
          'settings',
          ic('monitor-speaker', 15) +
            '<span class="cut">' +
            esc(deviceName(cfg().output).split(' (')[0]) +
            '</span>',
          'textbtn device',
          '更改输出设备',
          'audio',
        )
      : '') +
    btn(
      'toggle',
      ic('headphones', 15) + '监听' + (cfg().monitor ? '开' : '关'),
      'textbtn monitor ' + (cfg().monitor ? 'accent' : ''),
      '监听开关',
      'monitor',
    ) +
    '<div class="grow"></div>' +
    btn(
      'about',
      ic('info', 14) + '<span id="latency">' + (cfg().latency && latency ? latency : '使用帮助') + '</span>',
      'textbtn about',
      '快捷操作与说明',
    ) +
    '</footer>'
  )
}
function compose() {
  const v = cur(),
    c = cfg()
  return `<section class="composer">
  <textarea id="compose" aria-label="输入想说的话" maxlength="500" spellcheck="false" placeholder="输入想说的话…">${esc(draft)}</textarea>
  <span class="count">${draft.length} / 500</span>
  <div class="controls">
  ${c.volume ? '<div class="vol">' + icon('mute', v.vol ? 'volume-2' : 'volume-x', '静音或恢复音量', '', '', 18) + '<input id="volume" type="range" min="0" max="150" value="' + v.vol + '" aria-label="音量" style="--pct:' + v.vol / 1.5 + '%"><span id="volumeVal">' + v.vol + '%</span></div>' : ''}
  ${c.volume && c.speed ? '<b class="vr"></b>' : ''}
  ${c.speed ? btn('speed', ic('gauge', 17) + '<span>' + formatSpeed(v.speed) + '×</span>' + ic('chevron-down', 13), 'textbtn speed', '语速') : ''}
  <div class="grow"></div>
  ${btn('stop', ic('square', 12, true) + '<span>停止</span>', 'stop', '停止 · Esc')}
  ${btn('submit', ic(local() && c.localMode === 'review' ? 'audio-lines' : 'send', 16) + '<span>' + (local() && c.localMode === 'review' ? '生成' : '发送') + '</span>' + ic('corner-down-left', 14), 'primary submit', local() && c.localMode === 'review' ? '生成 · Enter' : '发送 · Enter')}
  </div></section>`
}
function quickBar() {
  if (!cfg().quick) return ''
  return (
    '<section class="quick ' +
    esc(cfg().quickSize) +
    '"><div class="qlabel">' +
    ic('zap', 16) +
    (db.quick.some((q) => q.group)
      ? select(
          'quickGroup',
          Object.fromEntries([['', '全部'], ...db.quick.filter((q) => q.group).map((q) => [q.group, q.group])]),
          cfg().quickGroup,
        )
      : '快捷发言') +
    '</div><div class="qwrap" style="--limit:' +
    cfg().limit +
    '">' +
    db.quick
      .filter((q) => !cfg().quickGroup || cfg().quickGroup === q.group)
      .map((q) =>
        btn(
          'quick',
          pixel(q.p) + '<span>' + esc(q.label) + '</span>',
          'phrase' + (q.clip ? ' fixed' : ''),
          (q.clip ? '固定音频 · ' : '跟随音色 · ') + q.t,
          q.id,
          'draggable="true" style="--custom:' +
            (/^[a-z]+$/.test(q.color)
              ? { mint: '#56dec2', rose: '#f18fa8', gold: '#efbb6c', violet: '#b9a0ff' }[q.color] || 'inherit'
              : 'inherit') +
            '"',
        ),
      )
      .join('') +
    icon('newQuick', 'plus', '添加快捷发言', '', 'addquick') +
    '</div>' +
    icon('settings', 'sliders-horizontal', '管理快捷发言', 'quick', 'qsettings', 16) +
    '</section>'
  )
}
function wave(r) {
  let bars = r.bars || []
  return (
    '<div class="wave" aria-hidden="true">' +
    bars.map((n) => '<i style="height:' + n + 'px"></i>').join('') +
    '</div>'
  )
}
function row(r) {
  const v = getV(r.v),
    isPlaying = playing?.id === r.id,
    saved = isStar(r),
    sample = audioOf(r)
  const label = r.file ? '导入音频' : r.name || v.name
  const line = r.label || r.t
  const state = r.interrupted ? '已停止' : r.error ? '失败' : sample ? '' : '未完成'
  return `<article data-row="${esc(r.id)}" class="${isPlaying ? 'playing' : ''}">
  ${btn('play', ic(isPlaying ? 'pause' : 'play', 15, true), 'rowPlay', isPlaying ? '停止试听' : '试听 · ' + line, r.id)}
  <div class="description"><div class="line" title="${esc(line)}">${esc(line)}${state ? '<span class="sim">' + state + '</span>' : ''}</div>
  <div class="meta">${!r.file ? '<i class="dot ' + v.src + '"></i>' : ''}<span>${esc(label)}</span>${!r.file ? '<em>·</em>' + providers[v.src] + '<em>·</em>' + languages[r.l] : ''}${r.m ? ' · ' + esc(r.m) : ''}${tab === 'favs' && r.folder ? ' · ' + esc(r.folder) : ''}${tr(r) ? ' · ' + esc(tr(r)) : ''}</div></div>
  ${!r.key ? btn('retry', '重新发送', 'textbtn', '重试', r.id) : btn('play', wave(r) + '<span>' + duration(r).toFixed(1) + 's</span>', 'previewWave', '播放音频', r.id)}
  <time>${timing(r.time)}</time>
  <div class="actions">${!sample ? '' : icon('star', 'star', saved ? '取消收藏' : '收藏', r.id, saved ? 'filled' : '', 17)}${!sample ? '' : icon('resend', 'send', '再次发送', r.id, r.wait ? 'accent' : '', 16)}${icon('more', 'ellipsis', '更多操作', r.id, '', 18)}</div>
 </article>`
}
function records() {
  const fav = tab === 'favs'
  return (
    '<section class="records"><div class="tabs">' +
    btn('tab', ic('history', 17) + '最近发言', 'tab ' + (!fav ? 'active' : ''), '', 'history') +
    btn(
      'tab',
      ic('star', 16) + '收藏夹 <small>' + db.favs.length + '</small>',
      'tab ' + (fav ? 'active' : ''),
      '',
      'favs',
    ) +
    '<div class="grow"></div>' +
    (search
      ? '<label class="find">' + ic('search', 15) + input('search', query, '搜索内容或音色', 50) + '</label>'
      : '') +
    icon('search', search ? 'x' : 'search', search ? '关闭搜索' : '搜索记录') +
    icon('filters', 'list-filter', '筛选记录', '', filter ? 'accent' : '', 18) +
    '</div>' +
    (fav
      ? '<div class="folders">' +
        pill('folder', '', '全部', !folder) +
        db.folders.map((x) => pill('folder', x, x, x === folder)).join('') +
        icon('newfolder', 'folder-plus', '新建收藏夹') +
        (folder ? icon('delFolder', 'trash-2', '移除分组并保留收藏') : '') +
        btn('import', ic('upload', 14) + '导入音频', 'textbtn import') +
        '</div>'
      : '') +
    '<div class="list">' +
    rows() +
    '</div></section>'
  )
}
let visibleRows = 45
function rows() {
  const data = db[tab].filter(
    (r) =>
      (tab !== 'favs' || !folder || folder === r.folder) &&
      (!filter || (filter === 'audio' ? audioOf(r) : getV(r.v).src === filter || (filter === 'l' && getV(r.v).src === 'g'))) &&
      [r.label, r.t, r.m, r.tags, r.memo, r.name, getV(r.v).name, providers[getV(r.v).src], tr(r)]
        .join(' ')
        .toLowerCase()
        .includes(query.toLowerCase()),
  )
  return (
    data.slice(0, visibleRows).map(row).join('') +
      (data.length > visibleRows ? btn('moreRows', '加载更多', 'soft') : '') ||
    '<div class="empty">' +
      ic(tab === 'history' ? 'history' : 'star', 26) +
      (query || filter
        ? '没有匹配的记录'
        : tab === 'favs'
          ? '点发言旁的星标，收藏这一版声音'
          : cfg().saveHistory
            ? '发送后，记录会显示在这里'
            : '已关闭发言记录') +
      '</div>'
  )
}
function draw(focus = false, reset = false) {
  listSizer.disconnect()
  const scroll = reset ? 0 : $('.list')?.scrollTop || 0,
    quickScroll = $('.qwrap')?.scrollTop || 0
  const typed = document.activeElement?.id === 'compose',
    pos = $('#compose')?.selectionStart
  document.body.classList.toggle('light', cfg().light)
  $('#root').className = (mini ? 'mini ' : '') + (!cfg().records ? 'nodata ' : '')
  $('#root').innerHTML =
    titlebar() +
    '<div class="work">' +
    hero() +
    compose() +
    '<div id="pending"></div>' +
    quickBar() +
    (!mini && cfg().records ? records() : '') +
    '</div>' +
    footer()
  if ($('.list')) {
    fitList($('.list'))
    listSizer.observe($('.list'))
    $('.list').scrollTop = scroll
  }
  if ($('.qwrap')) $('.qwrap').scrollTop = quickScroll
  {
    if ((focus || typed) && !page) {
      $('#compose').focus({ preventScroll: true })
      if (typed && pos != null && !focus) $('#compose').setSelectionRange(pos, pos)
      else $('#compose').setSelectionRange(draft.length, draft.length)
    }
    refresh()
  }
}
function fitList(el) {
  const height = el.clientHeight
  if (!height) return
  const n = Math.max(1, Math.round(height / (innerWidth < 530 ? 70 : 68)))
  el.style.setProperty('--rh', Math.min(84, Math.max(56, height / n)) + 'px')
}
const listSizer = new ResizeObserver((entries) => entries.forEach((e) => fitList(e.target)))
function refresh() {
  if (!$('#live')) return
  $('#live').textContent = stateLabel()
  $('.indicator').classList.toggle('busy', !!(playing || job))
  $('#pending').innerHTML =
    job || ready
      ? '<div class="pending">' +
        ic(job ? 'loader-circle' : 'audio-lines', 16) +
        '<b>' +
        (job ? '本地生成中' : '待发送') +
        '</b><span>' +
        esc((job || ready).t) +
        '</span>' +
        (ready
          ? icon('readyplay', playing?.id === ready.id ? 'square' : 'headphones', '试听已生成内容') +
            icon(
              'star',
              'star',
              isStar(ready) ? '取消收藏' : '收藏这次生成',
              ready.id,
              isStar(ready) ? 'filled' : '',
            ) +
            btn('readysend', '发送', 'soft small')
          : '') +
        icon('discard', 'x', '丢弃本地任务') +
        '</div>'
      : ''
  $('.stop')?.classList.toggle('active', !!tasks.size)
  $$('.rowPlay').forEach((el) => {
    const a = el.dataset.val === playing?.id
    el.closest('article').classList.toggle('playing', a)
    el.innerHTML = ic(a ? 'pause' : 'play', 15, true)
    el.title = a ? '停止试听' : '试听 · ' + (item(el.dataset.val)?.t || '')
    el.setAttribute('aria-label', el.title)
  })
  syncAuditions()
  markCache()
  $('.indicator').classList.toggle('offline', !isReady)
  if ($('#latency')) $('#latency').textContent = cfg().latency && latency ? '首段 ' + latency : '使用帮助'
  $('#progress').style.width = '0'
}
function updateRows() {
  if (!$('.list')) return
  $('.list').innerHTML = rows()
  $('.tab small').textContent = db.favs.length
}
