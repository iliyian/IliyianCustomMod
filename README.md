# Iliyian Custom Mod (RimWorld 1.6 / 1.7)

iliyian 的个人 RimWorld 功能合集 mod，基于 Harmony。

## 功能

1. **深钻井资源覆盖层** — 选中深钻井时显示深层资源绿网格 + 鼠标悬停显示资源图标和剩余数量。原版 1.6 要求地图上有正在运行的地基穿透扫描仪才显示，本 mod 移除该限制。
2. **炮塔射击捕食者** — 捕食者进入捕食状态（`PredatorHunt`）且猎物属于玩家阵营（小人或动物）时，射程内的炮塔会开火。原版机制中捕食者生成时是中立的，永远不会进入炮塔的目标缓存 `AttackTargetsCache`。需要视线，不隔墙射击。
3. **头部装备/头发显示模式** — mod 设置页三选一：只显示装备（原版默认）/ 隐藏装备显示头发 / 装备头发同时显示。原版通过 `PawnRenderTree.AdjustParms` 的 `skipFlags` 隐藏头发导致"光头"，本 mod 清除该标记。设置更改后立即刷新所有小人缓存（`GlobalTextureAtlasManager.TryMarkPawnFrameSetDirty`），无需重新读档。
4. **机械师带宽可编辑** — 选中机械师后 gizmo 栏新增「编辑机械带宽」按钮，弹窗直接设置带宽（按 pawn 持久化到存档，恢复原版值即自动清除覆盖）。
5. **取消机械师指挥范围限制** — mod 设置页开关，移除原版对已征召机械体 24.9 格的硬编码指挥圈（移动/攻击/浮条菜单全走 `CanCommandTo`，单点 patch 全部生效）。
6. **FacialAnimation 雕像快照崩溃修复** — 鼠娘 + `fxz.Ratkin.FacialAnimation` 同装时，商人库存生成因同类型 FA controller comp 重复抛「An item with the same key」异常而中断；仅在检测到 FA 时打补丁，无重复 comp 时零影响。
7. **金鸢尾兰交易请求任务崩溃修复** — `OberoniaAurea_Frame.QuestPart_InitiateSaleRequest` 的 `worldObject` 世界对象引用在旧存档中可能加载为 null，任务页签每帧重绘抛 NullReferenceException；补丁做空安全处理（仅在检测到 OA 框架 mod 时打补丁）。
8. **PickUpAndHaul 抢资源刷屏静音** — 多个小人/机械体抢同一堆物资时，PUAaH 搬运任务预订失败会刷多行「Could not reserve ...」error。失败后 pawn 本来就会换个活干，报错纯属刷屏；仅在失败方正跑着 PUAaH 的搬运驱动时静音，原版预订失败照常报错（仅在检测到 PUAaH 时打补丁）。
9. **畜栏门防堵** — 动物太多时，一只动物睡在畜栏门口（或门口掉落物品/尸体）会让门永远关不上，畜栏判定为未封闭后全体动物跑光。修复后：睡觉/倒下的动物不阻塞关门（门会直接关在它们身上，原版机制支持从不可通行格寻路，动物醒来后能自己走出去）；畜栏门格内的物品/尸体也不再卡门。清醒站立的动物仍会让门保持打开（不会夹到过路的兽群），门外物品当门挡的玩法不受影响。mod 设置页可关闭。
10. **迫击炮自然冷却** — 无人操作的迫击炮在炮手离开后冷却倒计时不再冻结，按原版速率继续降低（只影响 `CanFireIn` 倒计时，无人炮不会开火）。mod 设置页可关闭。
11. **动物可同格睡觉** — 畜栏过于拥挤时，原版地面睡眠每格只能被一只动物预订，休息位置耗尽后动物会一直无法睡觉，最终因精疲力竭倒下（`MessageInvoluntarySleep` 刷屏）。本功能让动物打地铺时跳过格子预订，允许多只动物睡在同一格（动物床仍保持原版独占）；mod 设置页可关闭。
12. **取消武器/盾牌握持不兼容** — NewRatkin 的盾牌（如鼠族塔盾）用握持类型（单手/双手/特殊）限制可搭配的武器，导致塔盾 + 鼠族电荷步枪等组合无法同时装备/换装时武器被丢下。本功能让 `NewRatkin.CompGripTypeFilter.TryIsWeaponAllowed` 始终返回兼容（仅在检测到 NewRatkin 时打补丁）；mod 设置页可关闭。
13. **原地替换建筑材料 (Replace Stuff)** — 同种建筑换材料（例如木墙 → 石墙、同款床换材料）时，直接把新蓝图盖在旧建筑上即可：小人照常搬运新材料并施工，完工时**原地替换旧建筑的材料**（`SetStuffDirect`），不拆旧重建——墙体不破房间、冰库不断冷、工作台不丢清单/储存设置；旧材料按拆除比例返还（默认 75%）。旧建筑在施工期间保持存在；若旧建筑中途被毁则退回原版直接新建。mod 设置页可关闭。
14. **记住资源栏分类展开/折叠状态** — 原版左侧分类资源栏的展开/折叠状态存在 `TreeNode.openBits` 里，重开游戏/读档后重置。本功能把每个存档里展开的分类列表存进 `GameComponent`（随存档保存），读档时恢复；mod 设置页可关闭。
15. **管制区域一键全体设置** — 管制（日程）/机械族/动物列表的「管制区域」列每行有一排区域色块按钮；在列表最上方（表头下方）新增一行「全部」行，按钮样式与原版相同，点击/拖动即可把该区域一次性设置给列表内全部可分配单位（人员、机械族、动物）；当前所有单位一致的区域会用方框标出。mod 设置页可关闭。

## 安装

- 依赖 [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077)，加载顺序在其后。
- 复制整个文件夹到 `RimWorld/Mods/`，游戏内启用。

## 构建

需要 .NET SDK（net472），游戏目录与 Harmony mod 路径见 csproj 中的 HintPath：

```bash
cd Source && dotnet build -c Release
```

产物在 `Assemblies/`。

## 源码结构

- `Source/Bootstrap.cs` — 启动时统一注册所有 Harmony 补丁
- `Source/Settings.cs` — mod 设置页与持久化设置
- `Source/Features/*.cs` — 每项功能一个文件，按 Feature 1~15 命名（如 `AnimalShareSleepPatches.cs`、`InPlaceMaterialReplacePatches.cs`、`ResourceReadoutCollapseStatePatches.cs`）
- `About/About.xml` — mod 元数据与描述