// 画面只用仓库原图和可缩放的控件层。网络、存档、复制、支付与外链都没有接入。
const $=id=>document.getElementById(id);
const iconPaths={
 win:'M3 4h18v13H3z M12 17v4M7 21h10',
 web:'M22 12a10 10 0 1 1-20 0 10 10 0 0 1 20 0M2 12H22M12 2C5 8 5 16 12 22C19 16 19 8 12 2',
 phone:'M7 2h10q2 0 2 2v16q0 2-2 2H7q-2 0-2-2V4q0-2 2-2M10 18.5h4',
 help:'M22 12a10 10 0 1 1-20 0 10 10 0 0 1 20 0M9 9a3 3 0 1 1 5 2.3Q12 12.5 12 14m0 3v.3',
 lobby:'M2 11L12 3l10 8M5 9v12h5v-7h4v7h5V9',
 mountain:'M2 20L10 4l4 8 3-5 6 13ZM7 11l3 2 2-2',
 stones:'M12.4 16.9A7.6 7.6 0 1 1 16.9 9M22 15.4a6.6 6.6 0 1 1-13.2 0 6.6 6.6 0 0 1 13.2 0M6 9q.8-2.6 3-3',
 agent:'M3 8Q3 6 6 6h12q3 0 3 2v10q0 2-3 2H6q-3 0-3-2ZM12 6V3M10.5 3h3M8 11v2M16 11v2M10 16h4',
 book:'M12 6Q7 3 2 5v15q5-2 10 1 5-3 10-1V5q-5-2-10 1V21',
 cup:'M6 3h12v5a6 7 0 0 1-12 0ZM6 6H2q0 5 5 5m11-5h4q0 5-5 5m-5 4v5m-5 1h10',
 close:'M6 6l12 12M18 6 6 18',right:'M9 5l7 7-7 7',left:'M15 5l-7 7 7 7',back:'M9 5l-7 7 7 7M2 12h14q5 0 5 5',more:'M5 9l7 7 7-7',
 expand:'M3 9V3h6m6 0h6v6m0 6v6h-6m-6 0H3v-6', play:'M6 4l13 8-13 8Z',pause:'M8 4v16m8-16v16',restart:'M5 9a8 8 0 1 1 0 7M4 3v6h6',
 search:'M17 10a7 7 0 1 1-14 0 7 7 0 1 1 14 0M15 15l6 6',
 list:'M3 6h18M3 12h18M3 18h18',check:'M4 12l5 5 11-11',plus:'M4 12h16M12 4v16',
 time:'M22 12a10 10 0 1 1-20 0 10 10 0 0 1 20 0M12 6v7l4 2',
 slider:'M2 7h11m4 0h5M2 17h5m4 0h11M17 7a2 2 0 1 1-4 0 2 2 0 0 1 4 0M11 17a2 2 0 1 1-4 0 2 2 0 0 1 4 0',
 mouse:'M5 9a7 7 0 0 1 14 0v6a7 7 0 0 1-14 0ZM12 6v4',
 person:'M17 8a5 5 0 1 1-10 0 5 5 0 1 1 10 0M3 21a9 7 0 0 1 18 0',
 swap:'M3 8h17l-5-5m6 13H4l5 5',key:'M15 14a6 6 0 1 0-5-5L2 17v5h5v-3h3l5-5M16 7h.2',
 sun:'M17 12a5 5 0 1 1-10 0 5 5 0 0 1 10 0M12 1v3m0 16v3M1 12h3m16 0h3M4 4l2 2m12 12 2 2M4 20l2-2M18 6l2-2',
 download:'M12 2v13m-6-6 6 6 6-6M3 15v6h18v-6',
 star:'M12 2Q13 11 22 12Q13 13 12 22Q11 13 2 12Q11 11 12 2Z',
 gear:'M12 3l2 2 3-1 3 4-1 3 2 2-2 5-3 .2-2 3H9l-1-3-4-.5-1-5 2-2-1-3 4-3 2 1zM16 12a4 4 0 1 1-8 0 4 4 0 0 1 8 0'
};
function ico(k,w=18){return `<svg width="${w}" height="${w}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.85" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="${iconPaths[k]||iconPaths.star}"/></svg>`}
const v={music:62,sound:82,mute:false,mode:0,quality:3,effects:3,dynamic:true,damage:true,shake:true,flash:true,vsync:true,replay:true,chapter:2,formation:0,theme:0,skill:false,connected:false,rookie:true,receive:true,searching:false,resources:0,selected:1,turn:0,provider:0,enabled:true,seats:[0,1],target:0,tests:[true,false,false,false],advanced:false,openBook:0,step:0,section:0,answers:0,explain:false,duel:0,ready:false,saved:false,empty:false,resourceTab:0,note:false,rewind:0,guide:false,prose:false,version:false,loading:false,progress:0,frame:0};
const modes=['弩雨','炎环','守眼'],names=['星落小径','青藤村','镜湖','迷雾沼泽','寒星原','神殿'],providers=['DeepSeek','OpenAI','Claude','手动配置'],models=['deepseek-flash','deepseek-pro','本地策略','手动模型'];
const escapeText=s=>String(s).replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('"','&quot;');
const rect=(x,y,w,h)=>`left:${x}px;top:${y}px;width:${w}px;height:${h}px;`;
const art=(k,c='')=>`<img class="art ${c}" src="${asset(k)}" draggable="false" alt="">`;
const item=(body,x,y,w,h,cls='',style='',att='')=>`<div class="place ${cls}" style="${rect(x,y,w,h)+style}" ${att}>${body}</div>`;
const pic=(k,x,y,w,h,c='',style='')=>item(art(k,c),x,y,w,h,'',style);
const text=(str,x,y,w,h,size=32,color='#173f3d',c='',style='')=>item(str,x,y,w,h,'txt '+c,`font-size:${size}px;color:${color};${style}`);
const tLeft=(str,x,y,w,h,size=32,color='#173f3d',style='')=>text(str,x,y,w,h,size,color,'left',style);
const actor=(body,x,y,w,h,order=0,cls='',role='content',att='')=>`<div class="actor ${cls}" style="${rect(x,y,w,h)}" data-a="${role}" data-i="${order}" ${att}>${body}</div>`;
const cover=(k,extra='')=>`<div class="stageBack" data-a="back">${k?art(k,'crop'):''}${extra}</div>`;
const dim=()=>'<div class="veil" data-a="veil"></div>';
const fixed=(body,x,y,w,h,c='')=>`<div class="card ${c}" style="${rect(x,y,w,h)}">${body}</div>`;
function hit(action,body,x,y,w,h,cls='',label='',extras=''){
 const aria=label||String(body).replace(/<[^>]*>/g,' ').trim();
 return `<button class="hit ${cls}" style="${rect(x,y,w,h)}" data-go="${action}" aria-label="${escapeText(aria)}" ${action==='-'?'disabled':''} ${extras}><span class="face">${body}</span></button>`;
}
const btn=(a,b,x,y,w=260,h=80,c='vanilla',k='')=>hit(a,(k?ico(k,34):'')+`<span>${b}</span>`,x,y,w,h,c,b);
const iconButton=(a,k,x,y,w,h,label)=>hit(a,art(k,'contain'),x,y,w,h,'circle',label);
const closeAt=(x,y,a='back')=>iconButton(a,'Jade_Close',x,y,72,72,'关闭');
const part=(a,b,x,y,w,h,i,c='vanilla',k='')=>actor(btn(a,b,0,0,w,h,c,k),x,y,w,h,i,'','action');
const head=(a,b='')=>actor(`<div class="heading inline">${a}<em>${b}</em></div>`,370,33,1180,112,0,'','heading');
const heading=(id,i=0)=>actor(art(id,'contain'),420,5,1080,142,i,'','heading');
const back=(a='back',title='返回')=>part(a,title,75,925,211,89,3,'vanilla','back');
const tile=(inner,x,y,w,h,c='porcelain')=>actor(inner,x,y,w,h,0,'card '+c,'pane');
const line=(x,y,w)=>item('',x,y,w,2,'topline');
const mini=(k,w=54)=>`<img alt="" src="${asset(k)}" style="width:${w}px;height:${w}px;object-fit:contain">`;
function toggle(key,x,y,label){
 return hit('toggle:'+key,`<span class="yes">${ico('check',28)}</span><span class="knob" style="transform:translateX(${v[key]?48:0}px)"></span>`,x,y,110,62,'switch',label,`aria-pressed="${v[key]}"`);
}
function picks(key,values,selected,x,y,w,h=72){
 let bw=w/values.length;
 return fixed(`<span class="ink" style="width:${bw}px;transform:translateX(${bw*selected}px)"></span>`+values.map((z,i)=>hit(`pick:${key}:${i}`,z,bw*i,0,bw,h,'plain '+(selected===i?'active':''),'',`aria-pressed="${selected===i}"`)).join(''),x,y,w,h,'seg');
}
function input(id,value,placeholder,x,y,w,k='person',h=79){
 return `<label class="field card" style="${rect(x,y,w,h)}">${ico(k,38)}<input type="text" data-field="${id}" aria-label="${placeholder}" value="${escapeText(v[id]??value)}" placeholder="${placeholder}" autocomplete="off" spellcheck="false" maxlength="45"></label>`;
}
function drag(){return `<div class="dragBar" data-grip><span class="grip"></span></div>`}
function popup(title,body,yes='back',yesText='知道了',noText='取消',danger=false){
 let buttons=noText?btn('back',noText,135,365,314,87)+btn(yes,yesText,510,365,314,87,danger?'danger':'green'):btn(yes,yesText,312,365,336,87,'green');
 return dim()+tile(pic('Jade_Dialog',0,0,960,518)+text(title,55,65,850,70,47)+pic('West_Decor_Rule',213,143,534,30,'contain')+text(body,81,184,798,147,32,'#406963','wide','line-height:1.62')+buttons,480,281,960,518,'sheetShadow');
}
// 固定入口矩形，开关场只移动内层。WebGL 扩展入口沿大厅底边排列。
function home(){
 const entries=[['chapters','开始闯关','Campaign'],['endless','无尽模式','Hourglass'],['pvp','玩家对战','Match'],['quit','我不玩了','Exit'],['project','项目开源','Source']];
 let s=cover('MagicCottage','<div class="frost"></div>')+actor(art('frame_000','contain'),183,95,662,883,0,'','figure');
 s+=actor(pic('Jade_Crest',12,-108,730,485)+text('围棋大作战',-15,0,765,161,107,'#fff3bc','heading'),1100,145,750,160,0,'','heading');
 s+=entries.map(([id,name,src],i)=>actor(hit(id,art('Jade_'+src)+`<b>${name}</b>`,0,0,526,114,i===0?'entry mainAct':'entry'),1243,381+i*124,526,114,i+1,'','row')).join('');
 s+=actor(hit('memories',art('Jade_Album')+text('与鸦鸦的点滴',80,0,222,87,27)+'<i class="badge"></i>',0,0,310,87,'entry','与鸦鸦的点滴'),71,41,310,87,3,'','action');
 s+=actor(iconButton('audio','Jade_Gear',0,0,86,86,'设置'),1750,40,86,86,3,'','action');
 return s+[['cottage','旮旯给木','Cottage'],['gal','回看序章','Opening'],['tutorial','重玩教学','Tutorial']].slice(0,platform===1?3:1).map(([id,label,img],i)=>actor(hit(id,art('Jade_'+img)+text(label,64,0,181,97,29),0,0,256,98,'entry',label),41+280*i,955,256,98,4,'','action')).join('');
}
function west(base,border=''){
 return cover('West_BG_'+base,art('West_Decor_Border'+(border?'_'+border:'')));
}
function pvp(){
 let s=west('Castle','Entry')+heading('West_Heading_Menu');
 s+=actor(text('选择一种方式，与棋友相遇',0,0,920,56,30,'#4b756c'),500,131,920,56,0,'','heading');
 const cards=[['Server','连接自定义服务器','在线匹配','server'],['LAN','局域网联机','同一 Wi-Fi','lan'],['Bot','本地人机','离线练习','@人机对局入口已响应'],['Local','本地双人','同一设备轮流下','@双人对局入口已响应']];
 s+=cards.map(([src,title,cap,dest],i)=>actor(hit(dest,art('West_Mode_'+src)+`<div class="copy">${title}<small>${cap}</small></div>`,0,0,1040,150,'mode '+(!i?'first':''),title),440,209+162*i,1040,150,1+i,'','row')).join('');
 s+=part('tech',v.skill?'决斗操作 · 技巧':'决斗操作 · 经典',132,69,330,86,2);
 s+=part('theme','切换对战背景',1421,69,358,88,2,'green','mountain');
 return s+part('back','返回',355,925,210,86,5,'vanilla','back')+part('lesson','围棋教学',587,925,278,86,5,'vanilla','book')+
 part('agent','Agent 设置',887,925,302,86,5,'vanilla','agent')+part('replays','决斗对局回放',1212,925,358,86,5,'vanilla','restart');
}
function connect(lan){
 let s=west(lan?'Valley':'Observatory',lan?'Lan':'Server')+heading(lan?'West_Heading_LAN':'West_Heading_Server');
 let box=art('West_Panel_1176x756')+tLeft('棋友昵称',91,60,240,84,34)+input('nickname','棋友','棋友昵称',329,60,750);
 if(!lan){
  box+=line(82,169,1012)+tLeft('服务器地址',91,194,240,84,34)+input('endpoint','go.example:8000','域名或 IP 和端口',329,194,750,'web');
  box+=line(82,306,1012)+tLeft('对局模式',91,332,220,86,34)+btn('mode',v.rookie?'新手场 · 二次确认落子':'进阶场 · 直接落子',328,331,750,84,'subtle','swap');
  box+=line(82,455,1012)+text(v.connected?'已连接  ·  可开始匹配':'连接服务器，与在线棋友相遇',96,487,984,78,36,'#167564')+text('填入房主提供的域名或 IP 和端口，连接成功后再匹配',73,579,1030,76,29,'#52746a');
  s+=part('back','返回',370,930,219,85,2,'vanilla','back')+part('connect',v.connected?'重新连接':'连接 / 重连',664,930,401,85,3,'green','web')+part(v.connected?'queue':'-','开始匹配',1143,930,401,85,3,v.connected?'green':'subtle','stones');
 }else{
  box+=tLeft('允许空闲时接收邀请',93,184,429,68,31)+toggle('receive',955,186,'允许接收邀请')+line(83,278,1008);
  let rows=['晴川','星落小径','镜湖','春潮','青藤','白榆'].map((name,i)=>hit(i===1?'-':'invite',art(i===1?'West_Peer_Busy':'West_Peer_Ready')+tLeft(name,115,0,290,106,31)+tLeft(['电脑','手机','电脑'][i%3],418,0,228,106,28,'#66877c')+text(i===1?'对局中':'点击邀请',702,0,216,106,27,'#fffeef'),6,i*120+5,957,109,'',name)).join('');
  box+=v.searching?scroll(rows,98,301,987,353):text(platform===1?'浏览器桥接就绪后可搜索同网棋友':'搜索同网设备，或开启空闲接收邀请',65,367,1046,128,36,'#476d64');
  box+=text('同一 Wi-Fi 下发现附近的设备',60,651,1056,65,28,'#4c766c');
  s+=part('back','返回',379,925,225,88,2,'vanilla','back')+part('searchLan','搜索同网设备',694,925,426,88,3,'green','search')+part('duel','决斗模式',1218,925,323,88,3,'vanilla','star');
 }
 return s+tile(box,372,154,1176,756,'');
}
function scroll(content,x,y,w,h){
 return `<div class="scroll" tabindex="0" role="region" aria-label="可滚动列表" style="${rect(x,y,w,h)}">${content}</div>`;
}
// 主题面板按项目 PvpThemePicker 的合图坐标读取。
function theme(){
 const crop=(x,y,w,h)=>`<span class="abs" style="${rect(0,0,w,h)}overflow:hidden"><img class="abs" style="${rect(-x,-y,1152,1024)}" src="${asset('PvpTheme')}" alt=""></span>`;
 let s=crop(0,0,1152,540)+hit('back','',1043,21,84,84,'circle','关闭');
 for(let i=0;i<2;i++){
   let x=62+536*i;
   s+=hit('chooseTheme:'+i,crop(0,0,0,0),x,129,492,346,'','选择'+['水墨山水','希腊神殿'][i]);
   if(i===v.theme)s+=item(crop(644,686,168,66),x+291,166,168,66);
 }
 return dim()+tile(s,384,270,1152,540,'');
}

// 设置页共用同一张底板，页内运动只影响内容和选中底板。
function audioSlider(k,img,label,y){
 return pic(img,86,y,62,62,'contain')+tLeft(label,164,y,228,62,30)+`<div class="slider" style="${rect(385,y-6,506,78)}"><span class="rail"></span><span class="value" style="width:${v[k]}%"></span><span class="thumb" style="left:${v[k]}%"></span><input type="range" aria-label="${label}" data-range="${k}" min="0" max="100" value="${v[k]}"></div>`+item(v[k]+'%',928,y,119,62,'txt perf','font-size:31px;color:#156859',`data-amount="${k}"`);
}
function pref(id){
 let sel=['audio','visual','resources'].indexOf(id);
 let base=art('Jade_Landscape')+pic('Jade_Stones',65,43,75,75)+tLeft('游戏设置',143,37,238,86,40)+closeAt(1036,43,'dismissPref')+pic('Jade_Rule',66,127,1028,31)+pic('Jade_Rule',66,692,1028,31);
 let tabs=['声音与通用','画面与特效','资源与更新'].slice(0,platform===1?2:3);
 let size=platform===1?247:204;
 base+=picks('prefs',tabs,sel,969-size*tabs.length,48,size*tabs.length,66);
 let b='',desc='',cancel='';
 if(id==='audio'){
  b+=item('',63,181,1034,233,'line')+audioSlider('music','Jade_Music','背景音乐',209)+line(86,295,979)+audioSlider('sound','Jade_Speaker','游戏音效',323);
  b+=item('',63,439,1034,100,'line')+pic('Jade_Mute',87,460,58,58)+tLeft('音乐静音',164,455,237,73,30)+toggle('mute',405,458,'音乐静音')+pic('Jade_Replay',591,460,58,58)+tLeft('重播剧情',674,455,243,73,30)+toggle('replay',951,458,'重播剧情');
  if(platform===0)b+=item('',63,563,1034,105,'line')+pic('Jade_Monitor',86,583,60,60)+tLeft('显示模式',164,575,210,77,31)+picks('mode',['窗口模式','无边框全屏'],v.mode,519,581,540,68);
  else b+=text('音量即时响应，关闭时保存设置',80,566,1000,104,28,'#578075');
  desc='音量立即生效，关闭设置时保存';cancel='恢复默认';
 }else if(id==='visual'){
  b+=tLeft('推荐 · 自动',88,170,364,54,28,'#187363')+text('当前效果　清晰度高　·　特效高',452,170,623,54,27,'#436b5b','rightalign');
  ['画面清晰度','特效质量'].forEach((label,i)=>{
   const key=i?'effects':'quality';
   b+=tLeft(label,88,242+97*i,238,70,30)+picks(key,i?['自动','低','中','高']:['自动','流畅','均衡','高清'],v[key],365,242+97*i,698,70);
  });
  let rows=[['dynamic','动态背景','Mountain'],['damage','伤害数字','Number'],['shake','屏幕震动','Shake'],['flash','技能闪光','Star'],['vsync','垂直同步','Sync']];
  if(platform!==0)rows.pop();
  rows.forEach(([k,label,icon],i)=>{
   let x=66+i%2*534,y=438+Math.floor(i/2)*85;
   b+=item('',x,y,493,76,'line')+pic('Jade_'+icon,x+18,y+9,58,58)+tLeft(label,x+103,y,227,76,29)+toggle(k,x+358,y+7,label);
  });
  desc='设备保护仅限制实际效果';cancel='恢复自动';
 }else{
  b+=picks('resources',['玩法资源','远征章节'],v.resources,83,175,519,68)+btn('version','版本更新',746,173,310,69,'vanilla small','restart');
  const items=v.resources?['第二章 · 青藤村','第三章 · 镜湖','第四章 · 迷雾沼泽','第五章 · 寒星原','第六章 · 神殿']:['无尽圣坛','玩家对战','与鸦鸦的点滴','小屋讲解'];
  b+=scroll(items.map((z,i)=>hit('download',mini(['Jade_DownloadEndless','Jade_Stones','Jade_DownloadMemories','Jade_DownloadCottage'][i%4],72)+tLeft(z,125,0,507,102,32)+text('下载',786,0,116,104,29,'#1a7764')+pic('Jade_DownloadArrow',916,18,64,64),4,5+i*121,997,102,'slab',z).replace('<span class="face">','<span class="face" style="justify-content:flex-start;padding-left:26px">')).join(''),69,263,1028,399);
  b+=btn('manage','管理资源',71,729,255,63,'subtle small');
  cancel='全部下载';
 }
 b+=btn(id==='resources'?'download':'reset',cancel,802,725,263,66,'green small')+tLeft(desc,83,723,700,69,25,'#467664');
 const contents=actor(b,0,0,1160,816,1,'','tab');
 return dim()+tile(base+contents,380,132,1160,816,'');
}
function updateSheet(id){
 const card=(title,body)=>dim()+tile(text(title,100,38,952,85,46)+closeAt(1042,42)+line(67,149,1018)+body+drag(),384,166,1152,748);
 if(id==='version')return card('版本更新',pic('Jade_Monitor',499,181,154,154)+text('本机版本',266,337,620,77,39)+text(v.version?'明细已准备　·　示例结果':'可手动检查更新',223,417,705,65,31,'#446e64')+btn('checkVer',v.version?'重新检查':'检查更新',389,510,374,89,'green','restart')+btn('history','更新记录',96,628,270,66,'subtle small')+btn(v.version?'history':'-','查看明细',440,628,270,66,'subtle small')+btn('manage','资源维护',786,628,270,66,'subtle small'));
 if(id==='history')return card('更新记录',picks('resourceTab',['更新记录','版本明细','资源维护'],v.resourceTab,120,191,910)+text(['当前版本已可用','公共资源与已安装玩法','资源检查与本机缓存'][v.resourceTab],150,345,852,72,41)+text(['安装完成后，下一次启动生效','保留本地已有的可选内容','操作需要再次确认'][v.resourceTab],110,431,932,66,28,'#57786b')+btn('pick:resourceTab:'+((v.resourceTab+2)%3),'上一页',110,577,236)+btn('confirm',['撤销更新','安装更新','清理历史'][v.resourceTab],389,577,374,80,'green')+btn('pick:resourceTab:'+((v.resourceTab+1)%3),'下一页',807,577,236));
 if(id==='manage'){
  const rows=['公共资源','远征章节','玩家对战','无尽模式','小屋讲解','与鸦鸦的点滴'].map((k,i)=>hit(i===0?'-':'pick:selected:'+i,tLeft(k,42,0,510,102)+text(i===0?'内置':v.selected===i?'已选中':'已安装',675,0,238,102,28,'#196d5f'),5,6+121*i,967,101,'slab '+(i===v.selected?'chosen':''),k)).join('');
  return card('资源管理',scroll(rows,77,178,1000,360)+btn('download','修复',83,599,257)+btn('confirm','清理已选',383,599,309,80,'danger')+btn('download','更新全部',728,599,332,80,'green'));
 }
 if(id==='download'){
  const meter=item('<div class="rail"></div><div class="value" data-meter style="width:0"></div>',109,253,745,24);
  return dim()+tile(pic('Jade_DownloadEndless',99,54,121,121)+tLeft('准备玩法资源',261,61,640,104,45)+text('下载完成后即可进入',78,167,804,63,30)+meter+text('<span data-status>等待确认</span>',84,300,792,48,27,'#4c7a66')+btn('back','取消',112,390,320)+btn('doDownload','开始下载',506,390,339,80,'green','download'),480,273,960,534);
 }
 return popup('清理本地资源','清理后，需要重新下载才能使用。','clear','确认清理','保留',true);
}
function chapters(){
 let s=cover('ChapterPortalPlate')+head('选择','章节')+actor(iconButton('audio','Jade_Gear',0,0,86,86,'设置'),1745,47,86,86,3,'','action');
 for(let i=0;i<6;i++){
  const bg=['Cleared','Cleared','Recommended','Locked','Locked','Locked'][i], on=i===2;
  let row=art('Jade_'+bg)+`<div class="cropBox"><img src="${asset('ChapterPreviews')}" class="chapterImg" alt="" style="left:${-(i%3)*100}%;top:${i<3?0:-100}%;--origin:${(i%3)*33.33+16.666}% ${i<3?25:75}%;${i>2?'filter:saturate(.46) brightness(.8)':''}"></div>`;
  row+=tLeft('第 '+(i+1)+' 章 · '+names[i],36,151,325,42,30,on?'#fffad9':'#1d4b41')+tLeft(on?'推荐挑战':i<2?'已通关 · 重玩':'通关第 '+i+' 章解锁',58,191,302,35,22,on?'#fff2a6':'#547769');
  s+=actor(hit(i>2?'-':'chapter:'+i,row,0,0,418,234,i>2?'locked chapter':'chapter',names[i]),305+i%3*446,276+Math.floor(i/3)*254,418,234,i+1,'','row');
 }
 return s+part('home','返回主界面',806,943,309,78,5,'vanilla','back');
}
function endless(){
 let s=cover('EndlessWheat')+heading('Wheat_Heading_Entry')+actor(closeAt(0,0),1752,69,74,74,2);
 const labels=['远程穿透','燃烧爆炸','稳扎稳打'], h=['重弩守直线，优先补足侧翼','盾战在前，火法守住内侧','分散布防，保留眼位石'];
 const xs=[385,775,1165];
 modes.forEach((n,i)=>{
  const face=art(['EndlessFormationArrow','EndlessFormationFire','EndlessFormationEye'][i])+text(n,0,176,370,65,46)+text(labels[i],0,257,370,52,30,'#835e3b')+(v.formation===i?'<span class="entryRing"></span>':'');
  s+=actor(hit('formation:'+i,face,0,0,370,370,'liftable',n),xs[i],v.formation===i?201:222,370,370,i+1,'','row');
 });
 s+=actor(art('Wheat_Entry_Summary')+pic(['Wheat_Icon_Lineup','Wheat_Icon_Hand','Wheat_Icon_Tips'][0],54,42,119,119)+tLeft('开局棋子　'+['重弩 · 剑士 · 盾战','火法 · 盾战 · 剑士','牧师 · 眼位石 · 盾战'][v.formation],236,13,881,49,29)+tLeft('起手手牌　'+['弩雨','炎环','守眼'][v.formation],236,75,834,52,28)+tLeft('首波打法　'+h[v.formation],236,140,903,51,28),356,652,1208,209,3,'','tab');
 return s+part('resume','继续上局',498,909,425,95,4,'vanilla','restart')+part('loading','开始',1001,909,425,95,4,'green','play');
}
function confirmLayer(id){
 if(id==='quit')return dim()+tile(art('Jade_Dialog_On')+pic('YayaExpression_13',61,9,336,483,'contain')+text('确定要退出游戏吗？',417,118,646,116,44)+btn('back','再玩一会',436,318,295,90,'green')+btn('quitDemo','确认退出',765,318,288,90,'danger'),390,283,1140,514,'');
 if(id==='chapter')return dim()+tile(art('Jade_Dialog')+closeAt(878,33)+text('第 '+(v.chapter+1)+' 章 · '+names[v.chapter],89,57,810,92,47)+text('已有挑战存档，要从哪里开始？',80,191,824,110,34)+btn('back','取消',69,351,231)+btn('restartChapter','重新挑战',346,351,260)+btn('loading','继续挑战',649,351,260,80,'green'),475,280,970,520,'');
 if(id==='resume')return popup('继续上局','读取上次保存的无尽挑战？','loading','继续上局');
 if(id==='lesson')return popup('九路围棋','先和鸦鸦学会第一颗棋子怎么下？','goLesson','开始教学','直接进入');
 if(id==='tech')return popup('决斗操作','下 + 普攻　沉踢（二段踢后）\\n下 + 鸦袭　挑羽（近身或旋踢后）'.replace('\\n','\n'),'skill',v.skill?'使用经典':'启用技巧');
 if(id==='invite')return dim()+tile(art('MatchInvite')+text('对局邀请',80,107,936,70,45)+text('晴川  邀请你下一盘九路围棋',80,200,936,81,36)+btn('back','暂不接受',116,369,382,92)+btn('accept','接受邀请',598,369,382,92,'green'),412,264,1096,552,'');
 if(id==='remove')return popup('移除服务商','将移除这条连接和它保存的模型。','removed','移除','取消',true);
 if(id==='queue'||id==='notice'||id==='boss'){
  const queue=id==='queue',boss=id==='boss';
  return actor(hit(queue?'cancelQueue':'back',text(queue?'匹配中　00:08　　　　取消匹配':boss?'首领已击败　　积分 + 300':'暂时没有发现空闲棋友',0,0,775,103,34,'#fff9e6'),0,0,775,103,'green',queue?'取消匹配':'收起提示'),572,boss?216:87,775,103,0,'','pane');
 }
 return updateSheet(id);
}

function agent(id){
 if(id==='seat'){
  let choices=models.map((label,i)=>hit('selectModel:'+i,tLeft(label,45,0,676,92,32)+(i===v.seats[v.target]?item(ico('check',44),711,9,77,73):''),59,141+i*114,817,92,'slab '+(i===v.seats[v.target]?'chosen':''),label)).join('');
  return dim()+tile(text(['黑方','白方','默认'][v.target]+'模型',105,45,722,66,44)+choices+btn('back','取消',283,629,364,77)+drag(),493,164,934,752);
 }
 let s=west('Library')+(id==='seats'?head('黑白模型','对战'):heading('West_Model_Title'+({agent:2,providers:1,models:3,connection:5}[id])));
 let b=art('West_Panel_1176x756');
 const name=providers[v.provider],icon=(n,x,y)=>pic('West_Model_'+['whale','bridge','flower','home'][n],x,y,95,94,'contain');
 if(id==='agent'){
  b+=pic('West_Model_LibraryHeading',65,42,550,76,'contain')+hit('providers',art('West_Model_Add'),828,39,288,80,'','添加服务商');
  b+=hit('changeDefault',art('West_Model_ActiveBar')+tLeft('当前启用',83,0,163,84,28,'#277764')+tLeft(models[v.seats[2]||0],260,0,512,84,32)+text('切换模型　›',821,0,198,84,27,'#177863'),66,126,1044,88,'','切换模型');
  [0,1].forEach((n,i)=>{
   b+=actor(hit('provider:'+n,art('West_Model_Card')+icon(n,27,34)+tLeft(providers[n],157,22,267,59,34)+tLeft(i?'本机配置':'api.deepseek.com',436,22,405,59,27,'#557b70')+item(i?'查看模型':'✓　'+models[v.seats[2]||0],157,94,i?190:343,50,i?'pill':'ribbon','font-size:24px'),0,0,1048,168,'',providers[n]),64,237+i*188,1048,168,i+1,'','row');
  });
  s+=part('seats','黑白模型对战',1127,934,392,82,3,'green');
 }else if(id==='providers'){
  b+=tLeft('选择连接方式',84,54,760,61,38);
  providers.forEach((name,i)=>{
   b+=hit('configure:'+i,icon(i,22,15)+tLeft(name,149,0,706,119,34)+item(ico('right',38),904,0,76,119),76,145+i*143,1023,119,'slab',name);
  });
 }else if(id==='connection'){
  b+=tLeft('服务商',81,52,265,80)+input('providerName',name,'服务商',366,52,709,'agent')+tLeft('服务地址',81,164,265,80)+input('api','https://api.example','服务地址',366,164,709,'web');
  b+=tLeft('API Key',81,276,225,80)+hit('secret',tLeft('••••••••••••　　演示占位',36,0,665,82,29,'#56766c'),366,276,709,82,'slab','演示密钥');
  b+=btn('advanced',v.advanced?'收起高级设置':'高级设置',80,412,292,67,'subtle small','more');
  b+=v.advanced?picks('protocol',['兼容接口','自定义'],v.protocol||0,410,412,510,67)+tLeft('请求超时　30 秒',422,506,603,68,27):tLeft('密钥框只演示焦点，未接入网络',412,406,667,77,28,'#5c766b');
  b+=btn('verify','验证连接',368,603,306,82)+btn('models','保存并继续',719,603,344,82,'green')+btn('remove','移除',82,603,215,82,'danger');
 }else if(id==='models'){
  b+=input('filter','','搜索模型',76,53,681,'search')+btn('refreshModels','刷新列表',785,51,310,78,'vanilla small','restart');
  let rows=models.map((n,i)=>fixed(hit('mark:'+i,(v.tests[i]?mini('West_Model_DefaultOn',46):mini('West_Model_DefaultOff',46))+`<b>${n}</b>`,6,9,673,88,'subtle',n)+btn('testModel','测试',730,12,232,79,'vanilla small'),4,i*116,968,109,'modelRow')).join('');
  b+=scroll(rows,87,164,1004,346)+btn('connection','编辑连接',93,577,325)+btn('applyModels','保存',731,577,338,80,'green','check');
 }else{
  ['黑方','白方'].forEach((n,i)=>{
   b+=hit('seat:'+i,art('West_Model_Seat')+item('<span class="stone '+(i?'white':'')+'"></span>',142,32,123,97)+text(n,23,143,371,68,36)+text(models[v.seats[i]],12,232,392,64,34,'#166553')+text('切换模型　›',33,343,349,61,27,'#47796e'),80+i*599,87,417,440,'',n);
  });
  b+=btn('swapSeats','',533,266,110,96,'green','swap')+btn('loading','开始对战',620,588,432,88,'green','play')+btn('defaultSeats','恢复默认',116,588,399,88);
 }
 return s+tile(b,372,153,1176,756,'')+part('back','返回',398,931,221,85,4,'vanilla','back');
}
function replayLibrary(){
 let s=cover('DuelReplayArchivePlate')+heading('DuelReplayHeading');
 let rows=Array.from({length:8},(_,i)=>`<div style="position:absolute;${rect(6,5+i*151,1216,134)}" data-a="row" data-i="${Math.min(i+1,4)}">${hit('review',art('DuelReplayRow')+tLeft('鸦鸦　对　'+['星河','镜湖','青藤','白榆'][i%4],185,0,576,134,36)+text('00:'+(51-i*3),821,0,197,134,29,'#68654e'),0,0,1216,134,'','观看回放 '+(i+1))}</div>`).join('');
 s+=v.empty?actor(pic('DuelReplayEmpty',140,0,800,400,'contain')+text('还没有保存的决斗回放',60,427,960,72,42),420,201,1080,552,2):actor(scroll(rows,0,0,1250,651),339,196,1250,651,0,'','surface');
 return s+part('back','返回',492,926,266,88,4,'vanilla','back')+part('empty',v.empty?'查看示例记录':'预览空列表',1090,926,338,88,4);
}
function duel(id){
 const loading=id==='ready';
 let s=cover('DuelAtrium')+heading(loading?'LoadHeading':'DuelTitleLine');
 [0,1].forEach((i)=>{
  const img=art('DuelYaya','contain');
  s+=actor(item(img,0,0,563,652,'',i?'transform:scaleX(-1)':'')+item(i?'晴川　·　等待确认':'棋友　·　鸦鸦',77,624,409,78,'pill','font-size:30px'),161+1032*i,184,559,705,i+1,'',i?'right':'left');
 });
 s+=actor(art('DuelVersus','contain'),770,311,380,300,3,'','heading');
 if(loading)return s+actor(art('DuelLoadTrack')+item('<div data-demo="bar" style="background:#39bca0;border-radius:30px;height:21px;position:absolute;left:0;top:0;width:70%"></div>',64,54,761,21)+text('等待双方就绪',23,97,839,63,31),513,879,888,139,3);
 return s+part('back','取消',75,942,232,77,3)+part('duelOk',v.ready?'等待对方确认':'确认使用鸦鸦',733,904,453,90,3,'green','check')+actor(text('双方使用鸦鸦',0,0,389,72,32),764,676,389,72,2);
}
function book(id){
 const project=id==='project',page=v.openBook;
 let content='';
 if(project){
  content+=pic('AbbeyProjectSignature',243,236,542,406,'contain')+text('围棋大作战',144,682,731,78,54);
  content+=text(page?'一起参与':'项目开源',1010,191,661,92,59)+pic('AbbeyRule',1094,308,499,38,'contain')+
     text(page?'欢迎加入项目交流群':'在 GitHub 上查看 RevGame',1034,406,645,85,31,'#4c7066')+
     btn('@仅演示反馈，未打开外部页面',page?'点击加群':'查看仓库',1096,551,510,81,'green',page?'person':'web')+btn(page?'support':'@复制反馈已演示',page?'支持项目':'复制仓库链接',1096,673,510,81,'vanilla','book');
 }else{
  content+=item(art(['CottageGarden','CottageLiving','CottageBedroomNight'][page%3],'crop'),207,200,620,440,'clip','border:6px solid #f1ce87')+text('与鸦鸦的点滴',149,715,748,78,54,'#1d584c','reading');
  content+=text(['初见 · 小屋','山间的午后','夜色沉静'][page%3],1002,218,707,98,56,'#174d45','reading')+pic('AbbeyRule',1109,344,493,40,'contain')+
    text(['树影落在石阶上，风从林间吹来。\\n那天，我们第一次见面。','翻开旧相册，阳光还在。','灯火映在窗上。'][page%3].replace('\\n','\n'),1044,440,647,160,31,'#47695e','reading');
  content+=pic('AbbeyQuill',1322,631,210,190,'contain');
 }
 const pages=project?1:2;
 let s=cover('ReadingRoom')+actor(art(project?'ProjectPaper':'OpenBook')+`<div data-spread>${content}</div><div class="dragzone" data-turn></div>`,0,0,1920,1080,0,'','paper');
 s+=actor(art(project?'ProjectFront':'BookCover')+text(project?'项目开源':'与鸦鸦的点滴',627,652,670,111,46),0,0,1920,1080,0,'','cover');
 for(let i=0;i<4;i++)s+=`<div class="leaf" data-a="leaf" data-i="${i}"></div>`;
 s+=actor(btn(page===0?'-':'prevPage','上一页',0,0,239,76,'vanilla small','left')+btn('back','合上书',393,0,240,76,'green small','book')+btn(page===pages?'-':'nextPage','下一页',786,0,239,76,'vanilla small','right'),448,943,1026,76,1,'','action');
 return s;
}
function story(id){
 const gal=id==='gal',tutorial=id==='tutorial',p=v.step%3;
 const lines=tutorial?['先认识一下棋盘。','观察交叉点，再试着落子。','准备好了就开始吧。']:['旅途辛苦了，欢迎来到我的小屋。','今天的风很轻，要去湖边走走吗？','下一站，就从这里出发吧。'];
 let s=cover(gal?'CottageLiving':tutorial?'ChapterPortalPlate':'CottageGarden');
 s+=actor(art(gal?'GalYaya_06':'YayaExpression_04','contain'),tutorial?201:151,27,745,1012,1,'','figure');
 const b=pic('JourneyCard',0,0,1149,352)+tLeft('鸦鸦',75,40,465,67,40,'#196657')+tLeft('<span data-phrase>'+lines[p]+'</span>',75,136,1012,103,35)+text('继续　›',812,257,257,66,28,'#558275');
 s+=actor(hit('advance',b,0,0,1149,352,'','对白，点击继续'),663,648,1149,352,2,'','dialogue');
 if(gal)s+=part('journal','记录',1306,61,212,76,2,'vanilla small','book');
 return s+part('skip','跳过',1568,61,212,76,3,'vanilla small','right');
}

function cottage(id){
 if(id==='cottage'){
  let s=cover('Bg0')+actor(art('JourneyCover'),450,60,1020,884,0,'','content');
  return s+part('home','返回',91,937,237,81,2,'vanilla','back')+part('read','开始阅读',644,927,298,88,2,'green','book')+part('index','讲解目录',987,927,299,88,3,'vanilla','list');
 }
 if(id==='read'){
  let s=cover('Bg'+(v.section%4));
  if(v.prose)return s+actor(hit('bare','',0,0,1920,1080,'','轻触恢复阅读'),0,0,1920,1080);
  s+=actor(hit('zoom',art('Board0'+(v.section%7),'contain'),0,0,1120,539,'','放大讲板'),397,98,1120,539,0);
  s+=actor(pic('Talk',0,0,1160,370)+tLeft('鸦鸦',61,32,213,74,34,'#fffbe4')+tLeft(['一颗棋子怎样从手指来到屏幕上？','接下来，看看工具之间怎样分工。','屏幕上每一帧都需要完成这些工作。','点一下讲板，可以放大看细节。'][v.section%4],62,113,1063,92,33)+btn('bare','纯背景',59,242,203,67,'subtle small')+btn('auto',v.auto?'暂停阅读':'自动阅读',284,242,216,67,'subtle small')+btn('note','笔记',520,242,172,67,'subtle small')+btn(v.section===6?'end':'quiz',v.section===6?'看结尾':'小问答',759,241,340,69,'green small'),404,674,1160,370,2,'','dialogue');
  return s+part('back','返回',82,64,207,77,2,'vanilla small','back')+part('index','目录',1630,64,199,77,2,'vanilla small','list')+part(v.section?'readPrev':'-','上一页',94,879,243,85,3)+part(v.section===6?'end':'readNext','下一页',1591,879,243,85,3);
 }
 if(id==='zoom')return dim()+actor(hit('back',art('Board0'+(v.section%7),'contain'),0,0,1728,852,'','收回讲板'),96,124,1728,852,0,'','pane');
 if(id==='quiz')return dim()+tile(text('小问答',125,49,813,77,44)+text('哪些工作交给 GPU 完成？',80,156,902,76,38)+picks('answers',['绘制画面','保存存档'],v.answers,96,280,868,97)+text(v.explain?(v.answers?'再试一次，留意讲板中的箭头。':'答对了，GPU 负责绘制画面。'):'选好后点击确认',96,408,868,67,30,'#326956')+btn('back','返回',144,532,306)+btn(v.explain&&!v.answers?'readNext':'explain',v.explain&&!v.answers?'继续':'确认',589,532,340,83,'green'),429,204,1062,672);
 if(id==='end')return dim()+tile(text('一颗棋子的旅程',72,69,986,91,52)+text('感谢你听到这里。',107,197,916,88,33)+btn('@仅演示反馈，未打开仓库','查看仓库',75,351,303,88)+btn('@已展示复制反馈','复制链接',417,351,291,88)+btn('@已展示加群反馈','点击加群',746,351,300,88,'green')+btn('home','回到大厅',384,510,350,82,'subtle'),397,210,1126,660);
 const journal=id==='journal';
 let list=journal?['欢迎来到小屋。','今天的风很轻。','要去湖边走走吗？']:['一颗棋子谁来管？','为什么选这套工具？','点了就能跑了吗？','奖励位置放哪儿？','明明跑得快，怎么还卡？','卡在哪一步？','每一关都该调低画质吗？'];
 let c=drag()+text(journal?'剧情记录':v.note?'随手笔记':'讲解目录',72,64,875,80,45)+closeAt(902,47);
 if(!journal&&v.note)c+=text('点一下棋子，先确定落点。\\n再把棋盘状态交给画面。'.replace('\\n','\n'),137,245,755,203,36,'#276454','reading');
 else c+=scroll(list.map((s,i)=>hit(journal?'back':'lessonPage:'+i,tLeft((i+1).toString().padStart(2,'0'),45,0,116,96,27,'#498b73')+tLeft(s,132,0,674,96,29)+item(ico('right',32),780,12,70,70),5,8+i*113,881,96,'slab',s)).join(''),58,180,925,465);
 if(!journal)c+=btn('changeNote',v.note?'查看目录':'查看笔记',313,678,395,76,'green');
 else c+=btn('back','继续阅读',313,677,395,76,'green');
 return dim()+tile(c,445,128,1030,824);
}

// 交界面板只表现局后、回放与遮挡。棋局只做静态参照。
function boardSample(){
 return cover('PvpInkLandscape')+item(art('PvpInkBoard'),536,79,848,848)+`<div class="board" style="${rect(574,118,772,772)}">`+[[2,3],[4,4],[8,3],[3,2],[4,3],[7,4],[7,8],[6,6],[2,7],[3,8],[7,6],[4,6],[8,6],[7,7]].slice(0,6+v.rewind).map(([x,y],i)=>`<span class="stone ${i%2?'white':''}" style="grid-column:${x};grid-row:${y}"></span>`).join('')+'</div>';
}
function endings(id){
 const go=id==='goResult',duel=id==='duelResult',survival=id==='survival';
 if(id==='score')return boardSample()+popup('确认数子','双方确认后结算本局。','goResult','确认数子','恢复对局');
 if(id==='review'){
  const ui=btn('back','退出复盘',0,0,256,81,'vanilla','back')+btn(v.rewind>0?'rewind':'-','上一手',318,0,230,81,'vanilla','left')+text('第 '+(v.rewind+6)+' 手',576,1,214,78,35,'#fffce1')+btn(v.rewind===8?'-':'forward','下一手',821,0,230,81,'vanilla','right')+btn('playRecord',v.playRecord?'暂停':'播放',1098,0,226,80,'green',v.playRecord?'pause':'play');
  return boardSample()+`<div class="shade place" style="${rect(0,810,1920,270)}"></div>`+actor(ui,297,959,1326,81,0,'','pane');
 }
 if(id==='reward'){
  let s=cover('ChapterPortalPlate')+dim()+head('选择','章末奖励');
  ['开局棋子','额外手牌','眼位石'].forEach((label,i)=>{
   s+=actor(hit('reward:'+i,item(art('ChapterRewardIcons'),84,65,223,223,'rewardIcon r'+i)+text(label,0,333,391,89,44)+text('点击领取',0,450,391,78,28,'#43806b'),0,0,391,589,'slab '+(v.reward===i?'chosen':''),label),311+i*455,227,391,589,i+1,'','row');
  });
  return s+actor(text('选择一份奖励，继续下一章',0,0,930,73,34,'#fffbdd'),495,887,930,73,3,'','action');
 }
 if(go){
  let b=art('West_Model_MatchResult_Result_Panel')+pic('West_Model_MatchResult_Title_Black',142,123,238,108,'contain');
  ['黑方　 43.5 目','白方　 37.5 目'].forEach((z,i)=>{b+=pic(i?'West_Model_MatchResult_Score_Normal':'West_Model_MatchResult_Score_Winner',42,256+139*i,445,121)+text(z,80,265+139*i,365,101,34,'#254a42')});
  b+=btn('review','逐手复盘',57,562,414,83,'green','restart')+btn('duel','决斗',57,688,194,73,'vanilla small')+btn('pvp','返回',271,688,198,73,'vanilla small');
  return boardSample()+dim()+tile(b,694,97,530,893,'');
 }
 let bg=duel?'FeatherHall':survival?'EndlessWheat':'ChapterPortalPlate';
 let b=text(duel?'决斗胜利':survival?'挑战结束':'远征结算',63,66,908,101,62,'#fff1ba')+line(96,192,840)+text(duel?'鸦鸦':survival?'守住了 12 波':'第三章 · 镜湖',151,242,731,78,42,'#f6d794')+actor(text(duel?'胜利':survival?'1,680 分':'挑战完成',0,0,704,119,68,'#fff9dc'),166,323,704,119,2,'','heading');
 b+=btn(duel?'saveReplay':survival?'endless':'chapters',duel?(v.saved?'已保存':'保存决斗回放'):'再试一次',280,489,474,84,'green');
 b+=btn('home','返回大厅',117,619,364)+btn(duel?'replays':survival?'confirm':'reward',duel?'回放库':survival?'保存战绩':'继续',550,619,364);
 return cover(bg)+dim()+(duel?actor(art('DuelVictoryArt','contain'),103,94,703,952,1,'','figure'):'')+tile(b,duel?814:444,149,1032,782,'warm');
}
function gate(id){
 if(id==='startup')return `<div class="stageBack" data-a="back" style="background:#102f32"></div>`+tile(text('启动未完成',76,94,954,86,50)+text('当前本地版本暂时无法打开。',76,214,954,76,33)+btn('@已展示复制反馈','复制错误',101,379,395)+btn('home','返回',583,379,395,80,'green'),406,249,1108,582);
 const failure=id==='failure';
 return cover('RiverScene')+item(' ',0,0,1920,1080,'shade')+actor(pic('KamchatkaTitle',0,0,540,184),690,46,540,184,0,'','heading')+
   actor(pic('LoadingProgressTrack',0,0,920,126)+item(art('LoadingProgressFill'),80,50,760,26,'','clip-path:inset(0 38% 0 0)','data-demo="fill"')+item(art('LoadingProgressStone'),28,19,104,88,'','transform:translateX(471.2px)','data-demo="stone"')+text(failure?'加载暂时中断，请返回后重试。':'正在穿越迷雾…　<span class="goldtext" data-demo="label">✦　62%</span>',-120,95,1160,72,35,'#fff8dd'),500,850,920,175,1,'','action')+(failure?part('home','返回大厅',760,707,400,91,1,'green'):'');
}
function paintScene(id){
 switch(id){
  case 'home':return home();
  case 'pvp':return pvp();
  case 'server':case 'lan':return connect(id==='lan');
  case 'theme':return theme();
  case 'audio':case 'visual':case 'resources':return pref(id);
  case 'chapters':return chapters();
  case 'endless':return endless();
  case 'agent':case 'connection':case 'providers':case 'seats':case 'seat':case 'models':return agent(id);
  case 'replays':return replayLibrary();
  case 'duel':case 'ready':return duel(id);
  case 'memories':case 'project':return book(id);
  case 'support':return dim()+tile(text('支持项目',52,25,772,94,47)+pic('AbbeyProjectSignature',277,148,332,236,'contain')+text('赞助浮层 · 交互示意',76,388,724,64,26,'#587b6d')+btn('back','关闭',platform===2?80:280,501,314,81)+(platform===2?btn('@跳转仅作演示','前往微信',460,501,334,81,'green'):''),520,210,880,651);
  case 'story':case 'gal':case 'tutorial':return story(id);
  case 'cottage':case 'read':case 'journal':case 'index':case 'zoom':case 'quiz':case 'end':return cottage(id);
  case 'loading':case 'failure':case 'startup':return gate(id);
  case 'transfer':return popup('保留已有存档？','下一章已有挑战存档。继续后将替换原来的进度。','loading','继续挑战','取消',true);
  case 'skip':return popup('跳过这段剧情？','取消后继续阅读当前对白。','home','跳过');
  case 'goLesson':return boardSample()+actor(art('YayaExpression_04','contain'),8,228,461,795,1,'','figure')+tile(text('围棋教学',48,68,349,78,47)+text('轻点棋盘交叉点，\n尝试落下第一颗棋子。',32,195,373,146,32)+btn('@已演示重练反馈','重练',76,412,281,80,'green'),1419,241,448,561)+back('pvp','退出教学');
  case 'score':case 'goResult':case 'duelResult':case 'settle':case 'survival':case 'review':case 'reward':return endings(id);
  default:return confirmLayer(id);
 }
}
