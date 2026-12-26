// A small pixel panorama for the voice strip. Draw at native pixel resolution.
function night() {
  const c=document.createElement('canvas');c.width=480;c.height=64;
  const g=c.getContext('2d');let seed=7241
  const rnd=()=> (seed=seed*16807%2147483647)/2147483647
  function box(x,y,w,h,color){g.fillStyle=color;g.fillRect(Math.floor(x),Math.floor(y),Math.ceil(w),Math.ceil(h))}
  function wire(a,b,y,z,d,col){
    for(let x=a;x<=b;x++){const t=(x-a)/(b-a);box(x,y+t*(z-y)+4*d*t*(1-t),1,1,col)}
  }
  const sky=g.createLinearGradient(0,0,0,62)
  ;['#242451','#474080','#8663be','#cc87c4','#fc9aa6','#feb994'].forEach((v,i)=>sky.addColorStop(i/5,v))
  box(0,0,480,64,sky)
  const shine=g.createRadialGradient(354,37,0,354,37,62)
  shine.addColorStop(0,'#ffbf974f');shine.addColorStop(1,'#feb29100');box(0,0,480,64,shine)
  for(let i=0;i<115;i++)box(rnd()*480,rnd()*36,1,1,'rgba(255,238,248,'+(.28+rnd()*.72)+')')
  for(const [x,y] of [[125,22],[229,22],[271,9],[323,18],[401,13],[459,25],[181,10]]){
    box(x-1,y,3,1,'#ffecf9');box(x,y-1,1,3,'#fff0de')
  }
  for(let y=-12;y<=12;y++){
    let w=Math.round(Math.sqrt(150-y*y))
    box(354-w,29+y,2*w+1,1,y<0?'#fff1cb':y<7?'#ffdbb2':'#ffbcad')
  }
  function cloud(x,y,w,h,col,lit){
    for(let i=0;i<w;i+=2){
      const top=Math.max(1,Math.round(h*Math.sin(i/w*3.14)*(.56+.27*Math.sin(i*.29)+.14*Math.cos(i*.46)+.15*rnd())))
      box(x+i,y-top,2,top,col);if(rnd()>.46)box(x+i,y,2,1,lit)
    }
    box(x+w*.24,y+2,w*.58,1,col)
  }
  cloud(194,22,46,8,'#554686','#a673b7');cloud(243,32,62,10,'#8660b1','#d990c0')
  cloud(380,26,48,7,'#73549e','#cb87c4');cloud(425,20,69,11,'#534887','#9975ba')
  cloud(296,39,50,6,'#ac6faf','#f5a5ba');cloud(408,35,47,8,'#8f62aa','#f49caa')
  ;[[333,33,16],[350,36,23],[366,31,15],[317,29,10],[301,26,19],[246,16,14],[394,30,23],[376,38,19]].forEach(([x,y,w])=>box(x,y,w,1,'#ffc2d28f'))
  wire(295,310,10,5,0,'#efb5db');box(309,5,2,1,'#fff7ed')
  for (let layer=0;layer<3;layer++){
    let x=0
    while(x<480){
      const w=3+Math.floor(rnd()*(6+layer*5)),y=(layer*6)+Math.floor(31+rnd()*16+9*Math.cos((x-354)/37))
      const base=['#745497','#483a79','#26264f'][layer]
      box(x,y,w,64-y,base)
      if(rnd()>.6)box(x+1,y-2,w*.52,2,base)
      if(rnd()>.76){let h=4+Math.round(rnd()*5);box(x+2,y-h,1,h,base);box(x+2,y-h,1,1,'#ff8baf')}
      if(layer>0){
        box(x+w-1,y,1,64-y,layer==2?'#3c326a':'#61458b')
        for(let i=1;i<w-1;i+=3)for(let j=y+2;j<64;j+=3)if(rnd()>.48)box(x+i,j,1+rnd()*.6,1,rnd()>.5?'#ffa9a9':'#957ccc')
      }
      x+=w
    }
  }
  const dark='#171933',ink='#12152e'
  function tower(x,top){
    box(x,top,2,64-top,dark);box(x-6,top+4,14,1,dark);box(x-5,top+8,11,1,dark)
    for(let p of [-5,-3,3,6])box(x+p,top+2,1,3,dark)
    box(x-3,top+12,3,6,dark);box(x+2,top+11,2,4,dark)
  }
  tower(217,3);tower(289,25);tower(458,2)
  ;[[210,285,7,29,9],[221,292,7,29,8],[218,288,11,34,8],[292,388,30,45,12],[401,453,18,6,12],[390,462,14,6,17],[458,495,10,2,7],[460,488,11,4,10]].forEach(s=>wire(...s,dark))
  box(392,55,88,2,ink);box(386,62,94,3,ink)
  for(let x=397;x<480;x+=12)box(x,56,1,7,ink)
  box(411,53,39,3,ink);box(415,56,31,7,ink)
  // A rooftop cat, lit at the tips of its ears.
  const cat=['#......#','##....##','########','########','.######.','..#####.','..#####.','..######','..#######','.########','.#########','##########','##########','##########']
  cat.forEach((row,y)=>[...row].forEach((p,i)=>{if(p=='#')box(426+i,y+39,1,1,ink)}))
  ;[[435,51,3],[438,52,2],[440,53,2],[441,54,2],[442,55,2],[442,56,2],[442,57,2],[441,58,2],[440,59,2]].forEach(([x,y,w])=>box(x,y,w,1,ink))
  box(169,55,85,9,dark);box(178,50,41,9,dark)
  const shadow=g.createLinearGradient(0,0,333,0)
  shadow.addColorStop(0,'#232339');shadow.addColorStop(.33,'#24233cf7');shadow.addColorStop(.65,'#292747a8');shadow.addColorStop(1,'#29274700')
  box(0,0,334,64,shadow)
  return c.toDataURL()
}
const skyline=night()
const colors={
  v5:['#abebe9','#46889a','#26465e','#478e9b','#9ff6d6','#ffe691'],
  fei:['#a5baff','#667cdc','#243056','#4a599b','#91a4ee','#a6caff'],
  vv:['#f3b5da','#cb82ce','#5d2d67','#914976','#d983ad','#ffc9ee'],
  lu:['#d7b8ff','#9a7ad8','#4d386e','#b599e7','#efe6ff','#ffd492'],
  qing:['#adecdb','#57b9b8','#183b51','#27677a','#65cacd','#d6fff6'],
  si:['#ffdcaa','#ef927c','#6e323f','#b55951','#fc9372','#ffd3af'],
  nuan:['#ffded3','#d37f91','#653456','#965570','#ec99b4','#ffeeac'],
  man:['#acdce8','#5793b3','#182849','#385581','#79a0c0','#cfe9f3']
}
const portraits={}
function portrait(id){
  if(portraits[id])return portraits[id]
  const [bg,deep,hair,mid,light,pad]=colors[id]||colors.fei
  const c=document.createElement('canvas');c.width=c.height=32
  const g=c.getContext('2d')
  const b=(x,y,w,h,color)=>{g.fillStyle=color;g.fillRect(x,y,w,h)}
  const dark='#161529',skin='#ffd6b8',shade='#e99884',boy=['fei','man'].includes(id)
  b(0,0,32,32,bg);b(0,19,32,13,deep)
  for(let k=0;k<6;k++)b(k*6,18-k%3*3,3,7,deep)
  b(3,6,3,1,'#fff6');b(4,5,1,3,'#fff6');b(26,10,3,1,'#fffa');b(27,9,1,3,'#fffa')
  if(!boy){b(6,14,20,16,dark);b(7,15,18,13,mid);b(5,21,2,6,hair);b(25,19,2,9,hair)}
  b(9,27,14,5,dark);b(6,29,19,3,dark);b(8,30,16,2,hair);b(11,27,10,3,mid)
  b(13,24,7,4,dark);b(14,24,5,4,shade);b(15,27,4,2,skin)
  b(8,9,17,13,dark);b(10,19,14,5,dark);b(12,23,10,3,dark)
  b(9,12,15,9,shade);b(11,17,12,6,skin);b(13,23,8,2,skin);b(12,13,12,6,skin)
  b(13,16,2,4,dark);b(20,16,2,4,dark);b(13,17,1,1,'#fff');b(20,17,1,1,'#fff')
  b(11,20,3,1,'#f29689');b(21,20,2,1,'#f29689');b(16,22,3,1,'#ae635f')
  const rows=[[12,20],[10,22],[8,24],[7,25],[6,26],[6,26],[5,27],[5,27],[5,27],[5,26],[5,26],[5,24],[5,19],[5,15],[5,13],[5,12],[5,11],[5,11],[6,11],[6,10]]
  rows.forEach(([a,z],i)=>{b(a,i+2,z-a,1,dark);if(i>0)b(a+1,i+2,z-a-2,1,i<11?mid:hair)})
  b(12,4,8,1,light);b(10,5,4,2,light);b(8,7,3,1,light);b(17,6,5,1,light);b(22,8,2,1,light)
  b(16,10,2,5,hair);b(15,13,2,3,hair);b(22,11,2,5,hair);b(23,14,2,4,dark);b(10,10,2,6,hair)
  if(boy){b(20,2,2,2,dark);b(22,1,2,2,dark);b(9,3,3,3,hair);b(17,28,3,4,dark);b(16,28,1,4,pad)}
  else {b(8,11,1,6,light);b(23,7,3,2,pad);b(24,6,1,4,pad);b(24,16,1,8,mid);b(10,27,3,3,pad);b(20,27,3,3,pad)}
  b(6,9,2,8,dark);b(7,8,1,7,pad);b(4,14,6,9,dark);b(3,16,6,5,dark);b(5,15,4,7,pad);b(4,16,3,5,light);b(6,17,2,3,mid)
  b(8,22,2,2,dark);b(10,23,4,1,dark);b(13,22,3,2,dark)
  return portraits[id]=c.toDataURL()
}
