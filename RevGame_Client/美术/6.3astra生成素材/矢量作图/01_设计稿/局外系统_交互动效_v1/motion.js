'use strict';
// 毫秒时钟。四分之一速只延长演示用时，时间轴始终显示原始设计时间。
const stage=$('stage'),viewport=$('viewport'),nav=$('nav'),library=$('library');
let platform=matchMedia('(pointer:coarse)').matches?2:0;
let reduced=matchMedia('(prefers-reduced-motion: reduce)').matches;
let id=Object.hasOwn(byID,location.hash.slice(1))?location.hash.slice(1):'pvp', stack=[], scene, direction=1, progress=0, running=false, speed=1, tokens=[], epoch=0, origin, resumeFocus='', after, clock=0, cycleTimer=0, timer=0, demoTimer=0;
const $s=q=>scene?.querySelector(q), all=(q,node=scene)=>[...node.querySelectorAll(q)];
const cap=(x,a=0,b=1)=>Math.max(a,Math.min(b,x)),mix=(a,b,t)=>a+(b-a)*t;
const L=(u)=>u*u*(3-2*u);
const now=()=>window.reviewClock??performance.now();
const pc=()=>platforms[platform], cfg=()=>byID[id], kind=()=>cfg().type;
const enabled=p=>!(platform===1&&p.only==='native');
function duration(open=direction===1){
 let d=rules[kind()][3][platform*2+(open?0:1)];
 if(reduced&&d>0)d=open?120:90;
 return d;
}
// 零初速单位阶跃的解析解。反向时用当前速度继续，尾部逐渐消除亚像素残差。
function value(u,from=0,to=1,v0=0,method='spring',z=pc().z){
 if(u<=0)return from;
 if(u>=1)return to;
 if(method==='linear')return mix(from,to,u);
 if(method==='opacity')return mix(from,to,L(u));
 if(method==='exit')return mix(from,to,1-(1-u)**3*(1+3*u))+v0*u*(1-u)**3;
 const rate=6.35, w=rate*Math.sqrt(1-z*z)/z, offset=from-to;
 const tail=1-L(cap((u-.78)/.22));
 return to+Math.exp(-rate*u)*(offset*Math.cos(w*u)+(v0+rate*offset)/w*Math.sin(w*u))*tail;
}
// 每帧只刷新活跃通道。关闭及丢失输入时均可在原位打断。
const tweens=new Map();
let raf=0;
function wake(){if(!raf&&window.reviewClock==null)raf=requestAnimationFrame(frame)}
function advance(track,ms){
 const u=cap((ms-track.start)/track.d);
 const h=.0002;
 const sample=at=>value(at,track.from,track.to,track.v,track.mode,track.z);
 const current=sample(u);
 track.vel=(sample(u+h)-sample(u-h))/(2*h*track.d);
 track.current=current;
 track.write(current);
 return u===1;
}
function tween(target,key,from,to,d,method,write,done){
 if(!target)return;
 let map=tweens.get(target);
 if(!map){map=new Map();tweens.set(target,map)}
 const old=map.get(key),len=Math.max(1,(reduced?Math.min(90,d):d)/speed);
 const t={start:now(),d:len,from:old?.current??from,to,v:cap((old?.vel||0)*len,-3,3),mode:reduced?'opacity':method,z:pc().z,write,done,current:old?.current??from};
 map.set(key,t);
 write(t.from);wake();
}
function update(ms){
 if(running)sample(cap((ms-clock)*speed/Math.max(1,duration())),true);
 for(const [el,tracks] of tweens){
  if(!el.isConnected){tweens.delete(el);continue}
  for(const [k,t] of tracks){
   if(advance(t,ms)){tracks.delete(k);t.done?.()}
  }
  if(!tracks.size)tweens.delete(el);
 }
}

// 所有业务动作都是离线的状态样张。外部 URL、设备与账户不被访问。
function command(a,b,pt){
 if(!a||a==='-'||scene.inert)return;
 $('cycle').dataset.active='';stopCycle();
 const point={x:(pt.x-960)/960,y:(pt.y-540)/540};
 resumeFocus=a;
 if(a.startsWith('@')){toast(a.slice(1));return}
 const [op,key,z]=a.split(':'), i=Number(key);
 if(op==='toggle'){
  v[key]=!v[key];
  const knob=b.querySelector('.knob');
  b.setAttribute('aria-pressed',v[key]);
  tween(knob,'roll',v[key]?0:48,v[key]?48:0,pc().up,'spring',p=>knob.style.transform=`translateX(${p}px)`);
  return;
 }
 if(op==='pick'){changePick(b,key,Number(z));return}
 if(op==='chapter'){v.chapter=i;goto('chapter',point);return}
 if(op==='formation'){
  if(i===v.formation)return;
  let prev=all('[data-a="row"]').map(el=>el.getBoundingClientRect().top);
  v.formation=i;minor(id,'tab');
  all('[data-a="row"]').forEach((el,j)=>{
   const y=(prev[j]-el.getBoundingClientRect().top)*1920/stage.getBoundingClientRect().width;
   tween(el,'select',y,0,pc().up,'spring',q=>el.style.translate=`0 ${q}px`);
  });return;
 }
 if(op==='chooseTheme'||op==='selectModel'){
  if(op==='chooseTheme')v.theme=i;else v.seats[v.target]=i;
  b.classList.add('chosen');leave();return;
 }
 if(op==='configure'||op==='provider'){
  v.provider=i;delete v.api;delete v.providerName;
  goto(op==='configure'?'connection':'models',point);return;
 }
 if(op==='seat'||op==='changeDefault'){
  v.target=op==='seat'?i:2;
  if(v.seats[2]===undefined)v.seats.push(0);
  goto('seat',point);return;
 }
 if(op==='mark'){v.tests[i]=!v.tests[i];minor();return}
 if(op==='lessonPage'){v.section=i;v.note=false;leave('read');return}
 switch(a){
  case 'back':leave();return;
  case 'dismissPref':leave(stack.at(-1)?.k||'home');return;
  case 'reset':Object.assign(v,{music:62,sound:82,mute:false,replay:true,quality:0,effects:0,damage:true,flash:true,shake:true,dynamic:true});minor(id,'tab');toast('已恢复默认设置');return;
  case 'checkVer':v.version=true;minor();toast('示例检查完成');return;
  case 'clear':case 'quitDemo':case 'cancelQueue':case 'accept':case 'removed':leave();return;
  case 'restartChapter':goto('loading',point);return;
  case 'doDownload':{
   if(b.dataset.busy)return;
   b.dataset.busy=1;b.disabled=true;
   const bar=$s('[data-meter]'), label=$s('[data-status]');
   tween(bar,'meter',0,100,2200,'linear',u=>{bar.style.width=u+'%';label.textContent='下载演示　'+Math.floor(u)+'%'},()=>{
     b.disabled=false;b.dataset.go='back';b.querySelector('.face').textContent='完成';label.textContent='资源已准备好 · 模拟';
   });return;
  }
  case 'skill':v.skill=!v.skill;leave();return;
  case 'mode':v.rookie=!v.rookie;minor();return;
  case 'connect':if(!v.nickname?.trim()&&v.nickname!==undefined){toast('请填写昵称');return}if(v.endpoint!==undefined&&!v.endpoint.trim()){toast('请填写服务器地址');return}
   v.connected=true;minor();toast('连接成功 · 模拟');return;
  case 'searchLan':v.searching=true;minor();toast('附近设备 · 示例列表');return;
  case 'empty':v.empty=!v.empty;minor(id,'surface');return;
  case 'duelOk':v.ready=true;minor(id,'heading');toast('等待对方确认');return;
  case 'advanced':v.advanced=!v.advanced;minor();return;
  case 'secret':toast('此处仅演示输入焦点');return;
  case 'verify':case 'testModel':case 'refreshModels':{
   if(b.dataset.busy)return;
   b.dataset.busy='1';const face=b.querySelector('.face'),was=face.innerHTML;
   face.textContent='请稍候…';
   const saved=epoch;
   setTimeout(()=>{if(saved===epoch&&b.isConnected){face.innerHTML=was;delete b.dataset.busy;toast('离线示例 · 未发起请求')}},700);
   return;
  }
  case 'applyModels':leave('agent');return;
  case 'defaultSeats':v.seats[0]=0;v.seats[1]=1;minor();return;
  case 'swapSeats':{
   const left=$s('[data-go="seat:0"]'),right=$s('[data-go="seat:1"]');
   if(b.dataset.busy)return;
   b.dataset.busy=1;
   const swap=()=>{
    [v.seats[0],v.seats[1]]=[v.seats[1],v.seats[0]];
    minor();
   };
   tween(b,'swap',0,1,290,'opacity',u=>{
    for(const [k,el] of [left,right].entries()){
     const tag=el.querySelectorAll('.txt')[1];
     tag.style.translate=`${reduced?0:(k?-1:1)*599*u}px ${reduced?0:Math.sin(u*Math.PI)*(k?-72:72)}px`;
     tag.style.opacity=1-Math.sin(u*Math.PI)*.55;
    }
   },swap);return;
  }
  case 'prevPage':case 'nextPage':if(!$s('.leaf[data-busy]'))settleTurn(startTurn(a==='nextPage'?-1:1),true);return;
  case 'advance':if(v.typing){const label=$s('[data-phrase]');if(label){tweens.delete(label);label.textContent=label.dataset.full}v.typing=false;return}if(v.step>=2){leave();return}v.step++;minor(id,'dialogue');return;
  case 'skip':goto('skip',point);return;
  case 'goLesson':goto('goLesson',point);return;
  case 'bare':v.prose=!v.prose;v.auto=false;minor(id,'content');return;
  case 'auto':v.auto=!v.auto;minor(id,'dialogue');return;
  case 'changeNote':v.note=!v.note;minor();return;
  case 'note':v.note=true;goto('index',point);return;
  case 'index':v.note=false;goto('index',point);return;
  case 'explain':v.explain=true;minor();return;
  case 'readPrev':case 'readNext':
   v.section=cap(v.section+(a==='readPrev'?-1:1),0,6);
   if(id==='quiz'){v.explain=false;leave('read')}else minor(id,'content');return;
  case 'saveReplay':if(!v.saved){v.saved=true;minor();toast('保存状态 · 模拟')}return;
  case 'rewind':case 'forward':v.rewind=cap(v.rewind+(a==='rewind'?-1:1),0,8);minor(id,'content');return;
  case 'playRecord':if(v.rewind===8)v.rewind=0;v.playRecord=!v.playRecord;minor(id,'content');return;
 }
 if(op==='reward'){v.reward=i;goto('transfer',point);return}
 if(byID[a])goto(a,point);
}
// 评审工具栏只影响本地样张。手机模式也可以直接用鼠标测试按压和拖出。
function visible(){
 let q=$('search').value.trim().toLowerCase();
 return pages.filter(p=>enabled(p)&&(!q||[p.title,p.group,p.owner,p.id].join(' ').toLowerCase().includes(q)));
}
function listScenes(){
 const list=visible();
 let html='';
 for(const [g,ic] of groups){
  const rows=list.filter(p=>p.group===g);if(!rows.length)continue;
  html+=`<h3>${g}</h3>`+rows.map(p=>`<button data-view="${p.id}" aria-current="${id===p.id}" title="${p.owner}">${ico(({audio:'gear',visual:'sun',replays:'restart',resources:'download',theme:'mountain',queue:'time',server:'web',agent:'agent',connection:'key',notice:'help',manage:'list',seats:'stones',tech:'slider'})[p.id]||ic,17)}${p.title}</button>`).join('');
 }
 library.innerHTML=html||'<p style="padding:24px 8px">暂无匹配场景</p>';
 $('total').textContent=list.length+' 组';
}
function labelPage(){
 $('section').textContent=cfg().group===cfg().title?'对战入口':cfg().group;
 $('name').textContent=cfg().title;
 $('gesture').innerHTML=ico(['mouse','web','phone'][platform],17)+pc().label;
 $('hint').textContent=cfg().tip;
 $('spec').innerHTML=ico('slider',16)+'动效参数';
 const l=pages.filter(enabled);
 $('idx').textContent=String(l.indexOf(cfg())+1).padStart(2,'0')+' / '+l.length;
 for(const el of library.querySelectorAll('button'))el.setAttribute('aria-current',el.dataset.view===id);
 const el=library.querySelector('button[aria-current="true"]');
 if(el){
  const r=el.getBoundingClientRect(),p=library.getBoundingClientRect();
  if(r.top<p.top||r.bottom>p.bottom)library.scrollTop+=r.top-p.top-p.height*.35;
 }
}
function navToggle(show){
 nav.classList.toggle('show',show);
 $('shade').hidden=!show;
}
function choosePlatform(n,reset=false){
 platform=n;
 $('platforms').innerHTML=platforms.map((p,i)=>`<button data-platform="${i}" aria-pressed="${n===i}">${ico(p.icon)}${p.name}</button>`).join('');
 listScenes();
 const valid=enabled(cfg());
 if(!valid||reset)stack=[];
 if(!valid)id='audio';
 if(platform===1)stack=stack.filter(s=>enabled(byID[s.k]));
 loadPage(id,{keep:true});
}
function showInfo(guide=false){
 const [label,a,b]=rules[kind()];
 const rate=pc().z;
 const perc=(100*Math.exp(-Math.PI*rate/Math.sqrt(1-rate**2))).toFixed(1);
 $('notesBody').innerHTML=guide?`<h2>动手试一试</h2>
  <p>直接点游戏里的控件。先选玩家对战，在三个平台之间切换，再试试按住、滑出和松手。</p>
  <p>按「播放开合」能完整看一轮。连续按「打开」和「关闭」可测试中途反向。拖动曲线逐帧看主层的时间进度，点倍速可慢放。键盘用 Tab 切换焦点，Enter 确认，Esc 返回。</p>
  <p>这是局外界面的离线动效稿，使用现有游戏素材与示例数据。Windows 和手机包含原生资源示意，WebGL 隐去原生更新。所有外部操作都不会实际执行。</p>`:
  `<h2>${cfg().title} · ${label}</h2><small>${cfg().owner}</small>
  <div class="stats"><b>${duration(true)} ms<em>打开</em></b><b>${duration(false)} ms<em>关闭</em></b><b>${reduced||['cover','book','system'].includes(kind())?'—':rate}<em>阻尼比 ζ</em></b></div>
  <p>打开时，${a}。关闭时，${b}。</p>
  <p>${pc().name}　${pc().description}</p>
  <p>${reduced?'减弱动态已开启。只保留短淡变和必要的状态指示。':kind()==='system'?'原生启动兜底直接显示，不引入动画依赖。':kind()==='cover'||kind()==='book'?'沿用专用时间线，不给遮挡或纸张叠加弹簧。':`按住时图面收至 ${(pc().press*100).toFixed(1)}%，松手 ${pc().up} ms 回稳。开场弹簧第一次超出约 ${perc}% 的移动距离，透明度不超调。`}</p>`;
 $('notesBody').innerHTML+=`<a href="01_三端交互.svg" target="_blank">三端设计图</a><a href="02_开关场分层.svg" target="_blank">开关场分层</a><a href="03_交付说明.md" target="_blank">交付说明</a><a href="04_DOTween参考.cs.txt" target="_blank">DOTween 参考</a>`;
 $('notes').showModal();
}
function fit(){
 const box=viewport.getBoundingClientRect();
 document.documentElement.style.setProperty('--S',Math.min(box.width/1920,box.height/1080));
}
async function fullscreen(){
 if(document.fullscreenElement)await document.exitFullscreen();
 else if(viewport.classList.contains('full'))viewport.classList.remove('full');
 else{
  try{await viewport.requestFullscreen()}catch{viewport.classList.add('full')}
 }
 fit();
}
function sibling(dir){
 const l=visible();if(!l.length)return;
 const n=l.indexOf(cfg());loadPage(l[(n+dir+l.length)%l.length].id);
}
function blurAll(){
 cancelPress();
 if(document.hidden)$('cycle').dataset.active='';
 if(v.auto||v.playRecord){v.auto=v.playRecord=false;minor()}
 for(const h of all('.thumb'))h.style.setProperty('--thumb',1);
 if(document.hidden){stopCycle();$('cycle').dataset.active='';if(running)sample(1,true)}
}
function init(){
 for(const [name,k] of Object.entries({find:'search',prev:'left',next:'right',guide:'help',mobileNav:'list',dismiss:'close',expand:'expand',exitFull:'close'}))$(name).innerHTML=ico(k,20);
 library.onclick=e=>{const b=e.target.closest('[data-view]');if(b){navToggle(false);loadPage(b.dataset.view)}};
 $('platforms').onclick=e=>{const n=e.target.closest('[data-platform]');if(n)choosePlatform(Number(n.dataset.platform))};
 $('find').onclick=()=>{const f=$('search');f.hidden=!f.hidden;f.value='';listScenes();if(!f.hidden)f.focus()};
 $('search').oninput=listScenes;
 $('mobileNav').onclick=()=>navToggle(!nav.classList.contains('show'));
 $('shade').onclick=()=>navToggle(false);
 $('enter').onclick=()=>replay(true);$('leave').onclick=()=>replay(false);
 $('cycle').onclick=cycle;
 $('speed').onclick=()=>{
  const right=speed===1?.5:speed===.5?.25:1;
  const ms=now();
  if(running)clock=ms-progress*duration()/right;
  speed=right;$('speed').textContent=speed+'×';
 };
 $('seek').oninput=e=>{stopCycle();$('cycle').dataset.active='';running=false;after=null;scene.inert=true;track(direction>0,true);sample(Number(e.target.value)/1000);scene.inert=!(direction===1&&progress>=1||direction===-1&&progress<=0)};
 $('reduce').setAttribute('aria-pressed',reduced);
 $('reduce').onclick=()=>{reduced=!reduced;$('reduce').setAttribute('aria-pressed',reduced);loadPage(id,{keep:true})};
 $('expand').onclick=$('exitFull').onclick=fullscreen;
 $('spec').onclick=()=>showInfo();
 $('guide').onclick=()=>showInfo(true);
 $('dismiss').onclick=()=>$('notes').close();
 document.addEventListener('keydown',e=>{
  if(e.key==='Tab')document.body.classList.add('keys');
  if($('notes').open||$('comparePanel').open||e.repeat)return;
  if(e.key==='Escape'){
   if(document.fullscreenElement)return;
   if(viewport.classList.contains('full')){fullscreen();return}
   if(nav.classList.contains('show')){navToggle(false);return}
   if(e.target.matches('input')){e.target.blur();return}
   if(!running&&scene.inert)replay(true);else if(!running||direction===1)leave();
  }
  if(!e.target.matches('input,button')&&!e.altKey&&!e.ctrlKey&&!e.metaKey){
   if(e.key==='ArrowRight')sibling(1);
   if(e.key==='ArrowLeft')sibling(-1);
   if(e.code==='Space'){e.preventDefault();cycle()}
  }
 });
 window.addEventListener('blur',blurAll);
 document.addEventListener('visibilitychange',()=>{if(document.hidden)blurAll()});
 new ResizeObserver(fit).observe(viewport);
 window.addEventListener('resize',()=>{fit();if(innerWidth>1020&&innerHeight>635)navToggle(false)});
 fit();choosePlatform(platform,true);
}

// 按压只写按钮图面。命中、裁剪框和同排相邻元素都保留原矩形。
let pressed=null,hover=null;
function localXY(e){
 const r=stage.getBoundingClientRect();
 return {x:(e.clientX-r.left)*1920/r.width,y:(e.clientY-r.top)*1080/r.height};
}
function faceState(b,mode){
 if(!b||!b.isConnected||b.disabled)return;
 const el=b.querySelector('.face');if(!el)return;
 const down=mode==='down',up=mode==='over',w=platform===1;
 const keepSize=b.closest('.seg')||b.classList.contains('switch')||b.classList.contains('chapter')||b.classList.contains('liftable');
 const scale=reduced?1:down?pc().press:up&&!keepSize?pc().hover:1;
 const dy=reduced||keepSize?0:down?4:up&&!w?-4:0;
 const set=(k,goal,initial,unit,ms,mode)=>{
   let prev=Number.parseFloat(el.style.getPropertyValue(k));
   tween(el,k,Number.isFinite(prev)?prev:initial,goal,ms,mode,p=>el.style.setProperty(k,p+unit));
 };
 const ms=down?pc().down:up&&Number.parseFloat(el.style.getPropertyValue('--scale')||1)>=1?130:pc().up;
 set('--scale',scale,1,'',ms,down?'opacity':'spring');
 set('--lift',dy,0,'px',ms,down?'opacity':'spring');
 set('--shine',up?(w?.95:.54):down?.74:0,0,'',down?63:123,'opacity');
 const img=b.querySelector('.chapterImg');
 if(img)tween(img,'zoom',Number(img.dataset.scale||1),up&&!reduced?(w?1.025:1.06):1,160,'opacity',f=>{img.dataset.scale=f;img.style.transform=`scale(${f})`});
 const c=b.querySelector('.copy');
 if(c)tween(c,'offset',Number(c.dataset.dx||0),up&&!reduced?(w?5:9):0,177,'spring',x=>{c.dataset.dx=x;c.style.transform=`translateX(${x}px)`});
 if(b.matches('.liftable')&&!up&&!down)el.style.rotate='none';
}
function aim(b,m){
 if(!b||b.disabled)return;
 const bi=b.getBoundingClientRect();
 const x=cap((m.clientX-bi.left)/bi.width),y=cap((m.clientY-bi.top)/bi.height);
 const f=b.querySelector('.face');
 if(platform===2||m.pointerType==='touch')f.style.setProperty('--at',`${x*60+20}% ${y*60+20}%`);
 else f.style.setProperty('--at','50% 50%');
 if(!reduced&&b.matches('.liftable')&&platform===0&&m.pointerType==='mouse')f.style.rotate=`${y-.5} ${.5-x} 0 ${Math.hypot(x-.5,y-.5)*8}deg`;
}
function setHover(b){
 if(b===hover)return;
 if(hover&&hover!==pressed?.button)faceState(hover,'idle');
 hover=b&&!b.disabled?b:null;
 if(hover&&!pressed)faceState(hover,'over');
}
function moveInside(b,e){
 const r=b.getBoundingClientRect();
 return e.clientX>=r.left&&e.clientX<=r.right&&e.clientY>=r.top&&e.clientY<=r.bottom;
}
function cancelPress(){
 const p=pressed;pressed=null;
 if(p){
  faceState(p.button,'idle');
  if(p.mode==='turn')settleTurn(p,false);
  if(p.mode==='sheet')finishPull(p,false);
  if(stage.hasPointerCapture?.(p.pointer))stage.releasePointerCapture(p.pointer);
 }
 setHover(null);
}
function turnState(p,d){
 const el=p.node;
 const f=cap(d);
 el.style.transform=`perspective(2700px) rotateY(${p.sign<0?-178*f:-178+178*f}deg)`;
 el.style.opacity=reduced?0:Math.min(f*8,(1-f)*9,1);
}
function startTurn(sign){
 const t=document.createElement('div');t.className='leaf';scene.appendChild(t);
 const p={sign,node:t,f:0,changed:false};
 turnState(p,0);return p;
}
function settleTurn(p,yes){
 const end=v.openBook+(p.sign<0?1:-1),valid=end>=0&&end<=(id==='project'?1:2);
 let commit=yes&&valid;
 if(!p.node.isConnected)return;
 const key=p.node;
 key.dataset.busy='1';
 tween(key,'page',p.f,commit?1:0,commit?372:228,commit?'opacity':'spring',u=>{
  turnState(p,u);
  if(commit&&!p.changed&&u>.45){
    p.changed=true;v.openBook=end;
    const box=document.createElement('div');box.innerHTML=book(id);
    const el=$s('[data-spread]');if(el)el.innerHTML=box.querySelector('[data-spread]').innerHTML;
    const a=$s('[data-a="action"]');if(a)a.innerHTML=box.querySelector('[data-a="action"]').innerHTML;
  }
 },()=>{key.remove();if(yes&&!valid)toast(end<0?'已经是第一页':'已到最后一页')});
}
function finishPull(p,commit){
 if(!p.node.isConnected)return;
 if(commit){
   const t=tokens.find(t=>t.node===p.node);
   if(t){t.pose.y=190;t.pose.s=1;t.pose.x=0;t.p=cap(1-p.f/190);t.velocity=-.001}
   p.node.style.translate='';leave();
 }else tween(p.node,'pull',p.f,0,270,'spring',u=>p.node.style.translate=`0 ${u}px`,()=>{p.node.style.translate=''});
}
stage.addEventListener('pointerover',e=>{
 const b=e.target.closest('.hit');
 if(e.pointerType==='mouse'&&platform!==2&&!pressed&&b&&scene.contains(b))setHover(b);
});
stage.addEventListener('pointerout',e=>{if(hover&&!hover.contains(e.relatedTarget))setHover(null)});
stage.addEventListener('pointerdown',e=>{
 document.body.classList.remove('keys');
 if(!e.isPrimary||e.button!==0||pressed||scene.inert||!scene.contains(e.target))return;
 const pos=localXY(e);
 if(e.target.matches('input'))return;
 const b=e.target.closest('.hit'),sc=e.target.closest('.scroll'),flip=e.target.closest('[data-turn]'),sheet=e.target.closest('[data-grip]');
 const mode=flip?'turn':sheet&&(platform===2||e.pointerType==='touch')?'sheet':sc?'scroll':b?'tap':'none';
 if(mode==='none'&&id==='theme'&&e.target.matches('.veil')){leave();return}
 if(mode==='none'||b?.disabled||$s('.leaf[data-busy]'))return;
 if(e.pointerType!=='mouse')setHover(null);
 pressed={button:b,mode,pointer:e.pointerId,pos,prev:e.clientY,t:now(),canceled:false,sc,scrollTop:sc?.scrollTop||0,f:0};
 if(mode==='sheet')pressed.node=sheet.closest('[data-a="pane"]');
 if(mode==='turn')Object.assign(pressed,startTurn(pos.x>960?-1:1));
 if(b){aim(b,e);faceState(b,'down')}
 if(!sc||e.pointerType==='mouse')stage.setPointerCapture(e.pointerId);
});
stage.addEventListener('pointermove',e=>{
 let p=pressed;
 if(!p){if(hover)aim(hover,e);return}
 if(e.pointerId!==p.pointer)return;
 const pos=localXY(e),dx=pos.x-p.pos.x,dy=pos.y-p.pos.y;
 if(p.mode==='turn'){p.f=cap(p.sign*dx/740);turnState(p,p.f);return}
 if(p.mode==='sheet'){p.f=reduced?0:Math.max(0,Math.min(155,dy*.68));p.node.style.translate=`0 ${p.f}px`;return}
 const dist=Math.hypot(dx,dy)*stage.getBoundingClientRect().width/1920;
 if(p.sc&&Math.abs(dy)>13&&e.pointerType==='mouse')p.sc.scrollTop=p.scrollTop-dy;
 if(!p.canceled&&p.button&&(!moveInside(p.button,e)||(p.sc&&dist>7)||((platform===2||e.pointerType==='touch')&&dist>13))){
  p.canceled=true;faceState(p.button,'idle');
 }
});
stage.addEventListener('pointerup',e=>{
 const p=pressed;
 if(!p||p.pointer!==e.pointerId)return;
 pressed=null;
 if(stage.hasPointerCapture(e.pointerId))stage.releasePointerCapture(e.pointerId);
 if(p.mode==='turn'){settleTurn(p,p.f>=.32);return}
 if(p.mode==='sheet'){finishPull(p,p.f>112&&!reduced);return}
 const b=p.button;
 if(!b)return;
 const ok=!p.canceled&&moveInside(b,e)&&!b.disabled&&scene.contains(b);
 const over=ok&&platform!==2&&e.pointerType==='mouse';
 hover=over?b:null;
 faceState(b,over?'over':'idle');
 if(ok)command(b.dataset.go,b,p.pos);
});
for(const type of ['pointercancel','lostpointercapture'])stage.addEventListener(type,e=>{if(pressed&&pressed.pointer===e.pointerId)cancelPress()});
// 点击事件只为键盘、读屏及系统激活而保留，指针抬起已单独结算。
stage.addEventListener('click',e=>{
 const b=e.target.closest('.hit');
 if(e.detail!==0||!b||b.disabled||!scene.contains(b)||scene.inert)return;
 faceState(b,'down');
 setTimeout(()=>faceState(b,'idle'),78);
 command(b.dataset.go,b,{x:960,y:532});
});
stage.addEventListener('wheel',e=>{
 const view=e.target.closest('.scroll');
 if(view){
   const old=view.scrollTop;view.scrollTop+=e.deltaY;
   if(view.scrollTop!==old)e.preventDefault();
   if(pressed)cancelPress();setHover(null);
 }
},{passive:false});
stage.addEventListener('input',e=>{
 const el=e.target;
 if(el.dataset.range){
   v[el.dataset.range]=Number(el.value);
   el.parentNode.querySelector('.value').style.width=el.value+'%';
   el.parentNode.querySelector('.thumb').style.left=el.value+'%';
   $s(`[data-amount="${el.dataset.range}"]`).textContent=el.value+'%';
 }else if(el.dataset.field){
   v[el.dataset.field]=el.value;
   if(el.dataset.field==='filter'){
    let n=0;
    for(const [i,row] of all('.modelRow').entries()){
      row.hidden=!models[i].toLowerCase().includes(el.value.trim().toLowerCase());
      if(!row.hidden)row.style.top=(6+n++*116)+'px';
    }
    $s('.scroll').scrollTop=0;
   if(!n)toast('没有匹配的模型');
   }
 }
});
function thumb(e,down){
 if(!e.target.dataset?.range)return;
 const h=e.target.parentNode.querySelector('.thumb');
 tween(h,'thumb',1,down?1.14:1,down?80:pc().up,down?'opacity':'spring',u=>h.style.setProperty('--thumb',reduced?1:u));
}
stage.addEventListener('pointerdown',e=>thumb(e,true));
for(const n of ['pointerup','pointercancel','lostpointercapture'])stage.addEventListener(n,e=>thumb(e,false));
function toast(str){
 if(!scene||!str)return;
 clearTimeout(timer);
 let el=$s('.bubble');
 if(!el){el=document.createElement('div');el.className='bubble';el.setAttribute('role','status');scene.appendChild(el)}
 el.textContent=str;
 const set=u=>{el.style.opacity=cap(u);el.style.translate=`0 ${reduced?0:23*(1-u)}px`};
 tween(el,'toast',0,1,214,'spring',set);
 timer=setTimeout(()=>tween(el,'toast',1,0,136,'opacity',set,()=>el.remove()),1480);
}
function minor(k=id,zone='pane',preserve=true){
 // 局部状态刷新时保留列表位置，卡片不重新弹入。
 const y=$s('.scroll')?.scrollTop??0,focus=document.activeElement?.dataset?.go;
 const auto=v.auto,playRecord=v.playRecord;
 loadPage(k,{keep:true,rest:true});
 if(id==='models'&&v.filter)$s('[data-field="filter"]').dispatchEvent(new Event('input',{bubbles:true}));
 if($s('.scroll')&&preserve)$s('.scroll').scrollTop=y;
 const group=$s(`[data-a="${zone}"]`)||$s('[data-a="pane"]');
 if(group)tween(group,'sub',0,1,platform===1?147:228,'opacity',u=>{group.style.opacity=.65+.35*u;group.style.translate=`${reduced?0:(1-u)*9}px 0`});
 if(focus&&document.body.matches('.keys'))$s(`[data-go="${focus}"]`)?.focus({preventScroll:true});
 if(auto&&id==='read')startAuto();
 if(playRecord&&id==='review')startRecord();
}
function startAuto(){
 clearInterval(demoTimer);
 if(v.auto)demoTimer=setInterval(()=>{if(v.section<6){v.section++;minor(id,'content')}else{v.auto=false;minor(id,'content')}},3800);
}
function startRecord(){
 clearInterval(demoTimer);
 if(v.playRecord)demoTimer=setInterval(()=>{
   if(v.rewind<8)v.rewind++;
   if(v.rewind===8)v.playRecord=false;
   minor(id,'content');
 },820);
}
function changePick(b,key,n){
 if(key==='prefs'){
  const dest=['audio','visual','resources'][n];if(id===dest)return;
  const active=scene.querySelector('.seg .ink');
  const x=active.getBoundingClientRect().left-active.parentNode.getBoundingClientRect().left;
  loadPage(dest,{rest:true,keep:true});
  const indicator=$s('.seg .ink'),from=x*1920/stage.getBoundingClientRect().width;
  tween(indicator,'pick',from,n*indicator.offsetWidth,pc().up,'spring',u=>indicator.style.transform=`translateX(${u}px)`);
  const el=$s('[data-a="tab"]');
  tween(el,'tab',0,1,duration(),'spring',u=>{el.style.translate=`${reduced?0:(1-u)*(n*indicator.offsetWidth>from?1:-1)*(platform===2?54:27)}px 0`;el.style.opacity=cap(u)});
  if(document.body.matches('.keys'))$s(`[data-go="pick:prefs:${n}"]`)?.focus({preventScroll:true});
  return;
 }
 const group=b.closest('.seg'),before=v[key]||0;
 v[key]=n;
 if(key==='answers')v.explain=false;
 if(group){
   const marker=group.querySelector('.ink'),width=marker.offsetWidth;
   all('.hit',group).forEach((el,i)=>{el.classList.toggle('active',i===n);el.setAttribute('aria-pressed',i===n)});
   tween(marker,'pick',before*width,n*width,pc().up,'spring',u=>marker.style.transform=`translateX(${u}px)`);
 }
 if(!group||key==='resourceTab'||key==='resources'||key==='answers')minor(id,'tab',false);
}
function frame(){raf=0;update(now());if(running||tweens.size)wake()}
// 稳定画框只切透明度。小窗从触发方向靠近，手机底部浮层保留独立的垂直行程。
function pose(role,index){
 const k=kind(),m=platform===2,w=platform===1;
 let x=0,y=0,s=1,a=0,delay=index*pc().stagger;
 if(k==='hall'){x=role==='row'?(m?0:w?16:47):0;y=m?53:14;s=role==='figure'?1:.974}
 if(k==='page'||k==='route'){x=k==='route'?(m?108:w?31:55):(m?0:w?19:0);y=role==='heading'?-16:m?56:w?13:32;s=m?.961:w?1:.978}
 if(k==='grid'){y=m?74:w?24:42;s=m?.92:w?.982:.953}
 if(k==='dialog'||k==='pop'||k==='sheet'||k==='list'){
   x=m||w?0:origin.x*(k==='pop'?66:34);
   y=m?(k==='sheet'?190:k==='dialog'?80:61):w?16:22+origin.y*18;
   s=m?(k==='sheet'?.988:.92):w?.977:k==='pop'?.9:.945;
 }
 if(k==='tabs'||role==='tab'){s=1;x=m?60:w?19:32;y=0;delay=0}
 if(k==='tabs'&&role==='pane'){x=0;y=m?51:18;s=w?.989:.96;delay=0}
 if(k==='result'){y=m?83:w?26:46;s=w?.986:.944}
 if(k==='talk'){y=m?63:w?20:39;s=role==='dialogue'?.979:1}
 if(k==='duet'){x=(role==='left'?-1:role==='right'?1:0)*(w?35:m?112:92);s=role==='heading'?.919:1}
 if(k==='panel'||k==='float'||k==='banner'){y=(k==='panel'?1:-1)*(m?54:w?15:29);s=w?1:.979}
 if(role==='heading'&&k!=='duet'){x=0;y=m?20:-18;s=.986}
 if(role==='action'&&k!=='book'){x=0;y=m?42:w?14:23;s=.985}
 if(role==='figure'){y=0;x=m?-35:w?-19:-48;s=1}
 if(role==='row'&&k==='list'){y=m?36:20;x=0;s=1}
 if(role==='surface'||role==='back'||role==='veil'||k==='cover'||k==='system'){x=y=0;s=1;delay=0}
 if(k==='book'&&role==='action'){x=0;y=19;delay=665}
 if(reduced){x=y=delay=0;s=1}
 return {x,y,s,delay,a};
}
function collect(){
 tokens=all('[data-a]').map(node=>{
  const i=Number(node.dataset.i||0),role=node.dataset.a;
  return {node,i,role,pose:pose(role,i),p:0,alpha:0,velocity:0};
 });
}
// 根面板的纸页使用现有开书节拍，翻页时另由指针拖动。开关共用同一条时间线。
function paper(node,role,i,p){
 if(role==='paper'){node.style.opacity=cap((p-.05)/.32);return}
 if(role==='cover'){node.style.opacity=1-L(cap((p-.065)*3.8));return}
 if(role==='leaf'){
  const u=L(cap((p-.11-i*.087)/.606));
  node.style.transform=`perspective(2650px) rotateY(${-179.8*u}deg)`;
  node.style.opacity=cap(Math.min(u*8,(1-u)*7))*(1-.06*i);return;
 }
}
function poseAt(t,q,alpha){
 const el=t.node,p=t.pose;
 if(kind()==='book'&&!reduced&&['paper','cover','leaf'].includes(t.role)){paper(el,t.role,t.i,cap(q));return}
 if(t.role==='leaf'||t.role==='cover'){el.style.opacity=0;return}
 if(kind()==='cover'){el.style.opacity=1;return}
 const phase=1-q;
 el.style.opacity=cap(alpha);
 if(p.x||p.y||p.s!==1)el.style.transform=`translate3d(${phase*p.x}px,${phase*p.y}px,0) scale(${1+(p.s-1)*phase})`;
}
function sample(r,real=false){
 progress=r;
 const entering=direction>0, len=Math.max(1,duration()),at=r*len, book=kind()==='book'&&!reduced;
 for(const t of tokens){
  const delay=t.wait, u=cap((at-delay)/(len-delay));
  let mode=t.mode;
  if(book&&['cover','leaf','paper'].includes(t.role)){
    const target=entering?1:0;
    t.p=mix(t.start,target,cap(at/910));t.alpha=1;t.velocity=0;
  }else{
    const get=u=>value(u,t.start,entering?1:0,t.v,mode);
    t.p=get(u);
    t.velocity=u>=1||u===0?0:(get(u+.00025)-get(u-.00025))/.0005/(len-delay);
    let o=cap((at-delay)/(len-delay)*t.fast);
    t.alpha=mix(t.startAlpha,entering?1:0,L(o));
    if(kind()==='cover')t.alpha=1;
  }
  poseAt(t,t.p,t.alpha);
 }
 if(book)scene.style.opacity=entering?mix(+scene.dataset.startOpacity,1,L(cap(at/115))):+scene.dataset.startOpacity*(1-L(cap((at-910)/280)));
 else if(kind()==='cover')scene.style.opacity=entering?1:scene.dataset.startOpacity*(1-L(r));
 else scene.style.opacity=1;
 $('seek').value=Math.round(r*1000);
 $('clock').innerHTML=`${Math.round(r*duration())}<span> / ${duration()}</span> ms`;
 $('pin').setAttribute('transform',`translate(${420*r} 0)`);
 if(real&&r>=1){
  running=false;
  const f=after;after=null;
  scene.inert=!entering;
  if(entering)settled();
  f?.();
 }
}
function track(open,reset){
 const lastOpacity=scene.style.opacity;
 scene.dataset.startOpacity=reset||lastOpacity===''?1:Number(lastOpacity);
 direction=open?1:-1;
 const len=Math.max(1,duration());
 for(const t of tokens){
  if(reset){t.p=t.alpha=open?0:1;t.velocity=0}
  t.wait=open&&reset?Math.min(t.pose.delay||0,len*(kind()==='book'?.79:.32)):0;
  t.fast=!open||reduced||t.role==='back'||t.role==='veil'?1:1.7;
  t.mode=reduced||['back','veil','surface'].includes(t.role)||kind()==='cover'?'opacity':open?'spring':'exit';
  t.start=t.p;t.startAlpha=t.alpha;
  t.v=cap(t.velocity*(len-t.wait),-2.7,2.7);
 }
 $('enter').setAttribute('aria-pressed',open);
 $('leave').setAttribute('aria-pressed',!open);
 drawPlot();
}
function start(open,reset=false,done=null){
 cancelPress();
 after=done;
 scene.inert=true;
 track(open,reset);
 running=true;clock=now();
 sample(duration()?0:1,true);wake();
}
function stopCycle(){
 clearTimeout(cycleTimer);cycleTimer=0;after=null;
 $('cycle').innerHTML=ico('play',17)+'播放开合';
}
function cycle(){
 if(cycleTimer||$('cycle').dataset.active==='yes'){
   running=false;stopCycle();$('cycle').dataset.active='';return;
 }
 $('cycle').dataset.active='yes';
 $('cycle').innerHTML=ico('pause',16)+'暂停';
 const backIn=()=>{cycleTimer=setTimeout(()=>{cycleTimer=0;start(true,false,()=>{$('cycle').dataset.active='';stopCycle()})},Math.min(650,210/speed))};
 start(true,true,()=>{cycleTimer=setTimeout(()=>{cycleTimer=0;start(false,false,backIn)},Math.min(1100,650/speed))});
}
function drawPlot(){
 const plot=$('plot');
 const curve=()=>{
  let result='';
  for(let i=0;i<=84;i++){
   let u=i/84,p=value(u,direction>0?0:1,direction>0?1:0,0,reduced||kind()==='cover'?'opacity':kind()==='book'?'linear':direction>0?'spring':'exit');
   result+=`${i?'L':'M'}${5*i} ${(32-24*p).toFixed(2)}`;
  }return result;
 };
 plot.innerHTML=`<path d="M0 8H420M0 32H420" stroke="#315055" stroke-width=".9"/><path d="${curve()}" stroke="#86dfbe" fill="none" stroke-width="1.8" vector-effect="non-scaling-stroke"/><g id="pin"><path d="M0 1V37" stroke="#ffd587" stroke-width="2" vector-effect="non-scaling-stroke"/><path d="M-4 0h8L0 5Z" fill="#ffd587"/></g>`;
}
function clearScene(){
 cancelPress();running=false;
 $('cycle').dataset.active='';stopCycle();tweens.clear();
 clearTimeout(timer);clearInterval(demoTimer);demoTimer=0;epoch++;
}
const modalPage=k=>['transfer','skip','audio','visual','resources','manage','version','history','download','confirm','quit','lesson','tech','theme','invite','queue','notice','seat','remove','support','journal','index','zoom','quiz','end','chapter','resume','boss'].includes(k);
function underneath(k,level=0){
 if(!k||level>=4)return '';
 let parent=byID[k].parent;
 if(['audio','visual','resources','version','manage','download','history'].includes(k))parent='home';
 const layers=modalPage(k)&&parent?underneath(parent,level+1):'';
 return layers+`<div class="scene" aria-hidden="true">${paintScene(k)}</div>`;
}
function loadPage(k,{trail=false,rest=false,point=null,keep=false}={}){
 if(!byID[k]||!enabled(byID[k]))return;
 const was=id;
 clearScene();
 if(!trail&&!keep){stack=[];resumeFocus='';}
 if(trail&&was!==k)stack.push({k:was,btn:resumeFocus});
 id=k;
 if(!keep){
  v.auto=v.prose=v.playRecord=v.ready=v.explain=false;v.step=0;
  if(k==='index'&&(!trail||resumeFocus!=='note'))v.note=false;
  if(k==='memories'||k==='project')v.openBook=0;
  if(k==='seat'&&v.seats[2]===undefined)v.seats[2]=0;
  if(k==='models')v.filter='';
 }
 const parent=stack.at(-1)?.k||cfg().parent;
 origin=point||{x:0,y:.42};
 let behind=parent;
 if(k==='home'||k==='startup')behind=null;
 if(['visual','resources'].includes(k)&&!stack.length)behind='home';
 const under=underneath(behind);
 stage.innerHTML=`<div class="under" inert>${under||cover('MagicCottage')}</div><div class="scene active">${paintScene(k)}</div>`;
 scene=stage.querySelector('.active.scene');
 collect();
 labelPage();
 if(rest){track(true,true);sample(1);scene.inert=false;settled()}
 else {
  start(true,true);
  // 从原控件卸力，反馈在过场下方完成，业务打开不等待按钮的回弹。
  if(point&&trail&&resumeFocus&&!reduced){
   const old=stage.querySelector('.under [data-go="'+resumeFocus+'"] .face');
   if(old)tween(old,'fromPress',pc().press,1,pc().up,'spring',u=>old.style.setProperty('--scale',u));
  }
 }
}
function goto(k,point=null){
 if(k===id)return;
 if(k==='home')loadPage('home',{point});
 else loadPage(k,{trail:true,point});
}
function leave(returnTo){
 if(!scene)return;
 stopCycle();$('cycle').dataset.active='';
 const prev=stack.at(-1);
 let to=returnTo||prev?.k||cfg().parent||'home';
 if(id==='home'&&!returnTo){if(direction===1)replay(false);return}
 if(!enabled(byID[to]))to='home';
 start(false,false,()=>{
  if(prev&&to===prev.k)stack.pop();else stack=[];
  loadPage(to,{rest:true,keep:true});
  if(prev?.btn&&document.body.matches('.keys'))$s(`[data-go="${prev.btn}"]`)?.focus({preventScroll:true});
 });
}
function replay(open){
 stopCycle();$('cycle').dataset.active='';
 const reset=direction===(open?1:-1)&&progress>=1;
 start(open,reset);
}
function settled(){
 const label=$s('[data-phrase]');
 v.typing=false;
 if(label&&!reduced){
   const str=label.dataset.full||label.textContent;label.dataset.full=str;v.typing=true;
   tween(label,'type',1,str.length,Math.max(550,str.length*50),'linear',n=>{label.textContent=str.slice(0,Math.floor(n))},()=>v.typing=false);
 }
 if(id==='notice'&&!cycleTimer&&$('cycle').dataset.active!=='yes'){
   clearTimeout(timer);timer=setTimeout(()=>{if(!scene.inert&&!running)leave()},3000);
 }
 if(kind()==='cover'&&id!=='failure'&&!reduced){
  const f=$s('[data-demo="fill"]'),s=$s('[data-demo="stone"]'),label=$s('[data-demo="label"]'),bar=$s('[data-demo="bar"]');
  function vary(p){
    if(f)f.style.clipPath=`inset(0 ${100-p}% 0 0)`;
    if(s)s.style.transform=`translateX(${7.6*p}px)`;
    if(label)label.textContent='✦　'+Math.floor(p)+'%';
    if(bar)bar.style.width=p+'%';
  }
  if(f||bar)tween(scene,'progress',0,100,4600,'linear',vary);
 }
}

init();
