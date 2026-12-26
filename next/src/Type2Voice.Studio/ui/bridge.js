const host = window.chrome.webview
const post = (cmd, data = {}) => host.postMessage({ cmd, ...data })
const tasks = new Map(),
  cached = new Set()
let devices = [],
  keys = {},
  rootPath = '',
  isReady = false,
  latency = '',
  notice = '',
  prepared = [],
  preloadStamp = '',
  cacheRevision = 0
const deviceName = (id) => devices.find((d) => d.id === id)?.name || '未连接'
const activeModel = () => /加载中|就绪|合成中|正在/.test(model)
const volume = () =>
  post('volume', { gain: cur().vol / 100, listen: cfg().monitorVolume / 100, monitor: cfg().monitor })
const params = () => ({ device: cfg().hardware, idle: +cfg().idle })
function trimHistory() {
  let used = 0,
    seen = new Set(db.favs.map((r) => r.key).concat(db.quick.map((q) => q.clip?.key)))
  db.history = db.history.filter((r, i) => {
    if (i >= +cfg().keep || (+cfg().days && Date.now() - r.time > cfg().days * 86400000)) return false
    if (r.key && !seen.has(r.key)) {
      used += r.seconds * 96000
      seen.add(r.key)
    }
    return used <= cfg().mb * 1048576
  })
}
function save() {
  db.ready = ready
  db.mini = mini || returnMini
  trimHistory()
  if (db.preparedLocal)
    db.preparedLocal = db.preparedLocal.filter((r) => db.quick.some((q) => !q.clip && q.t === r.t))
  post('save', { state: db })
}
function adapt() {
  const c = cfg()
  document.body.classList.toggle('floating', mini)
  post('window', { mini, top: c.top, opacity: +c.opacity, tray: c.closeTray })
  if (!mini && (c.records || page || editor)) return
  requestAnimationFrame(() => {
    if (!mini && (c.records || page || editor)) return
    const nodes = $$('header,footer,.work>section,#pending')
    const height = nodes.reduce((n, el) => n + el.offsetHeight + parseFloat(getComputedStyle(el).marginTop), 0)
    post('height', { height: height + (mini ? 10 : 24), compact: !c.records })
  })
}
function makeJob(r, preview, prepare, force = false) {
  const v = getV(r.v),
    c = cfg()
  return {
    ticket: uid(),
    text: r.t,
    source: v.src,
    voice: v.vid,
    lang: r.l,
    speed: r.rate,
    model: c.mmModel,
    region: c.region,
    glossary: c.glossary,
    mood: r.m || '自动',
    quality: (r.quality || c.quality) === 'best',
    clip: r.key || '',
    preview,
    mode: c.mode,
    force,
    prepare,
    localOnly: c.ttsOnly,
  }
}
function entry(t, v = cur(), l = db.lang) {
  return {
    id: uid(),
    v: v.id,
    name: v.name,
    src: v.src,
    l,
    t: t.trim(),
    m: v.src === 'l' ? db.mood : '',
    time: Date.now(),
    rate: v.speed,
  }
}
function localMatch(t) {
  return [...(db.preparedLocal || []), ...db.history, ...db.favs].find(
    (x) =>
      !x.file &&
      x.v === db.voice &&
      x.t === t &&
      x.rate === cur().speed &&
      x.m === db.mood &&
      x.key &&
      x.quality === cfg().quality,
  )
}
function preload() {
  const stamp = JSON.stringify([
    db.voice,
    db.lang,
    db.mood,
    cfg().quality,
    cur().speed,
    cfg().mmModel,
    cfg().region,
    cfg().glossary,
    db.quick.map((q) => [q.t, q.id, q.clip?.key]),
  ])
  if (stamp === preloadStamp) return
  preloadStamp = stamp
  cached.clear()
  cacheRevision++
  const items = db.quick.map((q) => ({
    ...makeJob(q.clip || (local() && localMatch(q.t)) || entry(q.t), false, true),
    ticket: cacheRevision + '|' + q.id,
  }))
  post('preload', { items })
}
function prepare() {
  if (job || prepared.length || [...tasks.values()].some((t) => t.batch)) return toast('已有准备任务')
  if (db.quick.filter((q) => !q.clip).length > 48) return toast('批量准备最多支持 48 条动态快捷发言')
  if (local() && db.quick.some((q) => !q.clip && q.t.length > 72))
    return toast('本地快捷发言最多 72 字，请缩短后重试')
  prepared = db.quick
    .filter((q) => !q.clip && !cached.has(q.id))
    .map((q) => ({ r: { ...entry(q.t), quality: cfg().quality }, id: q.id }))
  if (!prepared.length) return toast('所有快捷发言均已就绪')
  nextPrepare()
}
function nextPrepare() {
  const q = prepared.shift()
  if (!q) {
    preloadStamp = ''
    preload()
    toast('快捷发言已准备好')
    return
  }
  start(q.r, false, true, false, q.id)
}
function cancelOne(ticket) {
  if (ticket) post('stop', { ticket })
}
function halt() {
  prepared = []
  post('stop')
  for (const t of tasks.values()) t.cancelled = true
  playing = null
  job = null
  notice = '已停止'
  refresh()
  adapt()
}
function invalidateAuto() {
  for (const t of tasks.values()) if (t.prepare) t.stale = true
}
function start(r, preview = false, prepare = false, force = false, batch = '') {
  const j = makeJob(r, preview, prepare, force)
  if (!prepare) invalidateAuto()
  if (!preview && !prepare && j.mode === 'now') {
    for (const t of tasks.values()) if (!t.preview && !t.prepare) t.cancelled = true
  }
  const t = {
    ticket: j.ticket,
    r,
    preview,
    prepare,
    batch,
    stale: prepare && tasks.size > 0,
    stage: batch ? '准备快捷发言' : prepare ? '本地生成中' : preview ? '准备试听' : '等待播报',
    start: Date.now(),
  }
  tasks.set(j.ticket, t)
  notice = ''
  if (prepare && !batch) job = { ...r, ticket: j.ticket }
  post('play', { job: j, ticket: j.ticket, ...params() })
  refresh()
  if (prepare) adapt()
  return true
}
function addRecord(r) {
  if (cfg().saveHistory) {
    db.history.unshift(r)
    save()
    if ($('.list')) {
      updateRows()
      if (tab === 'history' && !search) $('.list').scrollTop = 0
    }
  }
}
function send(t, clip = null, regen = false) {
  if (!t.trim()) {
    toast('先输入一句话')
    $('#compose')?.focus()
    return false
  }
  if (!clip && local()) {
    if (job || ready) {
      toast('请先发送、收藏或丢弃上次本地生成')
      return false
    }
    if (t.length > 72) {
      toast('本地模型每次最多输入 72 个字符')
      return false
    }
    const r = entry(t)
    const exist = localMatch(r.t)
    if (exist && !regen) {
      if (cfg().localMode === 'auto' && !tasks.size) return send(t, exist)
      ready = { ...exist, id: uid(), time: Date.now() }
      save()
      refresh()
      adapt()
      toast('已找到同一版本，可试听后发送')
      return true
    }
    r.quality = cfg().quality
    return start(r, false, true, regen)
  }
  if (!cfg().output) {
    toast('请先在设置里选择发送设备')
    return false
  }
  if (clip && !clip.key) {
    toast('这条记录没有完整音频，请重新生成')
    return false
  }
  if (
    cfg().mode !== 'now' &&
    [...tasks.values()].filter((t) => !t.preview && !t.prepare && !t.cancelled).length >= 6
  ) {
    toast('队列已满，请稍候')
    return false
  }
  const r = clip ? { ...clip, id: uid(), time: Date.now(), folder: '', error: '', interrupted: false } : entry(t)
  return start(r, false, false, regen)
}
function submit() {
  if (!send(draft)) return
  draft = ''
  $('#compose').value = ''
  $('.count').textContent = '0 / 500'
  $('#compose').focus()
}
function playback(r) {
  if (!r?.key) {
    toast('没有完整音频，打开更多操作可重新生成')
    return
  }
  const prev = [...tasks.values()].find((t) => t.preview && t.r.id === r.id)
  if (prev) {
    cancelOne(prev.ticket)
    return
  }
  if (!cfg().phones) {
    toast('请先设置耳机试听设备')
    return
  }
  start(r, true)
}
function previewLanguage(lang) {
  if (!cfg().phones) return toast('请先在「音频与播报」设置试听设备')
  const r = entry('收到', cur(), lang)
  r.id = 'language-' + lang
  const prev = [...tasks.values()].find((t) => t.preview && t.r.id === r.id)
  if (prev) cancelOne(prev.ticket)
  else start(r, true)
}
function previewVoice(id) {
  const v = getV(id),
    idv = 'v' + id
  const prev = [...tasks.values()].find((t) => t.preview && t.r.id === idv)
  if (prev) {
    cancelOne(prev.ticket)
    return
  }
  if (!cfg().phones) {
    toast('请在「音频与播报」中选择试听设备')
    return
  }
  let saved = v.src !== 'g' && [...db.favs, ...db.history].find(
    (r) => r.v === id && r.key && !r.file && r.l === 'C' && r.rate === v.speed,
  )
  const r = saved ? { ...saved } : entry('你好，很高兴认识你。', v, 'C')
  r.id = idv
  start(r, true)
}
function useVoice(id) {
  invalidateAuto()
  for (const t of tasks.values()) if (t.preview) cancelOne(t.ticket)
  db.voice = id
  db.recent = [id, ...db.recent.filter((x) => x !== id)].slice(0, 4)
  if (local()) {
    if (db.lang !== 'C') {
      db.lang = 'C'
      toast('四时小路目前支持中文，已切换为中文')
    }
    if (!activeModel()) loadModel()
  } else if (cur().src === 'g') {
    if (!v5Linked.has(cur().vid)) toast('请在「本地模型」中重新关联 V5 权重')
  } else if (!keys[cur().src]) toast('尚未设置' + providers[cur().src] + '密钥，已缓存内容仍可使用')
  save()
  volume()
  closeLayers()
  draw(true)
  preload()
  adapt()
}
function loadModel(on = true) {
  model = on ? '加载中' : '正在释放'
  post('model', { on, ...params() })
  refresh()
}
function stateLabel() {
  const work = [...tasks.values()].filter((t) => !t.cancelled)
  const active = work.find((t) => t.ticket === playing?.ticket) || work[0]
  if (active) return active.stage + (work.length > 1 ? ' · ' + work.length + ' 项' : '')
  if (ready) return '待发送'
  if (!isReady) return '设备未连接'
  if (local()) return '本地 · ' + model
  if (cur().src === 'g') return notice || '本地 · ' + v5Label(cur())
  return notice || '就绪'
}
function syncAuditions() {
  for (const el of document.querySelectorAll('[data-do="previewLanguage"]')) {
    const wait = [...tasks.values()].some((t) => t.preview && t.r.id === 'language-' + el.dataset.val)
    el.innerHTML = ic(wait ? 'square' : 'play', 15)
  }
  $$('[data-do="audition"]').forEach((el) => {
    const id = el.dataset.val
    const wait = [...tasks.values()].some((t) => t.preview && t.r.id === 'v' + id)
    el.innerHTML =
      ic(wait ? 'square' : 'play', 14) + (el.classList.contains('soft') ? (wait ? '停止试听' : '耳机试听') : '')
    el.title = wait ? '停止试听' : '仅耳机试听 · 首次合成可能使用额度'
  })
}
function markCache() {
  $$('.phrase').forEach((b) => b.classList.toggle('warm', cached.has(b.dataset.val)))
}
function finish(msg, t) {
  const r = t.r
  if (playing?.ticket === t.ticket) playing = null
  if (job?.ticket === t.ticket) job = null
  if (msg.type !== 'done' || t.cancelled) {
    if (t.batch) {
      prepared = []
      preloadStamp = ''
      preload()
    }
    const error = t.cancelled || msg.type === 'cancelled' ? '' : msg.error || '播报失败'
    if (error) {
      toast(error, 4600)
      notice = '操作失败'
    }
    if (!t.preview && !t.batch && !t.cancelledByUser) {
      if (!r.key && error && !draft) {
        draft = r.t
        if ($('#compose')) {
          $('#compose').value = draft
          $('.count').textContent = draft.length + ' / 500'
        }
      }
      addRecord({ ...r, error, interrupted: !error })
    }
  } else if (t.batch) {
    if (r.src === 'l') {
      Object.assign(r, { key: msg.clip, seconds: msg.seconds, bars: msg.bars })
      db.preparedLocal = [r, ...(db.preparedLocal || []).filter((x) => x.t !== r.t)].slice(0, 48)
      save()
    }
    nextPrepare()
  } else if (!t.preview) {
    if (!r.key)
      Object.assign(r, { key: msg.clip, translated: msg.translated, seconds: msg.seconds, bars: msg.bars })
    if (t.prepare) {
      if (
        !t.stale &&
        cfg().localMode === 'auto' &&
        db.voice === r.v &&
        Date.now() - t.start <= cfg().autoLimit * 1000 &&
        !tasks.size &&
        send(r.t, r)
      )
        return
      ready = r
      save()
      toast('本地合成完成，试听后可发送或收藏')
    } else {
      addRecord(r)
      notice = msg.cached ? '已播报 · 缓存' : '播报完成'
      if (db.quick.some((q) => q.t === r.t)) {
        preloadStamp = ''
        preload()
      }
    }
  }
  refresh()
  adapt()
}
function handleHost(msg) {
  if (msg.type === 'init') {
    db = msg.state
    v5Linked.clear()
    for (const id of msg.linked || []) v5Linked.add(id)
    returnMini = false
    devices = msg.devices
    keys = msg.keys
    rootPath = msg.root
    mini = !!db.mini
    ready = db.ready || null
    trimHistory()
    draw(true)
    adapt()
    volume()
    preload()
    save()
    if (cfg().warm) loadModel()
    return
  }
  if (!db) return
  if (msg.type.startsWith('v5')) return v5Message(msg)
  if (msg.type === 'error' && editor?.type === 'v5') {
    editor.saving = false
    $('#err').textContent = msg.error
    $('#err').scrollIntoView({block:'nearest'})
    return
  }
  if (
    msg.type === 'started' ||
    msg.type === 'stage' ||
    msg.type === 'done' ||
    msg.type === 'failed' ||
    msg.type === 'cancelled'
  ) {
    let t = tasks.get(msg.ticket)
    if (!t) return
    if (msg.type === 'stage') {
      t.stage = msg.stage
      refresh()
      return
    }
    if (msg.type === 'started') {
      if (t.cancelled) return
      t.stage = t.preview ? '正在试听' : '正在播报'
      playing = { r: t.r, id: t.r.id, ticket: t.ticket, preview: t.preview, start: performance.now() }
      latency = msg.ms + ' ms'
      refresh()
      return
    }
    tasks.delete(msg.ticket)
    finish(msg, t)
    return
  }
  if (msg.type === 'cached') {
    const [revision, id] = msg.ticket.split('|')
    if (+revision === cacheRevision && msg.ok) {
      cached.add(id)
      markCache()
    }
    return
  }
  if (msg.type === 'stopped') {
    halt()
    return
  }
  if (msg.type === 'focus') {
    $('#compose')?.focus()
    return
  }
  if (msg.type === 'output') {
    isReady = msg.ok
    refresh()
    return
  }
  if (msg.type === 'keys') {
    keys = msg.keys
    editor = null
    panel()
    toast('已更新 Windows 凭据')
    return
  }
  if (msg.type === 'model') {
    model = msg.value
    refresh()
    if (page === 'settings' && aside === 'local' && !editor) panel()
    return
  }
  if (msg.type === 'root') {
    rootPath = msg.root
    panel()
    return
  }
  if (msg.type === 'devices') {
    devices = msg.devices
    if (!editor) {
      draw()
      if (page) panel()
    }
    return
  }
  if (msg.type === 'startup') {
    cfg().startup = msg.on
    save()
    panel()
    return
  }
  if (msg.type === 'imported') {
    let r = { ...msg.row, id: uid(), v: db.voice, l: 'C', rate: 1, file: true, folder, time: Date.now() }
    db.favs.unshift(r)
    query = ''
    filter = ''
    save()
    closeLayers()
    tab = 'favs'
    draw(false, true)
    toast('音频已加入收藏夹')
    return
  }
  if (msg.type === 'cleared') {
    db.preparedLocal = []
    save()
    preloadStamp = ''
    cached.clear()
    preload()
    toast('临时缓存已清空')
    return
  }
  if (msg.type === 'notice' || msg.type === 'error') toast(msg.text || msg.error, 4500)
}
host.addEventListener('message', (e) => handleHost(e.data))
setInterval(() => {
  if (!playing || !$('#progress')) return
  const f = Math.min(
    1,
    (performance.now() - playing.start) / 1000 / (playing.r.seconds || Math.max(1, playing.r.t.length * 0.25)),
  )
  $('#progress').style.width = f * 100 + '%'
  $$('.playing .wave i').forEach((e, i) => e.classList.toggle('heard', i < 48 * f))
}, 65)
function importAudio() {
  post('import')
}
function download(r) {
  post('export', { key: r.key })
}
