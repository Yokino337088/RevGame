// 三端共享同一条虚拟输入时间线，按真实设计单位取样。白圈表示接触，箭头表示鼠标。
const pointerArt=`<svg width="32" height="42" viewBox="0 0 32 42" aria-hidden="true"><path d="M2 2L29 23L17 24L24 36L17 40L11 27L2 35Z" fill="#173534" stroke="white" stroke-width="2.5" stroke-linejoin="round"/></svg>`;
let compareAt=0,compareSince=0,compareRate=.5,comparison=0;
const deviceNotes=[
 '指针靠近时轻抬，按下后保持，松开只回弹一次。',
 '悬停描边，按下浅收，回稳更快。触屏访问时取消悬停。',
 '按下才响应。指腹下的按钮轻沉，松开后柔和回稳。'
];
$('compareViews').innerHTML=platforms.map((p,i)=>`<section class="compareCell">
 <h3><span>${ico(p.icon,19)}${p.name}</span><small>松手 ${p.up} ms</small></h3>
 <div class="mini"><img class="still" src="${asset('West_BG_Castle')}" alt=""><div class="tint"></div>
 <div class="miniCard"><img src="${asset('Jade_Landscape')}" alt=""><div class="cardTitle">画面与特效</div>
 <div class="mk"><span>动态背景</span><div class="sw"><i></i></div></div>
 <div class="probe"><img src="${asset('West_Button_green_366')}" alt=""><b>恢复自动</b></div>
 </div><div class="cursor ${i===2?'finger':''}">${i!==2?pointerArt:''}</div></div>
 <p>${deviceNotes[i]}</p></section>`).join('');
function compareSample(ms){
 compareAt=cap(ms,0,3600);
 $('duoRange').value=compareAt;
 $('duoNow').textContent=Math.round(compareAt)+' ms';
 const tracks=[...$('compareViews').children];
 tracks.forEach((track,i)=>{
    const p=platforms[i],m=i===2,w=i===1;
    const box=track.querySelector('.miniCard'),mask=track.querySelector('.tint'),cursor=track.querySelector('.cursor'),button=track.querySelector('.probe');
    const pill=track.querySelector('.sw');
    const t=compareAt;
    const portion=(start,d,mode='opacity')=>value(cap((t-start)/d),0,1,0,reduced?'opacity':mode,p.z);
    const enter=portion(150,reduced?120:rules.dialog[3][2*i],'spring');
    const leave=portion(2940,reduced?90:rules.dialog[3][2*i+1],'exit');
    const q=enter*(1-leave), alpha=portion(150,reduced?120:rules.dialog[3][2*i]/1.7)*(1-portion(2940,reduced?90:rules.dialog[3][2*i+1]));
    box.style.opacity=alpha;mask.style.opacity=portion(150,165)*(1-portion(2940,180));
    box.style.transform=reduced?'none':`translate(${m||w?0:(1-q)*2.5}%,${(1-q)*(m?9.8:w?1.96:2.7)}%) scale(${1-(1-q)*(m?.08:w?.023:.055)})`;
    const select=portion(995,p.up,'spring');
    pill.firstElementChild.style.transform=`translateX(${101*select}%)`;
    pill.style.background=t>=995?'#157b68':'#b7cdb8';
    const move=portion(1250,465);
    const a=portion(635,240),down=portion(1775,p.down,'opacity'), release=portion(2110,p.up,'spring');
    const over=(m?0:portion(1570,130))*(1-portion(2425,135));
    const held=down*(1-release), lift=over*(1-held);
    button.style.transform=reduced?'none':`translateY(${3*held-(w?0:3.6*lift)}%) scale(${1+(p.hover-1)*lift+(p.press-1)*held})`;
    button.style.setProperty('--brightness',over*(w?.95:.32));
    const contact=portion(893,65)*(1-portion(999,125))+down*(1-portion(2110,95));
    cursor.style.top=`${(46-5*a)+move*26-(m?8:1)}%`;
    cursor.style.left=`${86-14*a-move*14-(m?6:0)}%`;
    cursor.style.opacity=m?cap(contact):portion(606,149)*(1-portion(2420,217));
    cursor.style.transform=`scale(${1-(m?.15:.089)*contact})`;
 });
 $('stepRead').textContent=['弹窗就位','点按开关','靠近主按钮','按住不松手','松开并回稳','弹窗关闭'][[630,1175,1775,2110,2940].filter(x=>compareAt>=x).length];
}
function haltCompare(){
 cancelAnimationFrame(comparison);comparison=0;
 $('duoPlay').innerHTML=ico('play',15)+(compareAt>=3600?'重播':'播放');
}
function playCompare(){
 if(comparison){haltCompare();return}
 if(compareAt>=3600)compareAt=0;
 compareSince=performance.now()-compareAt/compareRate;
 $('duoPlay').innerHTML=ico('pause',15)+'暂停';
 function tick(ms){
  compareSample((ms-compareSince)*compareRate);
  if(compareAt>=3600)haltCompare();else comparison=requestAnimationFrame(tick);
 }
 comparison=requestAnimationFrame(tick);
}
$('compare').onclick=()=>{
 cancelPress();stopCycle();$('cycle').dataset.active='';
 $('comparePanel').showModal();
 compareSample(reduced?885:0);haltCompare();
 if(!reduced)playCompare();
};
$('quitCompare').innerHTML=ico('close');
$('quitCompare').onclick=()=>$('comparePanel').close();
$('comparePanel').onclose=haltCompare;
$('duoPlay').onclick=playCompare;
$('duoRate').onclick=()=>{
 const playing=!!comparison;
 haltCompare();compareRate=compareRate===.5?.25:compareRate===.25?1:.5;
 $('duoRate').textContent=compareRate+'×';
 if(playing)playCompare();
};
$('duoRange').oninput=e=>{haltCompare();compareSample(Number(e.target.value))};
document.addEventListener('visibilitychange',()=>{if(document.hidden)haltCompare()});
