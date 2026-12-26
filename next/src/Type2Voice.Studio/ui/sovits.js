// Only the ID and display name are stored in the portable voice library.
// File paths and the reference transcript stay in the host's machine-local profile.
const v5Linked = new Set()
let v5Id = '', v5Status = '未加载'
function v5Label(v) {
  if (!v5Linked.has(v.vid)) return '需重新关联'
  return v5Id === v.vid ? v5Status : '按需加载'
}
function v5Section() {
  const list = voices().filter(v => v.src === 'g' && !v.hidden)
  return '<div class="model v5Head">' + speaker('v5', 43) +
    '<div><b>GPT-SoVITS V5</b><p>Dev / Turbo · 独立本地音色</p></div><div class="grow"></div>' +
    btn('v5New', ic('plus', 15) + '添加音色', 'soft') + '</div>' +
    list.map(v => line(esc(v.name), esc(v5Label(v)),
      '<div class="v5Tools">' +
      (v5Linked.has(v.vid) ?
        btn(v5Id === v.vid ? 'v5Unload' : 'v5Warm', v5Id === v.vid ? '释放' : '预加载', 'soft', '', v.vid) : '') +
      btn('v5Edit', '配置', 'soft', '', v.vid) + '</div>')).join('') +
    (list.length ? '' : note('选择 V5 整合包、配套的 .ckpt 与 .pth 权重和参考音频。无需另开 WebUI。')) +
    '<div class="v5Separator"></div>'
}
function v5Edit(id = '', profile = {}) {
  const voice = voices().find(v => v.src === 'g' && v.vid === id)
  const defaults = { name:voice?.name || '', language:'zh', device:'auto', prompt:'', online:false }
  const data = {...defaults, ...profile}
  if (!id && v5Linked.size) {
    // Each new voice still requires an explicit save.
    const source = voices().find(v => v.src === 'g' && !v.hidden && v5Linked.has(v.vid))
    if (source && !Object.hasOwn(profile, 'root')) {
      post('v5Edit', {id:source.vid, clone:true})
      return
    }
  }
  expandForDialog()
  editor = {type:'v5', id, data}
  panel()
  $('#v5Name').focus()
}
function v5Dialog() {
  const {id, data:d} = editor
  const file = (title, field, hint) =>
    '<div class="v5File"><label for="v5-' + field + '">' + title + '</label>' +
    input('v5-' + field, d[field] || '', hint, 1024) +
    btn('v5Pick', '浏览', 'soft', '选择' + title, field) + '</div>'
  return dialog(id ? '配置 GPT-SoVITS V5' : '添加 GPT-SoVITS V5 音色',
    '<div class="form v5Form"><div class="v5Pair">' +
    fld('音色名称', input('v5Name', d.name, '例如 神户小鸟', 32)) +
    fld('推理设备', select('v5Device', {auto:'自动', cuda:'NVIDIA GPU', cpu:'CPU'}, d.device)) +
    '</div>' +
    h('引擎与权重') +
    file('整合包目录', 'root', '包含 GPT_SoVITS 子目录') +
    file('Python', 'python', '选目录后自动查找 python.exe') +
    file('GPT 权重', 'gpt', '选择 .ckpt 文件') +
    file('SoVITS 权重', 'soVits', '选择 V5 Dev 或 Turbo 的 .pth 文件') +
    h('参考声音') +
    file('参考音频', 'reference', '3–10 秒 WAV，自动读取同名 TXT') +
    '<div class="v5Pair">' +
    fld('参考音频原文', '<textarea id="v5Prompt" maxlength="1000" placeholder="逐字填写录音内容，保留原语言">' + esc(d.prompt) + '</textarea>') +
    fld('录音语言', select('v5Language', {zh:'中文', ja:'日文', en:'英文', yue:'粤语', ko:'韩语', auto:'多语混合'}, d.language)) +
    '</div><label class="v5Consent"><input type="checkbox" id="v5Online" ' + (d.online ? 'checked' : '') + '> 日英缺少译文时，允许 MiniMax 在线翻译发言文字</label>' +
    note('仅使用可信的整合包和权重。首次发言会加载模型，亦可在「本地模型」中预加载。') +
    formEnd('保存并选用') + '</div>', 'v5Dialog')
}
function v5Save() {
  if (editor.saving) return
  const name = $('#v5Name').value.trim()
  if (!name || voices().some(v => v.src === 'g' && v.vid !== editor.id && !v.hidden && v.name === name)) {
    $('#err').textContent = '请填写未使用的音色名称'
    return
  }
  const profile = {
    language:$('[data-select=v5Language]').value,
    device:$('[data-select=v5Device]').value,
    prompt:$('#v5Prompt').value.trim(), online:$('#v5Online').checked,
  }
  for (const field of ['root','python','gpt','soVits','reference'])
    profile[field] = $('#v5-' + field).value.trim().replace(/^"|"$/g, '')
  editor.saving = true
  post('v5Save', {name, id:editor.id, profile})
}
function v5Message(msg) {
  if (msg.type === 'v5Status') {
    v5Id = msg.id
    v5Status = msg.status
    if (!editor && !popup && ((page === 'settings' && aside === 'local') || page === 'library')) panel()
    refresh()
  } else if (msg.type === 'v5Edit') {
    if (msg.clone) {
      const {root, python, device} = msg.profile || {}
      v5Edit('', {root,python,device})
    } else v5Edit(msg.id, msg.profile)
  } else if (msg.type === 'v5Path' && editor?.type === 'v5') {
    const field = $('#v5-' + msg.field)
    field.value = msg.path
    field.scrollLeft = field.scrollWidth
    if (msg.field === 'root') $('#v5-python').value = msg.python
    if (msg.field === 'reference') $('#v5Prompt').value = msg.prompt
  } else if (msg.type === 'v5Saved') {
    let v = voices().find(x => x.src === 'g' && x.vid === msg.id)
    if (!v) {
      v = { id:uid(), vid:msg.id, src:'g', type:'本地 V5', speed:1, vol:100, star:false }
      db.voices.push(v)
    }
    v.name = msg.name
    v5Linked.add(msg.id)
    preloadStamp = ''
    useVoice(v.id)
    toast('已选用 ' + msg.name + '，点击头像旁的播放键试听')
  }
}
