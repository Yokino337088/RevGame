// 每项对应一个可以单独打开和关闭的样张。冒号后的名称为同一宿主里的可见状态。
const groups=[
 ['大厅与偏好','lobby',[
  ['home','游戏大厅','hall','', 'HomePanel','悬停或按住右侧入口，再试着从设置返回。'],
  ['audio','声音与通用','dialog','home','AudioSettingsPart','拖动音量，试试静音和切页。面板关闭时只保存一次。'],
  ['visual','画面与特效','tabs','audio','AudioSettingsPart.Visuals','连续切换画面档位。选中底板从当前位置追向新档。'],
  ['resources','资源与更新','tabs','audio','AudioSettingsPart.Downloads','切换玩法与章节，点开版本页。这里演示原生端的 Lite 布局。','native'],
  ['manage','管理已安装资源','list','resources','GameDownloads','滚动分组和切换选择，清理会先要求确认。','native'],
  ['version','版本更新','sheet','resources','GameDownloads · 版本概览','先点检查，再看明细。进入页面本身不触发检查。','native'],
  ['history','明细与记录','list','version','GameDownloads · 明细 / 维护 / 记录','切换记录或明细页。页码先确定，列表再换入。','native'],
  ['download','玩法与章节下载','dialog','home','GameDownloads / GameMessageBoxPanel','点下载，观察确定、进度、完成三个状态。演示不写入资源。','native'],
  ['confirm','二次确认','dialog','manage','GameMessageBoxPanel / GameConfirmation','试试取消。确认前后保留遮罩，动作只提交一次。','native'],
  ['quit','退出确认','dialog','home','HomePanel.QuitLayout / GameMessageBoxPanel','点取消，观察人物与卡片一同收回。退出仅作预览。']
 ]],
 ['远征与无尽','mountain',[
  ['chapters','选择章节','grid','home','LevelSelectPanel / ChapterPreviewHover','滑过章卡，再点推荐章节。锁定卡保留静态说明。'],
  ['chapter','章节确认','dialog','chapters','GameMessageBoxPanel.Chapter','选择开始挑战或返回，退出时保留原来的选章位置。'],
  ['endless','无尽圣坛','grid','home','EndlessEntryPanel / CardFoilInteraction','连选三套阵容。底框接续移动，卡面保留独立倾斜。'],
  ['resume','继续上局','dialog','endless','EndlessEntryPanel / GameConfirmation','关闭确认框后回到刚才选中的阵容。']
 ]],
 ['玩家对战','stones',[
  ['pvp','玩家对战','page','home','PvpEntryPanel','点局域网或 Agent 设置。点左上角体验二次确认。'],
  ['lesson','首次教学选择','dialog','pvp','PvpEntryPanel: tutorialChoice','从教学和直接进入之间选择，旧菜单不接收穿透点击。'],
  ['goLesson','围棋教学提示','talk','lesson','PvpPanel.Tutorial','查看提示与重练反馈。棋盘只作为参照，不在样张里判定落子。'],
  ['tech','决斗操作','dialog','pvp','PvpEntryPanel: duelControls','确认后再更换左上角文案。取消保持原方案。'],
  ['theme','对战背景选择','pop','pvp','PvpThemePicker','选一张棋盘主题。只更新下局选中标记，菜单风景留在原位。'],
  ['server','自定义服务器','page','pvp','PvpServerPanel','点输入框或切换模式。点连接后才可体验匹配。'],
  ['lan','局域网联机','page','pvp','PvpLanPanel','搜索设备，滚动列表，再点空闲棋友。忙碌行不接受邀请。'],
  ['queue','等待匹配','float','server','PvpPanel / PvpServerPanel · 匹配','排队时间只更新数字。取消时马上恢复入口。'],
  ['invite','邀请与应答','dialog','lan','PvpPanel: invite / HomePanel: lanInvite','试试暂不接受。邀请过期时应撤销旧应答。'],
  ['notice','联网提示','float','lan','PvpNoticePanel','重复提示只换文字并重新计时。点提示可提前收起。'],
  ['replays','决斗回放库','list','pvp','DuelReplayLibraryPart','滚动战报，选择一场回放，对比有记录与空列表。'],
  ['duel','决斗选角','duet','pvp','DuelSelectPanel','确认本席鸦鸦。左右席位从两侧进入，倒计时不随补间变化。'],
  ['ready','决斗加载','cover','duel','DuelLoadingPanel','观察双席位和就绪标识。进度条按加载量单向推进。']
 ]],
 ['Agent 与模型','agent',[
  ['agent','我的模型库','page','pvp','PvpAgentSettingsPanel: Library','点管理或添加服务商，试试黑白模型对战。'],
  ['providers','添加服务商','route','agent','PvpAgentSettingsPanel: Providers','选择一个预设，进入连接页。返回后仍能找到上次选择。'],
  ['connection','配置与编辑连接','route','providers','PvpAgentSettingsPanel: Connection','打开高级项或验证连接。密钥框仅作演示，请勿输入真实凭据。'],
  ['models','选择与测试模型','list','agent','PvpAgentSettingsPanel: Models','搜索并勾选模型，点测试。状态在原行反馈。'],
  ['seats','黑白模型对战','route','agent','PvpAgentSettingsPanel: Seats','分别选黑方和白方，席位之间不共享临时勾选。'],
  ['seat','席位与默认模型','sheet','seats','PvpAgentSettingsPanel: SeatOptions','切换候选模型，确认后再落到指定席位。'],
  ['remove','移除服务商','dialog','connection','PvpAgentSettingsPanel / GameConfirmation','取消会保留表单。移除操作只在本次演示中反馈。']
 ]],
 ['故事与书阁','book',[
  ['memories','与鸦鸦的点滴','book','home','YayaMemoryBookPanel / GameBookOpening','拖动页角或点击下一页。翻过 32% 才提交，松早了会回弹。'],
  ['project','项目开源','book','home','ProjectOpenSourcePanel / GameBookOpening','翻页后点支持入口。复制与外部跳转只模拟反馈。'],
  ['support','支持与二维码','pop','project','ProjectOpenSourcePanel · 赞助层','点击关闭返回书页。移动端演示 Android 专属动作。'],
  ['story','章节对白','talk','home','StoryPanel / StoryView','点对白补齐文字，再点换句。头像和对话框分开进场。'],
  ['gal','序章与小屋剧情','talk','home','RevGalPanel / GalStoryPlayback','点对话区推进，展开记录或点击跳过。'],
  ['skip','跳过确认','dialog','story','StoryView / GameConfirmation','撤销返回原句，确认才结束阅读。'],
  ['journal','剧情记录与选择','sheet','gal','RevGalPanel · 记录与操作','滑动记录时取消行点击。返回时人物位置不变。'],
  ['tutorial','教学提示','talk','home','TutorialPanel / PvpEntryPanel','点继续查看下一条提示，教学目标保持在原位置。'],
  ['cottage','小屋讲解','page','home','CottageReader: home','选择继续阅读或查看目录。小屋场景与文字分层。'],
  ['read','阅读与讲板','talk','cottage','CottageReader: read / bare','点讲板放大，试试隐藏文字和自动阅读。'],
  ['index','目录与批注','sheet','read','CottageReader: index / note','选择条目或展开批注，收起后回到阅读页。'],
  ['zoom','讲板放大','dialog','read','CottageReader: zoom','点击讲板细节或关闭，回到原讲板。'],
  ['quiz','选答与解析','pop','read','CottageReader: quiz / explain','换一个选项再确认，解析只替换卡片内容。'],
  ['end','小屋结尾','dialog','read','CottageReader: end','复制仓库链接与点击加群只演示状态，不操作剪贴板。']
 ]],
 ['交接与局后','cup',[
  ['loading','晴川加载','cover','home','LoadingPanel','保留即时遮挡和 350 ms 揭幕。样张进度为模拟，场景图为静帧。'],
  ['failure','加载失败返回','cover','loading','LoadingPanel: btnReturn','失败信息保持静止，点返回大厅解除遮挡。'],
  ['startup','启动失败与恢复','system','home','GameStartupGuard','仅模拟本地启动失败。提示立即可读，重试不重复弹入。','native'],
  ['boss','击败首领','banner','chapters','BossVictoryPanel','胜利横幅独立收起，积分不做过冲。'],
  ['reward','章末三选一','grid','boss','RewardPanel','轻点一张奖励示意领取。若有存档冲突，先弹确认。'],
  ['transfer','存档冲突确认','dialog','reward','GameFlow.CampaignCheckpoint / GameConfirmation','出现存档冲突时先确认。确认前不发放奖励。'],
  ['settle','远征结算','result','chapters','SettlePanel','试试重试或回到大厅。分数目标固定，操作区独立进入。'],
  ['survival','无尽结算','result','endless','EndlessHudPanel: end','成绩先显示，纪录标记后到。退出时先锁按钮。'],
  ['score','数子与结果','dialog','pvp','PvpPanel: scoring / result','数子确认进入终局，恢复对局只演示收起。'],
  ['goResult','围棋终局','result','pvp','PvpPanel: result / defeat','选择复盘或决斗，胜负和棋色不在动画中互换。'],
  ['review','复盘与回放','panel','goResult','PvpPanel · 逐手复盘 / DuelHudPanel · 回放','逐手切换、暂停或退出演示，画面不叠加第二次开场。'],
  ['duelResult','决斗终局','result','duel','DuelHudPanel · 终局与保存','点击保存，观察按钮在原位反馈，返回时不再播放胜利动作。']
 ]]
];
// 进入与关闭的最长时长包含末项延迟，单位 ms。顺序依次为 Windows、WebGL、手机。
const rules={
 hall:['大厅入口','标题先稳住，右排从上到下跟进','入口先收，背景保留至下一页覆盖',[382,182,274,138,426,216]],
 page:['整页导航','背景交叠，标题、主内容和底栏错开','按来路退回，旧页焦点最后恢复',[348,202,250,154,398,232]],
 grid:['选择卡组','同排短错峰，最高延迟封顶','卡组一起收起，选中记号不单飞',[382,192,266,150,428,236]],
 dialog:['确认弹窗','遮罩先接管输入，卡片轻弹到位','卡片先离场，最后一帧再撤遮罩',[302,165,224,136,365,212]],
 sheet:['浮层与抽屉','标题和抓手随面板进入，内容后到','从当前位置收回，拖拽取消则回稳',[326,180,238,144,408,228]],
 pop:['局部浮层','以触发处为起点打开，保留原页','向触发处合拢，恢复可见焦点',[264,149,196,120,320,184]],
 route:['页内前进','底板与标题分开，内容沿阅读方向换入','向原页反向交接，不重播宿主',[280,172,212,130,346,202]],
 tabs:['页签切换','固定宿主，只换内容和选中底板','页签接回原页，不重弹容器',[216,164,166,126,270,195]],
 list:['列表','可见行按稳定顺序短错峰进入','停止惯性，列表与底板同步收起',[346,180,236,132,386,203]],
 duet:['双席就位','双侧错开进入，中间标志后到','双方等时离开，不占用倒计时',[370,195,264,145,410,226]],
 book:['书本开合','保留四页开书与纸张明暗','按原进度合书，封面再淡出 280 ms',[910,1190,910,1190,910,1190]],
 talk:['对白与阅读','人物、对白与翻句控件依次就位','保留当前文字，整组轻退',[311,170,224,135,366,196]],
 banner:['过场横幅','只露出内容，数值单调变化','整体向上淡出，跳过立即复位',[268,160,200,120,315,190]],
 float:['轻提示','小幅靠近，文字马上可读','原位淡去，不移动下方布局',[198,138,155,112,235,156]],
 cover:['加载遮挡','首帧完全覆盖，内部标记再显露','业务就绪后单调淡出，不露底闪烁',[180,350,145,350,210,350]],
 result:['局后结算','结果、成绩、行动分三拍出现','先锁定结果动作，再收回整卡',[410,204,290,158,450,245]],
 panel:['复盘工具','保留画面，工具条从边缘贴合','工具条沿下沿退回',[246,149,190,122,302,185]],
 system:['启动兜底','即显，不依赖补间与游戏素材','按启动宿主结果直接收起',[0,0,0,0,0,0]]
};
const platforms=[
 {name:'Windows',icon:'win',label:'鼠标与键盘',z:.715,travel:1,hover:1.019,press:.966,down:74,up:258,stagger:23,description:'跟随指针小幅抬起，焦点单独描边。面板从触发方向靠近，松手有短回弹。'},
 {name:'WebGL',icon:'web',label:'浏览器',z:.825,travel:.62,hover:1,press:.979,down:68,up:188,stagger:13,description:'移入只亮边缘与箭头，键盘焦点可见。缩短位移、减少错峰，触屏浏览时取消悬停。'},
 {name:'手机',icon:'phone',label:'直接触摸',z:.64,travel:1.28,hover:1,press:.949,down:83,up:319,stagger:29,description:'触点附近先下沉，抬手后弹回。横向翻页与纵向滚动抢占点击，有抓手的浮层允许下拉。'}
];
const pages=groups.flatMap(([group,icon,items])=>items.map(([id,title,type,parent,owner,tip,only])=>({id,title,type,parent,owner,tip,only,group,icon})));
const byID=Object.fromEntries(pages.map(p=>[p.id,p]));
