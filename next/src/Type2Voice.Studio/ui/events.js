function saveForm() {
  if (editor.type === 'v5') return v5Save()
  const { type, id } = editor,
    err = (m) => {
      $('#err').textContent = m
    }
  if (type === 'credentials') {
    let value = $('#credential').value.trim()
    if (!value) return err('请输入密钥')
    $('#credential').value = ''
    post('credential', { src: id, value })
    return
  } else if (type === 'preset') {
    const name = $('#presetName').value.trim()
    db.presets ??= {}
    if (!name || name in db.presets) return err('请输入新名称')
    const fields = [
      'voices',
      'languages',
      'quick',
      'speed',
      'volume',
      'device',
      'records',
      'mode',
      'monitor',
      'light',
      'latency',
      'quickSize',
      'limit',
      'top',
      'opacity',
    ]
    db.presets[name] = {
      voice: db.voice,
      lang: db.lang,
      mood: db.mood,
      quick: structuredClone(db.quick),
      config: Object.fromEntries(fields.map((k) => [k, cfg()[k]])),
    }
  } else if (type === 'vEdit') {
    let n = $('#vLabel').value.trim()
    if (!n) return err('请输入名称')
    getV(id).name = n
  } else if (type === 'mmModel') {
    let n = $('#mmModel').value.trim()
    if (!/^[a-z0-9_.-]+$/i.test(n)) return err('请填写模型 ID')
    cfg().mmModel = n
  } else if (type === 'glossary') {
    let value = $('#glossary').value.trim()
    if (value.split('\n').some((x) => x.trim() && x.split('|').length !== 3)) return err('每行需用两个 | 分隔')
    cfg().glossary = value
  } else if (type === 'trim') {
    const r = item(id),
      start = Number($('#lo').value),
      end = Number($('#hi').value)
    if (!Number.isFinite(start + end) || start < 0 || end > r.seconds + 0.001 || end - start < 0.05)
      return err('请填写有效的起止秒数')
    post('trim', { key: r.key, start, end, name: r.label || r.t })
    return
  } else if (type === 'quick') {
    const q = db.quick.find((q) => q.id === id),
      clip = q?.clip || editor.clip,
      t = clip?.t || $('#qText')?.value.trim()
    if (!t) return err('请输入发言内容')
    const label = $('#qName').value.trim() || t.slice(0, 10)
    const fields = {
      t,
      label,
      group: $('#qGroup').value.trim(),
      color: $('[data-select=qColor]').value,
      p: Number($('[data-select=qIcon]').value),
    }
    if (q) Object.assign(q, fields)
    else db.quick.push({ ...fields, id: uid(), clip: clip ? { ...clip } : null })
    cfg().quickGroup = ''
    toast(cfg().quick ? '已保存快捷发言' : '快捷发言已保存，可在设置中开启显示')
  } else if (type === 'folder') {
    const n = $('#fName').value.trim()
    if (!n || db.folders.includes(n) || n === '全部') return err('请输入不重复的收藏夹名称')
    db.folders.push(n)
    folder = n
    toast('已创建收藏夹，点击收藏旁的更多按钮即可移入')
  } else if (type === 'favorite') {
    let r = db.favs.find((f) => f.id === id)
    if (!r) return err('请先收藏这条发言')
    r.label = $('#fLabel').value.trim() || r.t
    r.folder = $('[data-select=fFolder]').value
    r.memo = $('#memo').value
    r.tags = $('#tags').value
    if (folder) folder = r.folder
    toast('已保存到' + (r.folder ? '「' + r.folder + '」' : '收藏夹'))
  } else if (type === 'voice') {
    let name = $('#vName').value.trim(),
      vid = $('#vId').value.trim(),
      src = $('[data-select=src]').value
    if (!name || !vid) return err('请填写名称和音色 ID')
    const hidden = voices().find((v) => v.hidden && v.vid === vid && v.src === src)
    if (hidden) {
      hidden.hidden = false
      hidden.name = name
      useVoice(hidden.id)
      return
    }
    if (voices().some((v) => !v.hidden && v.src === src && (v.name === name || v.vid === vid)))
      return err('该服务中已有相同名称或 ID')
    let v = { id: uid(), vid, src, name, speed: 1, vol: 100, star: false, type: '自定义' }
    db.voices.push(v)
    voiceFilter = 'all'
    vQuery = ''
    toast('已添加并选用 ' + name)
    useVoice(v.id)
    return
  } else if (type === 'clear') {
    db.history = []
    toast('最近发言已清空')
  }
  editor = null
  save()
  draw()
  panel()
  preload()
  adapt()
}
function changeTab(n) {
  tab = n
  folder = ''
  query = ''
  filter = ''
  search = false
  draw(false, true)
  if (n === 'favs') post('warmPreview')
}
function reorderVoice(from, to) {
  const move = (list, identity) => {
    const i = list.findIndex((v) => identity(v) === from),
      j = list.findIndex((v) => identity(v) === to)
    if (i >= 0 && j >= 0 && i !== j) list.splice(j, 0, list.splice(i, 1)[0])
  }
  move(db.voices, (v) => v.id)
  move(db.recent, (id) => id)
  save()
  panel()
}
function reorder(from, to) {
  let i = db.quick.findIndex((q) => q.id === from)
  if (i < 0 || i === to || to < 0 || to >= db.quick.length) return
  db.quick.splice(to, 0, db.quick.splice(i, 1)[0])
  save()
  draw()
  panel()
}
function handle(action, val, el) {
  const c = cfg(),
    v = cur(),
    r = item(val),
    q = db.quick.find((q) => q.id === val)
  switch (action) {
    case 'v5New':
      v5Edit()
      return
    case 'v5Pick':
      post('v5Pick', {field:val})
      return
    case 'v5Warm':
    case 'v5Unload':
    case 'v5Edit':
      post(action, {id:val})
      return
    case 'dismiss':
      dismiss()
      return
    case 'settings':
      settings(val || 'appearance')
      if ($('.content')) $('.content').scrollTop = 0
      return
    case 'mini':
      mini = !mini
      save()
      draw(true)
      adapt()
      return
    case 'close':
      post('close')
      return
    case 'collapse':
      post('hide')
      return
    case 'quit':
      post('quit')
      return
    case 'pin':
      c.top = !c.top
      save()
      draw()
      adapt()
      return
    case 'credentials':
    case 'mmModel':
    case 'glossary':
    case 'trim':
    case 'vEdit':
    case 'preset':
      edit(action, val)
      return
    case 'delKey':
      post('credential', { src: val, remove: true })
      return
    case 'root':
    case 'devices':
    case 'clearCache':
    case 'backup':
      post(action)
      return
    case 'restoreBackup':
      post('restore')
      return
    case 'exportAll':
      if (!db.favs.length) return toast('还没有收藏')
      post('exportAll', { items: db.favs.map((x) => ({ name: x.label || x.t, key: x.key })) })
      return
    case 'prepare':
      prepare()
      closeLayers()
      return
    case 'moreRows':
      visibleRows += 45
      updateRows()
      return
    case 'retry':
      send(r.t)
      return
    case 'delFolder':
      db.folders = db.folders.filter((n) => n !== folder)
      for (const x of db.favs) if (x.folder === folder) x.folder = ''
      folder = ''
      save()
      draw()
      return
    case 'delPreset':
      delete db.presets[val]
      save()
      panel()
      return
    case 'loadPreset': {
      const x = db.presets[val]
      db.lang = x.lang
      db.mood = x.mood
      db.quick = structuredClone(x.quick)
      Object.assign(c, x.config)
      c.quickGroup = ''
      useVoice(getV(x.voice).hidden ? db.voice : x.voice)
      post('height', { compact: !c.records, height: c.records ? 780 : 405 })
      return
    }
    case 'vDelete': {
      const alt = voices().find((x) => x.id !== val && !x.hidden)
      if (!alt || val === 'lu') return toast('请保留本地模型及至少一个可用音色')
      getV(val).hidden = true
      if (getV(val).src === 'g') {
        v5Linked.delete(getV(val).vid)
        post('v5Forget', {id:getV(val).vid})
      }
      if (db.voice === val) useVoice(alt.id)
      else {
        editor = null
        save()
        panel()
      }
      return
    }
    case 'library':
      post('warmPreview')
      expandForDialog()
      page = 'library'
      editor = null
      voiceFilter = 'all'
      vQuery = ''
      panel()
      $('#vsearch').focus()
      return
    case 'pick':
      useVoice(val)
      return
    case 'vstar':
      getV(val).star = !getV(val).star
      save()
      panel()
      return
    case 'voiceFilter':
      voiceFilter = val
      panel()
      $('#voiceList').scrollTop = 0
      return
    case 'audition':
      previewVoice(val)
      return
    case 'lang':
      if (local() && val !== 'C') return
      db.lang = val
      save()
      draw(true)
      preload()
      return
    case 'speed':
    case 'moods':
    case 'filters':
      pop(el, action)
      return
    case 'popselect':
      if (popup === 'speed' || popup === 'moods') invalidateAuto()
      if (popup === 'speed') v.speed = Number(val.slice(1))
      if (popup === 'moods') db.mood = val
      if (popup === 'filters') filter = val
      dismiss()
      save()
      draw()
      preload()
      return
    case 'mute':
      if (v.vol) {
        v.lastVol = v.vol
        v.vol = 0
      } else v.vol = v.lastVol || 100
      volume()
      save()
      draw()
      return
    case 'toggle':
      if (val === 'startup') {
        post('startup', { on: !c.startup })
        return
      }
      if (val === 'monitor' && !c.monitor && !c.phones) return toast('请先选择耳机设备')
      c[val] = !c[val]
      volume()
      save()
      draw()
      panel()
      adapt()
      if (val === 'records') post('height', { compact: false })
      if (val === 'monitor' && c.monitor) post('warmPreview')
      return
    case 'submit':
      submit()
      return
    case 'stop':
      halt()
      toast('已停止')
      $('#compose').focus()
      return
    case 'previewLanguage':
      previewLanguage(val)
      return
    case 'discard':
      if (job) {
        cancelOne(job.ticket)
        const t = tasks.get(job.ticket)
        if (t) t.cancelled = t.cancelledByUser = true
      }
      if (ready && playing?.id === ready.id) cancelOne(playing.ticket)
      job = null
      ready = null
      save()
      refresh()
      adapt()
      return
    case 'readyplay':
      playback(ready)
      return
    case 'readysend':
      if (ready) {
        if (playing?.id === ready.id) cancelOne(playing.ticket)
        if (send(ready.t, ready)) ready = null
        save()
        refresh()
        adapt()
      }
      return
    case 'quick':
      if (q && send(q.t, q.clip)) $('#compose').focus()
      return
    case 'tab':
      changeTab(val)
      return
    case 'search':
      search = !search
      query = ''
      draw()
      if (search) $('#search').focus()
      return
    case 'star':
      if (!r) return
      if (isStar(r)) {
        db.favs = db.favs.filter((f) => f.id !== val)
        toast('已取消收藏')
      } else {
        db.favs.unshift({ ...r })
        toast('已保存到收藏夹')
      }
      if (editor) closeLayers()
      save()
      draw()
      return
    case 'resend':
      send(r.t, r)
      return
    case 'play':
      if (playing?.id === val) cancelOne(playing.ticket)
      else playback(r)
      return
    case 'remove':
      db.history = db.history.filter((x) => x.id !== val)
      closeLayers()
      save()
      draw()
      toast('已从最近发言删除')
      return
    case 'regenerate':
      closeLayers()
      send(r.t, null, true)
      return
    case 'editText':
      draft = r.t
      closeLayers()
      draw(true)
      return
    case 'export':
      download(r)
      return
    case 'newfolder':
      edit('folder')
      return
    case 'folder':
      folder = val
      draw(false, true)
      return
    case 'organize':
      edit('favorite', val)
      return
    case 'gotoFav':
      c.records = true
      mini = returnMini = false
      save()
      closeLayers()
      changeTab('favs')
      adapt()
      post('height', { compact: false })
      return
    case 'import':
      importAudio()
      return
    case 'up':
    case 'down':
      reorder(val, db.quick.indexOf(q) + (action === 'up' ? -1 : 1))
      return
    case 'delq':
      db.quick = db.quick.filter((x) => x.id !== val)
      c.quickGroup = ''
      save()
      draw()
      panel()
      preload()
      adapt()
      toast('已移除快捷按钮')
      return
    case 'newQuick':
      edit('quick')
      return
    case 'chooseClip':
      edit('clips')
      return
    case 'editq':
      edit('quick', val)
      return
    case 'clip':
      edit('quick', '', r)
      return
    case 'addVoice':
      edit('voice')
      return
    case 'saveEditor':
      saveForm()
      return
    case 'model':
      loadModel(!activeModel())
      panel()
      return
    case 'more':
    case 'about':
    case 'clear':
      edit(action, val)
      return
  }
}
document.addEventListener('click', (e) => {
  let el = e.target.closest('[data-do]')
  if (popup && !e.target.closest('.popup')) {
    const sameButton = popup === el?.dataset.do
    dismiss()
    if (sameButton) return
  }
  if (e.target.hasAttribute('data-dismiss')) {
    dismiss()
    return
  }
  if (!el || el.disabled) return
  handle(el.dataset.do, el.dataset.val, el)
})
document.addEventListener('contextmenu', (e) => {
  const el = e.target.closest('[data-do=quick]')
  if (el) {
    e.preventDefault()
    edit('quick', el.dataset.val)
  }
})
document.addEventListener('input', (e) => {
  const el = e.target
  if (el.id === 'compose') {
    draft = el.value
    $('.count').textContent = draft.length + ' / 500'
  }
  if (el.id === 'monitorVolume') {
    cfg().monitorVolume = Number(el.value)
    el.style.setProperty('--pct', el.value + '%')
    volume()
    return
  }
  if (el.id === 'volume') {
    cur().vol = Number(el.value)
    volume()
    $('#volumeVal').textContent = el.value + '%'
    el.style.setProperty('--pct', el.value / 1.5 + '%')
    $('[data-do=mute]').innerHTML = ic(cur().vol ? 'volume-2' : 'volume-x', 18)
  }
  if (el.id === 'vsearch') {
    vQuery = el.value
    $('#voiceList').innerHTML = voiceEntries()
    syncAuditions()
  }
  if (el.id === 'search') {
    query = el.value
    updateRows()
  }
})
document.addEventListener('change', (e) => {
  const el = e.target,
    k = el.dataset.select
  if (el.id === 'volume' || el.id === 'monitorVolume') {
    save()
    return
  }
  if (k === 'src' && el.value === 'g') return v5Edit()
  if (!k || editor) return
  if (k === 'lang') db.lang = el.value
  else if (k === 'mood') db.mood = el.value
  else
    cfg()[k] = ['keep', 'limit', 'days', 'mb', 'opacity', 'autoLimit', 'idle'].includes(k)
      ? Number(el.value)
      : el.value
  if (k === 'mode') halt()

  if (['localMode', 'output', 'hardware', 'quality', 'idle', 'mood'].includes(k)) invalidateAuto()
  if (k === 'output' || k === 'phones') {
    if (k === 'phones') cfg().phonesSelected = true
    if (cfg().output === cfg().phones) {
      cfg().phones = ''
    }
    if (!cfg().phones) cfg().monitor = false
    volume()
    post('config', { output: cfg().output, phones: cfg().phones })
    if (k === 'phones' && cfg().phones) post('warmPreview')
  }
  if (k === 'hardware' || k === 'idle') loadModel(false)
  save()
  draw()
  panel()
  preload()
  adapt()
})
document.addEventListener('keydown', (e) => {
  if (!db || e.isComposing || e.keyCode === 229) return
  if (e.key === 'Escape') {
    e.preventDefault()
    if (page || editor || popup) dismiss()
    else if (search && e.target.id === 'search') {
      search = false
      query = ''
      draw(true)
    } else if (mini && !tasks.size) {
      mini = false
      save()
      draw(true)
      adapt()
    } else halt()
  } else if (e.key === 'Enter' && !e.shiftKey && !e.repeat) {
    if (e.target.id === 'compose') {
      e.preventDefault()
      submit()
    } else if (editor && e.target.tagName === 'INPUT' && $('#err')) {
      e.preventDefault()
      saveForm()
    }
  } else if (e.key === 'Tab' && (editor || page)) {
    const els = [...$$('.veil').at(-1).querySelectorAll('input,textarea,button:not(:disabled),select')]
    if (
      !els.includes(document.activeElement) ||
      (e.shiftKey && e.target === els[0]) ||
      (!e.shiftKey && e.target === els.at(-1))
    ) {
      e.preventDefault()
      els[e.shiftKey ? els.length - 1 : 0].focus()
    }
  }
})
let dragged
const target = (e) => e.target.closest('[data-q],[data-do=quick],[data-voice]')
const draggedId = (el) => el?.dataset.q || el?.dataset.val || el?.dataset.voice
document.addEventListener('dragstart', (e) => {
  dragged = draggedId(target(e))
  if (dragged) e.dataTransfer.setData('text/plain', dragged)
})
document.addEventListener('dragover', (e) => {
  if (dragged && target(e)) e.preventDefault()
})
document.addEventListener('drop', (e) => {
  if (dragged && target(e)) {
    e.preventDefault()
    if (target(e).dataset.voice) reorderVoice(dragged, target(e).dataset.voice)
    else
      reorder(
        dragged,
        db.quick.findIndex((q) => q.id === draggedId(target(e))),
      )
  }
  dragged = null
})
document.addEventListener('dragend', () => (dragged = null))
let resizeTimer
window.addEventListener('resize', () => {
  if (popup) dismiss()
  if (db && (mini || !cfg().records)) {
    clearTimeout(resizeTimer)
    resizeTimer = setTimeout(adapt, 45)
  }
})
post('init')
