function head(t) {
  return (
    '<div class="heading"><h2>' + t + '</h2><div class="grow"></div>' + icon('dismiss', 'x', '关闭') + '</div>'
  )
}
let returnMini = false
function expandForDialog() {
  if (mini) {
    returnMini = true
    mini = false
    draw()
    adapt()
  }
  if (!cfg().records) post('height', { compact: false })
}
function restoreWindow() {
  if (returnMini) {
    returnMini = false
    mini = true
    draw(true)
  }
  adapt()
}
function closeLayers() {
  page = ''
  editor = null
  popup = ''
  $('#layers').innerHTML = ''
  restoreWindow()
}
function dismiss() {
  if (popup) {
    popup = ''
    $('.popup')?.remove()
    return
  }
  if (editor && page) {
    editor = null
    panel()
    return
  }
  closeLayers()
  $('#compose')?.focus({ preventScroll: true })
}
function dialog(title, content, cls = '') {
  return (
    '<section class="dialog ' +
    cls +
    '" role="dialog" aria-modal="true" aria-label="' +
    esc(title) +
    '">' +
    head(title) +
    content +
    '</section>'
  )
}
function overlay(body) {
  return '<div class="veil" data-dismiss="1">' + body + '</div>'
}
const sections = {
  appearance: ['palette', '界面与外观'],
  quick: ['zap', '快捷发言'],
  voices: ['audio-lines', '音色与服务'],
  local: ['cpu', '本地模型'],
  lang: ['languages', '语言与翻译'],
  audio: ['headphones', '音频与播报'],
  store: ['hard-drive', '记录与存储'],
  general: ['settings', '常规与方案'],
}
function settings(what = 'appearance') {
  if (['audio', 'lang'].includes(what)) post('warmPreview')
  expandForDialog()
  page = 'settings'
  aside = what
  editor = null
  panel()
}
function note(s) {
  return '<p class="note">' + ic('info', 15) + '<span>' + s + '</span></p>'
}
function line(title, detail, body) {
  return (
    '<div class="option"><div><b>' +
    title +
    '</b>' +
    (detail ? '<p>' + detail + '</p>' : '') +
    '</div>' +
    body +
    '</div>'
  )
}
const switchRow = (k, label, help = '') => line(label, help, toggle(k, cfg()[k], label))
const h = (t) => '<h3>' + t + '</h3>'
function settingsPage() {
  const c = cfg()
  if (aside === 'appearance')
    return (
      h('外观') +
      switchRow('light', '浅色主题') +
      h('主窗口模块') +
      [
        ['voices', '音色选择'],
        ['languages', '语言切换', '隐藏后使用当前语言，仍可在设置里更改'],
        ['volume', '音量控制'],
        ['speed', '语速控制'],
        ['quick', '快捷发言', '隐藏后保留已设置的按钮'],
        ['records', '最近发言与收藏夹'],
        ['device', '音频设备状态'],
        ['latency', '显示首段音频延迟'],
      ]
        .map((a) => switchRow(...a))
        .join('')
    )
  if (aside === 'quick')
    return (
      switchRow('quick', '显示快捷发言') +
      line('按钮大小', '', select('quickSize', { small: '紧凑', normal: '标准', large: '大号' }, c.quickSize)) +
      line(
        '离线缓存',
        local() ? '按当前语速、语气和质量在本地生成' : cur().src === 'g' ? '由当前 V5 音色在本地生成，日英翻译按设置执行' : '未缓存的文字会调用合成服务并使用额度',
        btn('prepare', '准备缓存', 'soft'),
      ) +
      line('最多显示', '超出行数后可滚动', select('limit', { 1: '1 行', 2: '2 行', 3: '3 行' }, c.limit)) +
      h('快捷按钮 · 拖动可排序') +
      db.quick
        .map(
          (q, i) =>
            '<div class="qedit" draggable="true" data-q="' +
            esc(q.id) +
            '">' +
            ic('grip-vertical', 16) +
            pixel(q.clip ? -1 : q.p) +
            '<div class="grow cut"><b>' +
            esc(q.label) +
            '</b><p>' +
            esc(q.clip ? '固定音频 · ' + (q.clip.file ? '已导入' : getV(q.clip.v).name) : '动态文字 · ' + q.t) +
            '</p></div>' +
            icon('up', 'arrow-up', '上移', q.id, '', 15) +
            icon('down', 'arrow-down', '下移', q.id, '', 15) +
            icon('editq', 'pencil', '编辑快捷发言', q.id, '', 15) +
            icon('delq', 'trash-2', '删除快捷发言', q.id, 'warn', 15) +
            '</div>',
        )
        .join('') +
      '<div class="tools">' +
      btn('newQuick', ic('plus', 15) + '添加文字', 'soft') +
      btn('chooseClip', ic('star', 15) + '从收藏夹添加', 'soft') +
      '</div>'
    )
  if (aside === 'voices')
    return (
      h('音色库') +
      line('管理音色', '点名称切换，星标加入常用，可拖动排序', btn('library', '打开音色库', 'soft')) +
      line('添加自定义音色', '按名称和音色 ID 添加', btn('addVoice', ic('plus', 14) + '添加', 'soft')) +
      h('语音服务') +
      ['d', 'm']
        .map((id) =>
          line(
            '<i class="dot ' + id + '"></i>' + providers[id],
            keys[id] ? '已有密钥' : '未配置，已缓存内容仍可使用',
            btn('credentials', keys[id] ? '更新密钥' : '配置密钥', 'soft', '', id),
          ),
        )
        .join('') +
      line('MiniMax 服务区域', '翻译和语音共用', select('region', { cn: '中国区', io: '国际区' }, c.region)) +
      line('MiniMax 合成模型', esc(c.mmModel), btn('mmModel', '编辑', 'soft')) +
      note('试听只送到指定的耳机设备。首次试听可能使用语音额度。')
    )
  if (aside === 'local')
    return (
      v5Section() +
      '<div class="model">' +
      speaker('lu', 46) +
      '<div><b>四时小路</b><p>VoxCPM2 · LoRA 160 · 中文</p></div><div class="grow"></div><span class="tag">' +
      esc(model) +
      '</span></div>' +
      line('工作室目录', esc(rootPath || '请选择已有的 voice-studio 目录'), btn('root', rootPath ? '更改' : '选择目录', 'soft')) +
      line('推理进程', '首次加载需要一些时间', btn('model', activeModel() ? '释放模型' : '加载模型', 'soft')) +
      switchRow('warm', '启动时预加载') +
      line(
        '推理设备',
        '更改后重新加载',
        select('hardware', { auto: '自动', cuda: 'NVIDIA GPU', cpu: 'CPU' }, c.hardware),
      ) +
      line(
        '空闲自动卸载',
        '',
        select('idle', { 0: '不卸载', 5: '5 分钟', 10: '10 分钟', 30: '30 分钟' }, c.idle),
      ) +
      line('生成模式', '', select('quality', { fast: '快速生成', best: '高质量' }, c.quality)) +
      line(
        '生成后的操作',
        '等待过久、切换音色或正在播报时保留待发送内容',
        select('localMode', { review: '手动发送', auto: '自动发送' }, c.localMode),
      ) +
      (c.localMode === 'auto'
        ? line(
            '自动发送时限',
            '',
            select('autoLimit', { 3: '3 秒', 6: '6 秒', 10: '10 秒', 20: '20 秒' }, c.autoLimit),
          )
        : '') +
      line('默认语气', '仅用于四时小路', select('mood', Object.fromEntries(moods.map((x) => [x, x])), db.mood))
    )
  if (aside === 'lang')
    return (
      switchRow('languages', '显示语言切换') +
      line('输出语言', '输入始终为中文', select('lang', local() ? { C: '中文' } : languages, db.lang)) +
      switchRow('ttsOnly', '仅使用本地译文', '关闭后可按需调用 MiniMax，V5 还需在音色中允许') +
      line('自定义短语词典', '匹配整句，优先于内置译文', btn('glossary', '编辑词典', 'soft')) +
      h('语言试听 · 收到') +
      Object.entries(local() ? { C: '中文' } : languages)
        .map(([k, n]) => {
          const custom = (c.glossary
            .split('\n')
            .map((s) => s.split('|').map((t) => t.trim()))
            .find((a) => a[0] === '收到') || [])[k === 'J' ? 1 : 2]
          const text = k === 'C' ? '收到' : custom || (k === 'J' ? '了解。' : 'Got it.')
          return line(n, esc(text), icon('previewLanguage', 'play', '耳机试听 · ' + n, k))
        })
        .join('') +
      note(
        '四条默认短语已内置日英译文。其他内容未命中词典或翻译缓存时需要 MiniMax 密钥。首次试听可能消耗合成额度。',
      )
    )
  if (aside === 'audio') {
    const choices = (items, id) =>
      Object.fromEntries([
        ['', '选择设备'],
        ...(id && !items.some((d) => d.id === id) ? [[id, '原设备已断开']] : []),
        ...items.map((d) => [d.id, d.name]),
      ])
    return (
      line(
        '播报模式',
        '连续模式提前合成下一句，最多排队 5 条',
        select('mode', { now: '即时打断', queue: '连续播报', serial: '顺序播放' }, c.mode),
      ) +
      h('发送设备') +
      select('output', choices(devices, c.output), c.output) +
      h('耳机试听设备') +
      select(
        'phones',
        choices(
          devices.filter((d) => d.id !== c.output && !/cable|virtual|虚拟/i.test(d.name)),
          c.phones,
        ),
        c.phones,
      ) +
      '<div class="tools">' +
      btn('devices', '刷新并重连', 'soft') +
      btn('audition', ic('play', 14) + '耳机试听', 'soft', '试听当前音色', db.voice) +
      '</div>' +
      switchRow('monitor', '发送时同时监听', '关闭监听仍可单独试听') +
      switchRow('device', '显示音频设备状态') +
      line(
        '耳机音量',
        '与发送音量分开调节',
        '<input id="monitorVolume" aria-label="耳机音量" type="range" min="0" max="100" value="' +
          c.monitorVolume +
          '" style="--pct:' +
          c.monitorVolume +
          '%">',
      ) +
      note('使用 Discord 时，发送设备选择 CABLE Input，Discord 麦克风选择 CABLE Output。原设备断开时保留选择。')
    )
  }
  if (aside === 'store')
    return (
      switchRow('saveHistory', '保存最近发言', '关闭后新发言不再写入列表') +
      line(
        '保留条数',
        '收藏和固定音频单独保留',
        select('keep', { 50: '50 条', 100: '100 条', 500: '500 条' }, c.keep),
      ) +
      line('保留天数', '', select('days', { 0: '不限', 1: '1 天', 7: '7 天', 30: '30 天', 90: '90 天' }, c.days)) +
      line(
        '历史音频上限',
        '退出时回收不再使用的文件',
        select('mb', { 100: '100 MB', 256: '256 MB', 512: '512 MB', 1024: '1 GB' }, c.mb),
      ) +
      line('最近发言', db.history.length + ' 条记录', btn('clear', '清空记录', 'soft danger')) +
      line('临时缓存', '包括已准备短语和翻译缓存', btn('clearCache', '清除缓存', 'soft danger')) +
      line(
        '收藏夹',
        db.favs.length + ' 条收藏 · ' + db.folders.length + ' 个文件夹',
        btn('gotoFav', '打开收藏夹', 'soft'),
      ) +
      '<div class="tools">' +
      btn('backup', '备份资料库', 'soft') +
      btn('restoreBackup', '恢复备份', 'soft') +
      btn('exportAll', '导出全部收藏', 'soft') +
      '</div>' +
      note('备份包含个人语音和文字，不含密钥和本地模型。可从原语气工作室下载收藏的 WAV，再通过收藏夹批量导入。')
    )
  if (aside === 'general')
    return (
      switchRow('startup', '开机启动') +
      switchRow('closeTray', '关闭窗口时收起到托盘') +
      switchRow('top', '保持窗口置顶') +
      line('窗口透明度', '', select('opacity', { 65: '65%', 80: '80%', 90: '90%', 100: '100%' }, c.opacity)) +
      h('配置方案') +
      Object.keys(db.presets || {})
        .map((n) =>
          line(
            esc(n),
            '',
            '<div>' +
              btn('loadPreset', '应用', 'soft', '', n) +
              icon('delPreset', 'trash-2', '删除方案', n) +
              '</div>',
          ),
        )
        .join('') +
      '<div class="tools">' +
      btn('preset', '保存当前配置', 'soft') +
      btn('quit', '退出 Type2Voice', 'soft danger') +
      '</div>' +
      note('保存窗口布局、当前音色、语言、语气、播报方式和快捷发言。不会改变设备、密钥及收藏。')
    )
}
function voiceEntries() {
  let arr = voices()
    .filter((v) => !v.hidden)
    .filter(
      (v) =>
        (voiceFilter === 'all' || (voiceFilter === 'star' ? v.star : v.src === voiceFilter || (voiceFilter === 'l' && v.src === 'g'))) &&
        (v.name + providers[v.src] + v.type).toLowerCase().includes(vQuery.toLowerCase()),
    )
  let entry = (v) =>
    '<div draggable="true" data-voice="' +
    esc(v.id) +
    '" title="拖动排序" class="vrow ' +
    (v.id === db.voice ? 'chosen' : '') +
    '">' +
    btn(
      'pick',
      speaker(v.id, 40) +
        '<div><strong>' +
        esc(v.name) +
        '</strong><span>' +
        esc(v.type) +
        (v.src === 'l' ? ' · ' + esc(model) : v.src === 'g' ? ' · ' + esc(v5Label(v)) : keys[v.src] ? '' : ' · 未配置') +
        '</span></div><div class="grow"></div>' +
        badge(v.id) +
        (db.voice === v.id ? ic('check', 18) : '<i class="placeholder"></i>'),
      'vpick',
      '选择 ' + v.name,
      v.id,
    ) +
    icon('audition', playing?.id === 'v' + v.id ? 'square' : 'play', '试听 ' + v.name, v.id, '', 15) +
    icon('vstar', 'star', v.star ? '取消常用音色' : '设为常用音色', v.id, v.star ? 'filled' : '', 16) +
    icon('vEdit', 'ellipsis', '管理 ' + v.name, v.id, '', 16) +
    '</div>'
  if (!arr.length) return '<div class="empty">' + ic('search', 22) + '没有匹配的音色</div>'
  if (voiceFilter !== 'all' || vQuery) return arr.map(entry).join('')
  const recent = db.recent.filter((id) => !getV(id).hidden).slice(0, 3)
  return (
    h('最近使用') +
    recent.map((id) => entry(getV(id))).join('') +
    h('更多音色') +
    arr
      .filter((v) => !recent.includes(v.id))
      .sort((a, b) => Number(b.star) - Number(a.star))
      .map(entry)
      .join('')
  )
}
function voicePanel() {
  return dialog(
    '音色库',
    '<label class="find vfind">' +
      ic('search', 17) +
      input('vsearch', vQuery, '搜索音色、来源或风格', 48) +
      '</label><div class="filters">' +
      Object.entries({ all: '全部', star: '常用', d:'豆包', m:'MiniMax', l:'本地' })
        .map(([id, n]) => pill('voiceFilter', id, n, voiceFilter === id))
        .join('') +
      '</div><div id="voiceList">' +
      voiceEntries() +
      '</div><div class="modalfoot">' +
      btn('addVoice', ic('plus', 15) + '添加音色', 'textbtn') +
      btn('v5New', '导入 V5', 'textbtn', '导入 GPT-SoVITS V5 本地音色') +
      '<div class="grow"></div>' +
      btn('settings', ic('settings-2', 15) + '管理服务', 'textbtn', '', 'voices') +
      '</div>',
    'library',
  )
}
function formEnd(label = '保存') {
  return (
    '<div class="formEnd">' +
    btn('dismiss', '取消', 'soft') +
    btn('saveEditor', label, 'primary') +
    '</div><p role="alert" id="err"></p>'
  )
}
function editDialog() {
  const { type, id } = editor
  if (type === 'v5') return v5Dialog()
  if (type === 'about')
    return dialog(
      'Type2Voice 2.1',
      '<div class="form"><p>Enter 发送，Shift + Enter 换行，Esc 取消播报和等待中的任务。</p><p>点击头像切换音色。播放键仅耳机试听，纸飞机将语音发送至输出设备。</p><p>右键编辑快捷按钮，拖动排序。发言右侧的更多菜单可将语音固定到快捷栏。</p>' +
        btn('quit', '退出软件', 'soft') +
        '</div>',
      'smallDialog',
    )
  if (type === 'credentials')
    return dialog(
      providers[id] + ' 密钥',
      '<div class="form">' +
        fld(
          'API Key',
          '<input id="credential" type="password" maxlength="1280" autocomplete="new-password" placeholder="请输入新密钥">',
        ) +
        note('只保存到 Windows 凭据管理器。已有环境变量优先生效。') +
        btn('delKey', '移除已保存密钥', 'textbtn danger', '', id) +
        formEnd() +
        '</div>',
      'smallDialog',
    )
  if (type === 'preset')
    return dialog(
      '保存配置方案',
      '<div class="form">' + fld('名称', input('presetName', '', '例如「游戏开黑」', 16)) + formEnd() + '</div>',
      'smallDialog',
    )
  if (type === 'vEdit') {
    let v = getV(id)
    return dialog(
      '管理音色',
      '<div class="form">' +
        fld('显示名称', input('vLabel', v.name, '', 40)) +
        (v.src === 'g' ? btn('v5Edit', '配置 V5 权重和参考音频', 'soft', '', v.vid) : '<p class="full">' + esc(v.vid) + '</p>') +
        btn('vDelete', '移除音色', 'soft danger', '', id) +
        formEnd() +
        '</div>',
      'smallDialog',
    )
  }
  if (type === 'mmModel')
    return dialog(
      'MiniMax 模型',
      '<div class="form">' + fld('合成模型 ID', input('mmModel', cfg().mmModel, '', 80)) + formEnd() + '</div>',
      'smallDialog',
    )
  if (type === 'glossary')
    return dialog(
      '自定义短语词典',
      '<div class="form">' +
        fld(
          '每行填写「中文|日文|英文」',
          '<textarea id="glossary" maxlength="4096" placeholder="集合|集まって|Group up">' +
            esc(cfg().glossary) +
            '</textarea>',
        ) +
        formEnd() +
        '</div>',
      'smallDialog',
    )
  if (type === 'trim') {
    let r = item(id)
    return dialog(
      '裁剪音频副本',
      '<div class="form">' +
        fld('起点（秒）', input('lo', '0')) +
        fld('终点（秒）', input('hi', String(r.seconds))) +
        note('裁剪后的音频将另存到收藏夹。') +
        formEnd('另存') +
        '</div>',
      'smallDialog',
    )
  }
  if (type === 'quick') {
    const q = db.quick.find((q) => q.id === id),
      clip = q?.clip || editor.clip
    return dialog(
      q ? '编辑快捷发言' : '添加快捷发言',
      '<div class="form">' +
        (q
          ? ''
          : '<div class="filters">' +
            pill('newQuick', '', '动态文字', !clip) +
            pill('chooseClip', '', '固定音频', !!clip) +
            '</div>') +
        fld(
          '按钮名称',
          input('qName', q?.label || clip?.label || clip?.t?.slice(0, 10), '可留空，使用发言内容', 14),
        ) +
        fld('分组', input('qGroup', q?.group || cfg().quickGroup, '可选', 14)) +
        fld(
          '按钮颜色',
          select(
            'qColor',
            { auto: '默认', mint: '薄荷绿', gold: '琥珀黄', violet: '浅紫', rose: '玫瑰红' },
            q?.color || 'auto',
          ),
        ) +
        fld(
          '图标',
          select('qIcon', { 0: '收到', 1: '点赞', 2: '拒绝', 3: '闪电', 4: '声波' }, q?.p ?? (clip ? 4 : 0)),
        ) +
        (clip
          ? line('固定音频', esc(clip.t), icon('play', 'play', '试听', clip.id)) +
            note('固定音频保留这一次的声音，不随主窗口音色和语言改变。')
          : fld(
              '发言内容',
              '<textarea maxlength="500" id="qText" placeholder="输入想说的话">' + esc(q?.t || '') + '</textarea>',
            ) + note('点击后跟随主窗口当前的音色与语言。')) +
        formEnd() +
        '</div>',
      'smallDialog',
    )
  }
  if (type === 'clips')
    return dialog(
      '从收藏夹添加',
      '<div class="form"><div class="filters">' +
        pill('newQuick', '', '动态文字', false) +
        pill('chooseClip', '', '固定音频', true) +
        '</div>' +
        (db.favs
          .map((r) =>
            line(
              esc(r.label || r.t),
              esc(r.file ? '导入音频' : getV(r.v).name),
              btn('clip', ic('plus', 14) + '选择', 'soft', '', r.id),
            ),
          )
          .join('') || '<p>先点击发言旁的星标，再把收藏加入快捷发言。</p>') +
        '</div>',
      'smallDialog',
    )
  if (type === 'voice')
    return dialog(
      '添加音色',
      '<div class="form">' +
          fld('服务商', select('src', { d: '豆包', m: 'MiniMax', g:'GPT-SoVITS V5（本地）' }, 'd')) +
        fld('音色名称', input('vName', '', '输入显示名称', 22)) +
        fld('音色 ID', input('vId', '', '输入 Speaker ID 或 Voice ID', 180)) +
        note('请填写服务商对应的音色 ID，密钥在「音色与服务」中设置。') +
        formEnd() +
        '</div>',
      'smallDialog',
    )
  if (type === 'folder')
    return dialog(
      '新建收藏夹',
      '<div class="form">' +
        fld('文件夹名称', input('fName', '', '例如「排位开黑」', 18)) +
        formEnd('创建') +
        '</div>',
      'smallDialog',
    )
  if (type === 'favorite') {
    let r = db.favs.find((x) => x.id === id)
    return dialog(
      '整理收藏',
      '<div class="form">' +
        fld('收藏名称', input('fLabel', r.label || r.t.slice(0, 48), '', 48)) +
        fld('标签', input('tags', r.tags || '', '例如「开黑」')) +
        fld('备注', input('memo', r.memo || '')) +
        fld(
          '放入收藏夹',
          select(
            'fFolder',
            Object.fromEntries([['', '未分组'], ...db.folders.map((x) => [x, x])]),
            r.folder || '',
          ),
        ) +
        formEnd() +
        '</div>',
      'smallDialog',
    )
  }
  if (type === 'more') {
    const r = item(id)
    let opt = (a, i, t) => btn(a, ic(i, 17) + t, 'listAction', '', r.id)
    return dialog(
      '发言详情',
      '<div class="form"><b class="full">' +
        esc(r.t) +
        '</b><p>' +
        esc(r.file ? '导入音频' : getV(r.v).name + ' · ' + languages[r.l] + ' · ' + formatSpeed(r.rate) + '×') +
        (audioOf(r) ? ' · 可试听' : ' · ' + esc(r.error || '已停止')) +
        '</p>' +
        (tr(r) ? '<p>' + esc(tr(r)) + '</p>' : '') +
        '<div class="options">' +
        (!r.file
          ? opt('editText', 'pencil', '放回输入框') + opt('regenerate', 'refresh-cw', '用当前音色重新生成')
          : '') +
        (r.key ? opt('clip', 'zap', '设为固定快捷发言') + opt('trim', 'sliders-horizontal', '裁剪音频副本') : '') +
        (isStar(r) ? opt('organize', 'folder-input', '整理收藏') : '') +
        (audioOf(r) ? opt('export', 'download', '导出音频') : '') +
        (tab === 'history' ? opt('remove', 'trash-2', '从最近发言删除') : opt('star', 'star', '取消收藏')) +
        '</div></div>',
      'smallDialog',
    )
  }
  if (type === 'clear')
    return dialog(
      '清空最近发言？',
      '<div class="form"><p>收藏和固定快捷发言会保留。</p>' + formEnd('确认') + '</div>',
      'smallDialog',
    )
}
function panel() {
  if (!page && !editor && returnMini) restoreWindow()
  const scroll = $('.content')?.scrollTop || 0,
    libScroll = $('#voiceList')?.scrollTop || 0
  popup = ''
  $('#layers').innerHTML =
    (page === 'settings'
      ? overlay(
          dialog(
            '设置',
            '<div class="settingbody"><nav>' +
              Object.entries(sections)
                .map(([id, [i, t]]) => btn('settings', ic(i, 17) + t, id === aside ? 'active' : '', '', id))
                .join('') +
              '</nav><section class="content"><div class="subtitle">' +
              sections[aside][1] +
              '<small>' +
              ic('check', 13) +
              '自动保存</small></div>' +
              settingsPage() +
              '</section></div>',
            'settings',
          ),
        )
      : page === 'library'
        ? overlay(voicePanel())
        : '') + (editor ? overlay(editDialog()) : '')
  if ($('.content')) $('.content').scrollTop = scroll
  if ($('#voiceList')) $('#voiceList').scrollTop = libScroll
  syncAuditions()
}
function edit(type, id = '', clip = null) {
  expandForDialog()
  editor = { type, id, clip }
  panel()
  const f = $('.veil:last-child .form input')
  if (f) f.focus()
}
const moods = ['自动', '日常', '开心', '温柔', '撒娇', '吐槽', '无奈', '俏皮', '认真', '惊讶', '哭腔', '耳语']
function pop(el, type) {
  if (popup === type) {
    dismiss()
    return
  }
  if (popup) dismiss()
  popup = type
  let options, current, labels
  if (type === 'speed') {
    labels = '设置语速'
    options = Object.fromEntries(
      [0.5, 0.75, 1, 1.1, 1.25, 1.5, 1.75, 2].map((x) => ['r' + x, x.toFixed(2).replace(/(\.\d)0$/, '$1') + '×']),
    )
    current = 'r' + cur().speed
  }
  if (type === 'moods') {
    labels = '选择语气'
    options = Object.fromEntries(moods.map((x) => [x, x]))
    current = db.mood
  }
  if (type === 'filters') {
    labels = '筛选记录'
    options = { '': '全部记录', ...providers, audio: '仅可试听' }
    current = filter
  }
  const m = document.createElement('div')
  m.className = 'popup ' + type
  m.setAttribute('role', 'dialog')
  m.innerHTML =
    '<p>' +
    labels +
    '</p>' +
    Object.entries(options)
      .map(([k, v]) =>
        btn('popselect', v + (k === current ? ic('check', 14) : ''), k === current ? 'selected' : '', '', k),
      )
      .join('')
  $('#layers').append(m)
  const b = el.getBoundingClientRect(),
    h = m.offsetHeight
  m.style.left = Math.max(8, Math.min(innerWidth - m.offsetWidth - 8, b.left)) + 'px'
  m.style.top = Math.max(8, b.bottom + h + 10 < innerHeight ? b.bottom + 6 : b.top - h - 6) + 'px'
}
