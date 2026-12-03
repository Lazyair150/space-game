/* ==========================================================================
   游戏内图鉴：docs/WORLD.md 的投影。
   规则：新增玩家可见概念 → 先在 docs/WORLD.md 加行 → 再在这里加条目。
   ========================================================================== */

export const CODEX_CATEGORIES = ['任务', '世界', '舰船', '资源', '地砖', '敌人', '战术'];

export const MISSION = {
  title: 'B-7 货舱 · 曙光号',
  lines: [
    '三台维护机把货舱当成“未固定货物”处理，工程组进不来。清空它们，让反应堆重启。',
    '主目标：摧毁 3 台维护机　｜　失败：母舰解体',
    '提示：红格是下回合的火力，走开就落空；G 键戒备可以硬吃一轮。'
  ]
};

export const CODEX = [
  {
    id: 'mission.b7',
    name: '任务：清空 B-7',
    category: '任务',
    tagline: '摧毁三台维护机，让工程组重启反应堆。',
    body: '曙光号是舰队的补给节点。B-7 是唯一还能隔离的货舱，工程组必须等它清空才能进入。',
    why: '反应堆过热停摆，其他舱段已经失压。',
    tactic: '胜利条件；HUD 右侧任务计数 0/3。',
    tell: '右侧任务卡；装载弹窗简报。'
  },
  {
    id: 'world.mutiny',
    name: '维护机叛变',
    category: '世界',
    tagline: '固定协议把“移动”误判为货物滑移。',
    body: '货舱固定协议要求：任何可能滑移的物体都必须被钉固。程序把船员和维修机甲也归进了“未固定货物”。',
    why: '安全程序过度执行，而不是敌方阴谋。',
    tactic: '解释敌人为什么先锁定、再开火——钉固前要先定位。',
    tell: '图鉴 / 装载简报。'
  },
  {
    id: 'world.fleet',
    name: '舰队补给',
    category: '世界',
    tagline: '曙光号是前线舰队的补给节点。',
    body: '它运的是冷却剂、电容与备件。失去它，前线会在两周内断供。',
    why: '提高失败的代价，让“清空货舱”不只是自我保存。',
    tactic: '叙事压力；不影响数值。',
    tell: '装载简报。'
  },
  {
    id: 'ship.dawn',
    name: '母舰「曙光」',
    category: '舰船',
    tagline: '移动 4、远程火力、可切换机甲。',
    body: '补给舰，不是战舰。装甲薄，靠电容与散热器支撑持续作战。',
    why: '你不是来打仗的，是被迫应战。',
    tactic: '玩家本体；HP 归零即失败。',
    tell: '白色楔形舰体。'
  },
  {
    id: 'ship.mecha',
    name: '机甲形态',
    category: '舰船',
    tagline: '移动 3、受伤 −20%、解锁激光刀。',
    body: '维修机甲被临时改装：切割臂接上电容，装甲来自货舱隔板。',
    why: '船体太脆，贴脸时只能换机甲。',
    tactic: '近战 30 伤害、维稳 −1；每回合可免费切换一次。',
    tell: '方形机体 + 青色光刃。'
  },
  {
    id: 'res.charge',
    name: '电荷',
    category: '资源',
    tagline: '电系技能的弹药；上限 5。',
    body: '应急电网与电容里的电荷。站在格栅上充得更快。',
    why: '母舰的电路沿甲板铺设，地表决定你能接到哪一段。',
    tactic: '电弧 / 闪现 / EMP / 雷暴。',
    tell: '蓝色 pip。'
  },
  {
    id: 'res.heat',
    name: '热量',
    category: '资源',
    tagline: '火系技能的弹药，也是负担。',
    body: '反应堆余温。冷却液能带走它，熔痕会积累它。',
    why: '火系武器直接抽取反应堆回路，而不是弹匣。',
    tactic: '火焰 / 燃烧弹 / 熔核炮；满格会过热。',
    tell: '橙色 pip。'
  },
  {
    id: 'res.overheat',
    name: '散热过载',
    category: '资源',
    tagline: '热量满格，每回合 −6 HP。',
    body: '散热器到极限后，余热会烧穿船体。',
    why: '反应堆不会凭空散热。',
    tactic: '逼你泄压 / 踩冷却液 / 控制火系节奏。',
    tell: '玩家卡“过热 −6/回合”。'
  },
  {
    id: 'tile.deck',
    name: '甲板',
    category: '地砖',
    tagline: '标准舰体，+1 电荷 +1 热量。',
    body: '应急回路沿甲板下方铺设，所以站上去能同时回收两种资源。',
    why: '舰体本身没有特殊结构。',
    where: '所有非功能区默认铺甲板，走廊、转角与房间中央大多是它。',
    tactic: '中性地形，适合作为基准。',
    tell: '深蓝格。'
  },
  {
    id: 'tile.grate',
    name: '格栅',
    category: '地砖',
    tagline: '+2 电荷、不产生热量。',
    body: '反应堆散热格栅。热空气从缝隙排走，感应线圈却暴露在外。',
    why: '散热结构沿主脊铺设，所以格栅总在通道上。',
    where: '沿主脊每 4 格出现一段，通常落在你必须经过的直线段上。',
    tactic: '电系充电站；站在这里两回合就能攒出大招。',
    tell: '细密横纹。'
  },
  {
    id: 'tile.coolant',
    name: '冷却液',
    category: '地砖',
    tagline: '+1 电荷、−1 热量；电系技能打中 ×1.5。',
    body: '反应堆回路泄漏出的冷却剂，导电性极好。',
    why: '泄漏总发生在回路接头与维修间下方。',
    where: '只在侧翼支路与反应堆隔间附近，不会出现在主脊直线上。',
    tactic: '降温；也可以把敌人引到液面上用电弧打。',
    tell: '青色液面。'
  },
  {
    id: 'tile.scorched',
    name: '熔痕',
    category: '地砖',
    tagline: '+2 热量；火焰会继续制造。',
    body: '守卫机执行“钉固”时烧穿的甲板，余温还在。',
    why: '反应堆隔间是钉固作业最密集的地方。',
    where: '集中在反应堆隔间与守卫机锚点周围，越靠近目标越烫。',
    tactic: '火系充电站；也可能把你自己烤到过热。',
    tell: '橙色裂纹。'
  },
  {
    id: 'tile.crate',
    name: '货箱',
    category: '地砖',
    tagline: '挡移动与视线；击退撞上 +6 伤害。',
    body: '磁锁固定补给箱。叛变后成了维护机的“固定点”。',
    why: '沿货轨边缘摆放，防止失压时滑移。',
    where: '贴主脊两侧与房间边缘生成，形成掩体和击退撞点。',
    tactic: '掩体 / 咽喉 / 环境杀。',
    tell: '木箱。'
  },
  {
    id: 'tile.wall',
    name: '舱壁',
    category: '地砖',
    tagline: '挡移动与视线。',
    body: '货舱隔舱结构，把通道切成折线。',
    why: '直线通道会在失压时变成抛射轨道。',
    where: '固定在外围与隔舱边界，不在可行走区域内随机出现。',
    tactic: '分割战场，限制射线。',
    tell: '深灰。'
  },
  {
    id: 'enemy.drone',
    name: '巡逻机',
    category: '敌人',
    tagline: '沿主脊巡逻，锁定后激光炮。',
    body: '固定协议巡逻单元。装甲薄、视野远，靠数量与红格施压。',
    why: '它的任务是“巡视未固定货物”。',
    tactic: '卡视线、绕后、两发带走。',
    tell: '六边形 + 红点。'
  },
  {
    id: 'enemy.elite',
    name: '守卫机',
    category: '敌人',
    tagline: '守在反应堆隔间，导弹/等离子。',
    body: '重装固定单元。移动慢，火力覆盖大，不追出隔间。',
    why: '它守的是反应堆旁的“固定点”。',
    tactic: '引出来、击退撞箱、EMP 削维稳。',
    tell: '八边形。'
  },
  {
    id: 'tac.intent',
    name: '意图红格',
    category: '战术',
    tagline: '敌机下回合的火力已经锁定。',
    body: '敌机先定位、再钉固。红格就是它锁定范围内的地砖。',
    why: '程序必须先“看见”再开火。',
    tactic: '走开就落空；也可以站着硬吃。',
    tell: '粉红虚线格 + 敌方卡“将开火”。'
  },
  {
    id: 'tac.guard',
    name: '戒备',
    category: '战术',
    tagline: '+1 维稳、受伤 −30%、结束回合。',
    body: '姿态控制全功率运转，牺牲火力换生存。',
    why: '陀螺余量可以短时间硬吃冲击。',
    tactic: '这回合打不到时的正当选择。',
    tell: '护盾圈 / 戒备按钮 / G 键。'
  },
  {
    id: 'tac.stability',
    name: '维稳',
    category: '战术',
    tagline: '3 格；掉光会停机一回合。',
    body: '陀螺与姿态控制余量。EMP、击退与重击会削它。',
    why: '舰体与机甲都不是为挨打设计的。',
    tactic: '第二根血条；打空比磨血更快。',
    tell: '三个点；低维稳时移动力/伤害下降。'
  },
  {
    id: 'tac.knockback',
    name: '击退',
    category: '战术',
    tagline: '熔核炮把目标推 2 格。',
    body: '冲击波沿甲板推开目标；撞上固定物会二次受伤。',
    why: '货舱里到处是磁锁货箱与舱壁。',
    tactic: '把敌人推到货箱/舱壁上，额外 6 伤害 + 维稳 −1。',
    tell: '推力飘字。'
  }
];

const CODEX_BY_ID = new Map(CODEX.map((e) => [e.id, e]));

export function getCodexEntry(id) {
  return CODEX_BY_ID.get(id) || null;
}

export function missionProgress(enemies) {
  const total = Array.isArray(enemies) ? enemies.length : 0;
  const killed = Array.isArray(enemies) ? enemies.filter((e) => e.alive === false).length : 0;
  return { killed, total };
}

/** selftest 用：图鉴与地砖/敌人一一对应的 id 列表 */
export const CODEX_TILE_IDS = {
  deck: 'tile.deck',
  grate: 'tile.grate',
  coolant: 'tile.coolant',
  scorched: 'tile.scorched',
  crate: 'tile.crate',
  wall: 'tile.wall'
};

export const CODEX_ENEMY_IDS = {
  drone: 'enemy.drone',
  elite: 'enemy.elite'
};
