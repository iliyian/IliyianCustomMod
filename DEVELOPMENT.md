# 开发说明 (DEVELOPMENT)

本文档记录本 mod 的技术实现、原版机制分析（基于 RimWorld 1.6.4871 反编译源码）、以及新增功能的开发流程。

## 环境与工具链

| 工具 | 用途 |
|---|---|
| .NET SDK (`dotnet build -c Release`) | 编译（本机 SDK 8.0，csproj 手动引用游戏自带的 .NET 10 运行时程序集，见下） |
| `ilspycmd`（`dotnet tool install -g ilspycmd`，需匹配已装 .NET runtime 版本） | 反编译 `Assembly-CSharp.dll` |
| `gh` CLI | GitHub 仓库管理 |

> RimWorld 1.7（5041+）已迁移到 WaylithCLR（.NET 10），游戏目录结构变了：
> `Assembly-CSharp.dll` 直接在游戏根目录（不再有 `RimWorldWin64_Data/Managed/`）；
> UnityEngine 程序集被 `UnityStubs.dll` 取代（运行时有 `UnityEngine* => UnityStubs` 重定向）；
> Harmony 在 workshop `2009463077/1.7/Assemblies/0Harmony.dll`（.NET 10 版）。
> 本机只有 .NET SDK 8，无法直接 `TargetFramework=net10.0`，所以 csproj 用 `net8.0` +
> `DisableImplicitFrameworkReferences`/`NoStdLib`，显式引用 .NET 10 **引用程序集**（NuGet 包
> `Microsoft.NETCore.App.Ref` 10.0.15 解压出的 `ref/net10.0/*.dll`，放到当前用户目录的
> `%USERPROFILE%\.refpacks\net10.0`，csproj 里用 `$(UserProfile)\.refpacks\net10.0` 引用）。坑：不要直接引用游戏根目录的 `System.Runtime.dll` /
> `System.Private.CoreLib.dll`——前者是转发门面、后者是运行时实现，编译产物会绑定到
> `System.Private.CoreLib`，WaylithCLR 加载时直接 `ReflectionTypeLoadException`。编译产物必须像其他
> 1.7 mod 一样只引用 `System.Runtime v10.0.0.0`。
> 之前 net472 的旧 DLL 在 1.7 下也能靠 WaylithCLR 的官方兼容层（`UnityEngine* => UnityStubs` 重定向 +
> LaxAssemblyBinding）加载，但新编译产物直接对齐 1.7。
>
> 验证注意：不通过 Steam 直接 `RimWorld.exe -quicktest` 时，workshop 里的 mod 不会加载（包括 Harmony）——
> 依赖 `0Harmony` 的 mod 会报 `Could not load type 'HarmonyLib.CodeInstruction' from assembly '0Harmony...'`。
> 本地验证时把 Harmony 临时复制成 `RimWorld/Mods/HarmonyLocal`（同名 packageId）再 quicktest，验证完删掉。

### 反编译流程（排查原版机制的起手式）

```bash
# 主程序集 → /tmp/rwsrc17（-p 输出按命名空间分目录的 .cs 项目）
ilspycmd "C:/Program Files (x86)/Steam/steamapps/common/RimWorld/Assembly-CSharp.dll" -p -o /tmp/rwsrc17

# 任意 mod DLL 同理，例如 HAR：
ilspycmd ".../workshop/content/294100/839005762/1.7/Assemblies/AlienRace.dll" -p -o /tmp/har
```

注意：游戏目录自带 `Source/` 文件夹**不完整**，不能代替反编译。

### 扫描 mod 引用了哪些原版内部类（查冲突用）

对启用 mod 的 DLL 直接按字节 grep 字符串（比逐个反编译快几个数量级）：

```python
# 每个 DLL 读进内存，检查 b"DeepResourceGrid" 之类关键类型名是否出现
data = open(p, "rb").read()
hits = [w for w in [b"DeepResourceGrid", b"MarkForDraw"] if w in data]
```

命中 ≠ 破坏：还要反编译确认是 Harmony patch（危险）还是只读引用（无害）。

## 各功能的技术细节

### 1. 深钻井资源覆盖层

**原版机制**（`Verse/DeepResourceGrid.cs`）：
- 绿色网格由 `CellBoolDrawer` 绘制，数据在 `defGrid`/`countGrid`，**只有地脉扫描仪发现过才有数据**（`GetCellBool = CountAt > 0`），任何 mod 都画不出未扫描的格子。
- `MarkForDraw()` 是唯一绘制开关，原版仅三处调用：`PlaceWorker_ShowDeepResources.DrawGhost`（放置预览）、`CompDeepScanner.PostDrawExtraSelectionOverlays`、调试选项 `DebugViewSettings.drawDeepResources`（汉化名"绘制地下资源"）。
- 门禁 `AnyActiveDeepScannersOnMap()` 遍历 `listerBuildings.allBuildingsColonist` 找 `CompDeepScanner` 且通电。**第三方种族/扫描仪 mod 自制的扫描仪不是 `CompDeepScanner`** → 门永远 false → 悬停标签、绿网格全消失。这是本功能要绕过的核心。

**补丁点**：
| 目标 | 类型 | 作用 |
|---|---|---|
| `ThingWithComps.DrawExtraSelectionOverlays` | postfix | 选中带 `CompDeepDrill` 的建筑时调 `MarkForDraw()` |
| `DeepResourceGrid.DeepResourcesOnGUI` | postfix | 单选钻井且门禁失败时，反射调私有 `RenderMouseAttachments()` 补悬停标签 |

调用链依据：`SelectionDrawer.cs:52` 每帧对选中物调 `DrawExtraSelectionOverlays`；`MapInterface.cs:150` 每帧调 `DeepResourceGridUpdate`（`CellBoolDrawerUpdate` 真正画格子）。

### 2. 炮塔射击捕猎中的捕食者

**原版机制**（`RimWorld/AttackTargetsCache.cs` + `RimWorld/GenHostility.cs`）：
- 目标缓存 `RegisterTarget` 在 Pawn **生成时**按当时敌对关系注册。狼/熊生成时中立（`Faction.OfAnimals`）→ 永不进玩家敌对列表。
- 捕猎后 `GenHostility.IsPredatorHostileTo`（`GenHostility.cs:186`）确实动态判定敌对，但**不触发缓存更新通知**，`GetPotentialTargetsFor` 看不到它 → 炮塔瞎。小人 drafted 的索敌走实时计算所以能打。
- "捕食中"判定 = `CurJob.def == JobDefOf.PredatorHunt` 且 `curDriver` 未结束且目标(TargetIndex.A)是对方阵营 Pawn（镜像 `GetPreyOfMyFaction`，`GenHostility.cs:217`）。

**补丁点**：`Building_TurretGun.TryFindNewTarget` postfix —— 原版结果无效时，扫 `mapPawns.AllPawnsSpawned` 找射程内"捕猎我方 Pawn 的捕食者"，取最近者；`GenSight.LineOfSight` 防隔墙射击（抛射物能过头顶则豁免）。

### 3. 头部装备/头发显示模式

**原版机制**（`Verse/PawnRenderTree.cs` AdjustParms ~273 行起 + `Verse/PawnRenderNodeWorker.cs:28`）：
- 装备覆盖 `BodyPartGroupDefOf.UpperHead` → `parms.skipFlags |= Hair`；覆盖 `FullHead` → 额外 `Beard` + `Eyes`。这就是"戴帽子变光头"的来源。
- `skipFlags` 在每个节点的 `PawnRenderNodeWorker.CanDrawNow` 里消费（`parms.skipFlags.HasFlag(node.Props.skipFlag)` → 不画）。
- 头部装备图形本身由 `PawnRenderNodeWorker_Apparel_Head.CanDrawNow` 控制。

**补丁点**：
| 目标 | 类型 | 作用 |
|---|---|---|
| `PawnRenderTree.AdjustParms` | postfix | 非默认模式时清 `Hair`（HideHeadgear 再清 `Beard`/`Eyes`） |
| `PawnRenderNodeWorker_Apparel_Head.CanDrawNow` | postfix | HideHeadgear 模式下头部装备一律不画 |

**关键坑：双缓存**。远镜头（`CameraDriver.ZoomRootSize > 18f`）下小人不是实时渲染，走 `GlobalTextureAtlasManager` 的帧图集缓存（`PawnRenderer.cs:340` 的 `useCached` 判定）；检视栏/殖民者栏头像走另一套 `PortraitsCache`。改设置后必须两个都刷新：

```csharp
GlobalTextureAtlasManager.TryMarkPawnFrameSetDirty(pawn);  // 每个在场 pawn
PortraitsCache.Clear();                                     // 头像整体清空
```

这就是"设置改了没反应/头像没刷新"问题的解法。设置页在模式变化时调用 `RefreshAllPawnCaches()`。

已知限制：HAR 种族若用自建渲染节点（不走 `PawnRenderNode_Hair`），"同时显示"可能对特定 race 无效 —— 需反编译对应 mod 的 `AlienRenderTreePatches` 补对它的 patch。

### 4. 机械师带宽可编辑

**原版机制**（`RimWorld/Pawn_MechanitorTracker.cs:71`）：
```csharp
public int TotalBandwidth => (int)pawn.GetStatValue(StatDefOf.MechBandwidth);
```
就是Stat 取值，patch getter 即可全局生效（带宽 gizmo、造机械体检查、超载逻辑全部走这个属性）。
- 注意：`tracker.pawn` 字段是 **private**，要用公开属性 `tracker.Pawn`。
- gizmo：`MechanitorBandwidthGizmo.Visible => 单选即显示`（无征召门，原版代码里没有；实测征召才显示疑似其他 QoL mod 过滤，未深究）。
- 覆盖值按 `pawn.ThingID` 存在 `GameComponent`（`BandwidthOverridesComponent`），随存档持久化；设回原版值即删除覆盖。
- 悬停标签私有方法：`DeepResourceGrid.RenderMouseAttachments`，用 `AccessTools.Method` + 反射调用。

### 5. 取消机械师对机械体的征召区域限制

**原版机制**（`RimWorld/Pawn_MechanitorTracker.cs:415`）：
```csharp
public bool CanCommandTo(LocalTargetInfo target)
    => target.Cell.InBounds(pawn.MapHeld)
       && pawn.Position.DistanceToSquared(target.Cell) < 620.01f;  // 24.9 格半径，硬编码
```
- 征召本身**没有**范围检查（`CanDraftMech` 只查低电量和带宽）；限制的是对已征召机械体的**指令**：移动、攻击、多选 goto、浮条菜单，全部经 `MechanitorUtility.InMechanitorCommandRange`（`MechanitorUtility.cs:421`）→ `CanCommandTo` 收敛到这一个方法。
- `DrawCommandRadius` 画指挥圈时也用 `CanCommandTo` 做格子谓词 —— 开启设置后圈会整圈变白（视觉反馈，无害）。

**补丁点**：`Pawn_MechanitorTracker.CanCommandTo` postfix，设置开启时强制 `__result = true`。单点 patch，所有指令门禁同时失效。

### 6. FacialAnimation 雕像快照崩溃修复

**症状**：商队抵达据点时报 `Exception while generating thing set: ArgumentException: An item with the same key has already been added. Key: FacialAnimation.HeadControllerComp`，该据点商人库存生成中断（货单缺货）。

**原版机制**（`RimWorld/CompStatue.cs`）：
- 商人库存含"派系领袖雕像"（`ThingSetMaker_TraderStock` → `CompStatue.InitializeAsFactionLeaderStatue`），生成时对领袖小人拍快照 `CreateSnapshotOfPawn`，末尾清空并调钩子方法 `CreateSnapshotOfPawn_HookForMods(p, dict)` 供 mod 存自定义数据，读回在 `InitFakePawn_HookForMods`。

**根因**（反编译 `FacialAnimation.dll` 1.6，HarmonyPatches.PrefixCreateSnapshotOfPawn_HookForMods）：
- FA 给 `CompStatue.CreateSnapshotOfPawn_HookForMods` 挂 prefix，遍历小人所有 `IFacialAnimationController` comp，以 `comp.GetType().FullName` 为键 `dict.Add(...)`。
- 鼠娘（Ratkin）同时装 `fxz.Ratkin.FacialAnimation` 补丁时，种族 def + 补丁各加了一个 `HeadControllerComp` → 同类型 comp 出现两次 → 第二次 `Add` 抛重复键异常，整个 `ThingSetMaker_TraderStock.Generate` 中断。
- **值的类型有讲究**：存的是 `FacialAnimation.HarmonyPatches+ExposableString` 对象（`IExposable`，含 `Value` 字段，有 `string` 隐式转换），恢复侧用 `value is ExposableString` 判定——直接存 `string` 会导致脸部数据静默丢失。

**补丁点**：`CompStatue.CreateSnapshotOfPawn_HookForMods` prefix（FA 未加载时整段跳过，无硬依赖）：
- 先扫描 pawn 的 FA controller comp；**类型名全部唯一时返回 true 放行原逻辑**，零影响。
- 存在重复 comp 时：用反射（`IFacialAnimationController.FaceTypeDefName` 属性 + `ExposableString(string)` 构造器）复刻 FA 的写入逻辑，但改用字典索引器覆盖（首个 comp 生效），然后返回 false 跳过 FA 会崩溃的 prefix。HAR 的同钩子 postfix 不受影响。

### 7. 金鸢尾兰交易请求任务崩溃修复

**症状**：任务页签选中某条交易请求类任务后，每帧刷 `Exception filling window for RimWorld.MainTabWindow_Quests: System.NullReferenceException at OberoniaAurea_Frame.QuestPart_InitiateSaleRequest+<get_InvolvedFactions>`，并连带 `Mouse position stack is not empty`。

**根因**（反编译 `OberoniaAurea_Frame.dll`，workshop 3159926804 的 `Frame_Temp/Assemblies/`）：
- `QuestPart_InitiateSaleRequest` 用 `Scribe_References.Look` 存 `worldObject`（交易站点等世界对象）。对应世界对象在存档生命周期中被摧毁/清理后，引用加载回来就是 **null**。
- 该类 `QuestLookTargets` getter 有 `worldObject != null` 检查，但 `InvolvedFactions` 直接 `if (worldObject.Faction != null)` —— 漏了 null 检查。`MainTabWindow_Quests.DoFactionInfo` 每帧枚举选中任务的 `InvolvedFactions` → 每帧 NRE。
- 同类隐患：`Notify_QuestSignalReceived` 里 `worldObject.GetComponent<SaleRequestComp>()` 也没检查，信号触发时会炸。

**补丁点**（OA 框架 mod 未加载时整段跳过，`AccessTools.TypeByName` 无硬引用）：
| 目标 | 类型 | 作用 |
|---|---|---|
| `QuestPart_InitiateSaleRequest.get_InvolvedFactions` | prefix（返回 false） | 整体替换：返回 `worldObject?.Faction`（非空才 yield），null 时返回空集合 |
| `QuestPart_InitiateSaleRequest.Notify_QuestSignalReceived` | prefix（有条件） | `worldObject == null` 时跳过原方法（信号匹配 `inSignal` 则打 warning）；否则放行 |

跳过原方法安全的依据：基类 `QuestPart.InvolvedFactions => Enumerable.Empty<Faction>()`、`QuestPart.Notify_QuestSignalReceived => {}`，均为空实现（反编译 `/tmp/rwsrc/RimWorld/QuestPart.cs` 确认）。两个 prefix 都带 `[HarmonyPriority(Priority.High)]` —— 它们会返回 false 跳过原方法，必须先于其他 mod 的同目标 prefix 执行。注意 `Verse.Signal` 是 **struct**，prefix 里不能写 `signal?.tag`（CS0023）。

### 8. PickUpAndHaul 抢资源刷屏静音

**症状**：日志反复刷多行 `Could not reserve Thing_Steel... (layer: null) for 某小人 for job HaulToInventory ... Existing reservers: ...`，来源堆栈恒为 `PickUpAndHaul.JobDriver_HaulToInventory:TryMakePreToilReservations`。

**根因**（反编译 `/tmp/rwsrc/Verse.AI/ReservationManager.cs`）：PUAaH 的 `JobDriver_HaulToInventory.TryMakePreToilReservations` 对目标物和存放格调 `ReservationUtility.Reserve(..., errorOnFailed: true)`。多个搬运者（小人或机械体）竞争同一堆物资/同一格时，失败方走 `CanReserve == false` → `LogCouldNotReserveError`（私有方法，L716），打多行 error。之后 `StartJob` 正常失败、pawn 换任务，**逻辑上无害**，纯日志噪音。

**补丁点**（PUAaH 未加载时整段跳过，`AccessTools.TypeByName` 无硬引用）：
| 目标 | 类型 | 作用 |
|---|---|---|
| `Verse.AI.ReservationManager.LogCouldNotReserveError`（private） | prefix（有条件） | 失败方正跑着 `PickUpAndHaul.JobDriver_HaulToInventory` 时返回 false 跳过报错；原版预订失败不受影响 |

判断依据是 `claimant.jobs.curDriver.GetType()`（对比日志可见失败时 `curToil=-1`，即 driver 已创建、toil 未启动，`curDriver` 已就位）。prefix 参数名用 `claimant` 匹配私有方法签名 `(Pawn claimant, Job job, ...)`。不整段静音的原因：其他调用方（原版 `DoBill`/`HaulToContainer` 等失败时）的报错仍有排查价值。

### 9. 畜栏门防堵

**症状**：畜栏动物太多时，一只动物睡在畜栏门口（动物没床就在原地躺下，可能正好在门格），殖民者开门进出后门永远关不上 → 门持续开着 600 tick 后 `ContainmentBreached` → 畜栏被判定为未封闭 → 全体动物从洞里跑光。门格内被掉落的物品/尸体占用同理。

**原版机制**（`RimWorld/Building_Door.cs`，1.6.4871）：
- 关门链路是双保险，**两处都要处理**：
  1. `Tick()` 开门状态下每 tick 检查门格内是否有 Pawn（L363-370 `CellContains(cell, ThingCategory.Pawn)`），有就把 `ticksUntilClose` 重置回 `CloseDelayAdjusted`(110)——门根本走不到关门尝试那一步；
  2. 走到了也没用：`DoorTryClose()`（L496）被 `BlockedOpenMomentary`（L161）拦下，门格 `OccupiedRect` 内只要有 **Item / Pawn / Corpse** 就返回 true。
- 跑光链路：门开着时 `FreePassage`（L73）为真 → `AnimalPenEnclosureCalculator.RoamerCanPass`（`Verse/AnimalPenEnclosureCalculator.cs:49`）把该门视为可通过 → 畜栏 enclosure 计算失败（不封闭）→ `AnimalPenUtility.GetCurrentPenOf` 返回 null → 圈养动物按游荡者行动，自由出入。
- **关门压在动物身上是安全的**：`Verse/Reachability.cs:219` `DetermineStartRegions` 在起点格不可走（关门后动物所在格不可通行）时退化为把周围 8 格相邻区域当寻路起点，被关在门里的动物醒来后可正常走出（门里门外都行，走出圈外会被处理者拴回，有 `Alert_AnimalRoaming` 提醒）。关门无挤压伤害。
- 睡着的动物判定用 `pawn.needs.rest.Resting`（`RimWorld/Need_Rest.cs:79`，最近 `UpdateRateTicks` 内更新过 rest 状态）或 `pawn.Downed`。

**补丁点**（本 mod 首个 transpiler）：
| 目标 | 类型 | 作用 |
|---|---|---|
| `Building_Door.Tick` | transpiler | 替换 L365 的 `ThingGrid.CellContains(cell, Pawn)` 调用：栈序 `[cell, ThingCategory]`，插入 `ldarg.0` 后改为调 `OccupiedByResetPawn(cell, cat, door)`——睡觉/倒下的动物不计入关门倒计时重置，人形/机械体/清醒动物照旧 |
| `Building_Door.get_BlockedOpenMomentary` | postfix（`HarmonyPriority(Priority.Last)`，拍板 `__result`） | 阻塞物只剩睡觉/倒下的动物 → 不阻塞；只剩物品/尸体且该门属于畜栏（`map.listerBuildings.allBuildingsAnimalPenMarkers` 逐个 `PenState.ContainsConnectedRegion(door.Position.GetRegion(map))`）→ 不阻塞；其余情形保持原版 |

**边界处理**：
- `IsPenDoor` → `PenState.Calc()` → `RoamerCanPass` → `FreePassage` → `WillCloseSoon` → `BlockedOpenMomentary` 存在递归回路，postfix 用静态 `inCheck` 防重入。
- 多格门（`def.size != IntVec2.One`）需检查 protected 属性 `StuckOpen`（围墙缺失时必须保持常开，`AccessTools.Property` 反射，1x1 门恒为 false 跳过）；`AlwaysOpen` 门自身不会走关门分支，无需特判。
- 物品/尸体仅在畜栏门放行，避免破坏"用物品当门挡"的原版玩法；动物判定全局生效（没人拿动物当门挡）。
- transpiler 目标是 `Tick` 内唯一一处 `CellContains(IntVec3, ThingCategory)` 调用；设置关闭时 helper 直接回落原版逻辑。
- 副作用评估：清醒动物站门里照样让门保持开（原版行为，兽群过门不被夹）；门关上后 `SpawnSetup` 加载时也不会因 BlockedOpenMomentary 强制开门（L283-286），旧存档"被睡死的门"读档后会在 110 tick 内自行关上。

### 10. 迫击炮自然冷却

**原版机制**（`RimWorld/Building_TurretGun.cs` Tick，L298-335）：
- `burstCooldownTicksLeft--` 只在 `Active && (mannableComp == null || mannableComp.MannedNow) && !IsStunned` 分支里执行。有人操作的迫击炮射击后冷却正常倒数；**炮手一走开，Tick 走 else 分支只做 `ResetCurrentTarget()`，冷却冻结**——下次拉人上来还得从原值等起。
- 自动炮塔（无 `CompMannable`）不受影响（`mannableComp == null` 恒在递减分支）。
- `burstCooldownTicksLeft` 是 protected 字段，Harmony postfix 可按名字直接注入 `ref int`。

**补丁点**：`Building_TurretGun.Tick` postfix —— `def.building.IsMortar` 且带 `CompMannable` 且 `MannedNow == false` 时补一刀 `burstCooldownTicksLeft--`，保持原版速率（每 tick 1）。无人迫击炮本来就不会开火，此补丁只让"CanFireIn"倒计时在无人时继续走；有人操作的那一 tick 原版已递减过，postfix 里 `MannedNow` 为真时直接跳过，避免双重递减。设置项 `MortarIdleCooldown` 默认开。

### 11. 动物可同格睡觉

**症状**：畜栏动物爆满后频繁弹出「某个动物由于极度疲劳而昏倒了」（`MessageInvoluntarySleep`），且同一只动物反复弹。存档里可验证：未命名畜栏 23×11 格、592 只动物、可站立地面仅 179 格；179 格全被睡觉动物的格子预订占满，清醒且 Rest<0.3 的动物 100+ 只全在做 `GotoWander/Wait_Wander`；Rest=0 的动物 `ticksAtZero` 上万但 `curJob` 不是 LayDown。

**原版机制**：
- 动物休息走 `JobGiver_GetRest.TryGiveJob` → `RestUtility.FindBedFor`（动物床）→ 否则 `TryFindGroundSleepSpotFor`。
- `IsValidCell` 要求 `!forbidden && !avoidWander && pawn.CanReserve(cell)`；打地铺在 `JobDriver_LayDown.TryMakePreToilReservations` 里 `Reserve(cell, maxPawns:1)`。
- `ReservationManager` 对格子目标 `stackCount` 上限就是 1（`num=1`，`num2+num4 > num` 直接失败），所以一个格子永远只能被一只地面睡眠动物预订。
- 格子预订全满时 `GetRest` 返回 null → 动物继续清醒 → Rest 掉到 0 → `Need_Rest.NeedInterval` 在 `ticksAtZero > 1000` 后按 MTB（0.25d→0.125d→1/12d→0.0625d）触发强制睡倒：发 `MessageInvoluntarySleep`（中文「由于极度疲劳而昏倒了」）+ `TaleDefOf.Exhausted`，然后 `StartJob(LayDown, 目标=自己脚下格, preToilReservationsCanFail:true)`。
- 但它脚下那格恰好也被别的睡眠动物预订 → `TryMakePreToilReservations` 失败 → `StartJob` 走进 `else if (preToilReservationsCanFail)` → `EndCurrentJob(QueuedNoLongerValid)` 立刻取消。动物根本没睡成，`ticksAtZero` 继续涨、MTB 越来越短 → 同一只动物刷屏式反复「昏倒」。

**补丁点**（设置项 `AnimalShareSleepSpots` 默认开）：
| 目标 | 类型 | 作用 |
|---|---|---|
| `RimWorld.JobGiver_GetRest.IsValidCell(Pawn, IntVec3)`（private static） | prefix | 动物跳过 `pawn.CanReserve(cell)`，只保留 `!forbidden && !avoidWander` |
| `RimWorld.JobDriver_LayDown.TryMakePreToilReservations(bool)` | prefix | 动物且 `Bed == null`（打地铺）时直接 `__result = true` 跳过预订；床上睡眠与人类/机械体走原版 |

**边界**：床上睡眠（`Bed != null`，包括 AnimalBed/AnimalSleepingSpot）仍保持原版一格一只；同格睡眠只是不再预订格子，pawn 站立/行走本来就可以同格（拥挤畜栏里常见十几只重叠），每只动物各自 tick 自己的 Rest 需求，互不影响。附带效果：动物「原地躺下」检查通过后基本都在当前格直接睡，不再需要满地图找空位。

### 12. 取消武器/盾牌握持不兼容（NewRatkin）

**原版机制**（NewRatkinPlus 1.7，`NewRatkin.dll`；1.6 附带源码 `StaminaShield/` 与 1.7 反编译一致）：
- 武器用 `NewRatkin.CompWeaponGripType` 声明握持类型（`OneHand` / `TwoHand` / `Special`）；盾牌等装备用 `NewRatkin.CompGripTypeFilter` 声明白名单 `allowedGripTypes`（鼠族塔盾只允许 `OneHand`；旧版还支持 `allowedWeaponTags` 回退）。
- 两个入口都调 `CompGripTypeFilter.TryIsWeaponAllowed(ThingDef, out string)`：
  - `NewRatkin.EquipmentUtility_CanEquip_Patch.CanEquip_Postfix`（Harmony postfix `EquipmentUtility.CanEquip`）：防具穿脱时检查已在手的武器，或武器换上时检查已穿防具，不兼容则 `__result=false` + 自定义 `cantReason`（「不兼容」）。
  - `CompGripTypeFilter.Notify_Equipped(Pawn)`：盾牌刚穿上时若手持武器不兼容则 `TryDropEquipment` 丢下武器并弹提示。
- 另有 `BodyTypeEquipRestrictionRegistry`（体型限制）与本功能无关。

**补丁点**（仅在 `AccessTools.TypeByName("NewRatkin.CompGripTypeFilter") != null` 时注册，无硬引用）：
| 目标 | 类型 | 作用 |
|---|---|---|
| `NewRatkin.CompGripTypeFilter.TryIsWeaponAllowed(ThingDef, out string)` | prefix | 设置开启时直接 `__result = true` 并跳过原方法 |

调用方只在返回 false 时才读取 `reason`，跳过原方法不会导致使用未赋值的 out 参数。信息面板仍正常显示握持类型文字。设置项 `CancelWeaponGripIncompatibility` 默认开。

### 13. 原地替换建筑材料 (Replace Stuff)

**原版 1.7 已有相关机制**（`GenConstruct.CanReplace` / `CanPlaceBlueprintOver` / `WorkGiver_DeconstructForBlueprint`）：
- 建筑可声明 `replaceTags`（原版 Wall/Fence、Door、Bed、Chair、Table、Conduit、Barricade 等有）；`CanReplace(placing, existing, placingStuff, existingStuff)` 只在「内置建筑 def 相同且材料不同」或「两个 def 有共同 replaceTag」时允许把蓝图盖在旧建筑上。
- 但原版流程会先由 `WorkGiver_DeconstructForBlueprint` 对旧建筑发 `DeconstructForBlueprint` 作业**拆掉旧建筑**再建新的（`JobDriver_DeconstructForBlueprint : JobDriver_Deconstruct`），且没有 replaceTags 的建筑（大量 mod 建筑）连蓝图都放不上去。

**本功能实现**（`InPlaceMaterialReplacePatches`，设置项 `InPlaceMaterialReplace` 默认开）：只针对「同一建筑 def、不同材料」，走原版蓝图/Frame 施工流程，但旧建筑全程存活，完工时就地改材料。
| 目标 | 类型 | 作用 |
|---|---|---|
| `GenConstruct.CanReplace(BuildableDef, BuildableDef, ThingDef, ThingDef)` | postfix | 原版返回 false 时，若 `BuiltDefOf(placing) == BuiltDefOf(existing)` 且 `MadeFromStuff` 且材料不同 → 返回 true（允许同建筑换材料蓝图盖上去，不需要 replaceTags） |
| `GenSpawn.SpawningWipes(BuildableDef, BuildableDef)` | postfix | ① `newEntDef` 是 Frame 且其目标建筑 def 等于 `oldEntDef`（非蓝图/框架）时返回 false：蓝图转 Frame 时（`Blueprint.TryReplaceWithSolidThing` 里显式 `WipeExistingThings` + `GenSpawn.Spawn`）不再销毁旧建筑；② 反向：`newEntDef` 是旧建筑 def、`oldEntDef` 是它的 Frame 时也返回 false（读档时 `GenSpawn.SpawnBuildingAsPossible` 以 `WipeMode.FullRefund` 生成旧建筑，否则会因 `SpawningWipes(building, frame) == true` 把旧建筑返还销毁） |
| `GenConstruct.BlocksConstruction(Thing, Thing)` | postfix | 蓝图/Frame 与旧建筑是同 def 不同材料的一对时，旧建筑不算阻挡（`FirstBlockingThing` 影响送货、`WorkGiver_ConstructFinishFrames`、`CanConstruct`） |
| `WorkGiver_DeconstructForBlueprint.HasJobOnThing` | prefix | 同格存在「同 def 不同材料」的己方 `Blueprint_Build` 时返回 false，阻止原版先把旧建筑拆掉 |
| `Frame.CompleteConstruction(Pawn)` | prefix | 在 Frame 占位格里找到仍存在的旧建筑（同 def、材料不同、已生成）时：执行原地替换并跳过原版（不生成新建筑） |
| `EdificeGrid.Register(Building)` | prefix | **Frame 也是 `Building`**，生成的 Frame def 继承了目标建筑的 `building.isEdifice`（`ThingDefGenerator_Buildings.NewFrameDef_Thing`）。`Building.SpawnSetup` 调 `map.edificeGrid.Register(frame)` 会把同格旧建筑的 edificeGrid 记录覆盖掉（edificeGrid 每格只存一个 `Building`）。当格子里存在「同 def、不同材料、存活」的旧建筑时跳过 Frame 的注册，让旧建筑全程保持为格子的 edifice |
| `EdificeGrid.DeRegister(Building)` | prefix | `Building.DeSpawn` 对 Frame 调 `edificeGrid.DeRegister(frame)` 会无条件把 Frame 占位格清空（即使那里登记的是旧建筑）。对 Frame 改为只清 `innerArray[index] == frame` 的格子；其他建筑仍走原版 |

**edificeGrid 被 Frame 覆盖的 bug（2027-01-02 修复）**：
- 症状 1：替换自动门材料后，小人直接从关着的门穿过（不触发开关门）；随后出现 `Couldn't find any cell in region ... portal=Autodoor...`、`Could not register region ... > 2 regions on link!`、`Exception in BreadthFirstTraverse: NullReferenceException (GenConstruct.FirstBlockingThing)` 等区域图损坏/卡死报错（拆掉重建新门时更严重：新旧门同格，`RegionLink` 上挂 3 个 region）。
- 症状 2：替换象棋桌旁椅子的材料后，象棋桌提示周围没有椅子（`Alert_JoyBuildingNoChairs` / `JoyGiver_InteractBuildingSitAdjacent` 用 `GetEdifice` 查相邻格）。
- 根因：Frame 是 Building 且 `isEdifice = true`，生成时 `edificeGrid.Register(frame)` 覆盖旧建筑；完工 `frame.Destroy(Vanish)` 时原版 `DeRegister(frame)` 盲目把格子清成 null，旧建筑虽然还活着却不在 edificeGrid 里——`GetDoor`/`GetEdifice` 都找不到它。门格于是被当成可走的普通地板：`Pawn_PathFollower` 不调用 `Notify_PawnApproaching` → 门不开不关、直接穿过；区域重建时洪泛穿过门格，把未标脏的相邻 region 格子改归属 → `> 2 regions on link` / region 抓不到 cell / region lister 里残留已销毁的 Frame → `FirstBlockingThing` 里 `constructible.Map` 为 null 的 NRE。
- 修复思路：Frame 与旧建筑共存期间，**旧建筑始终保持为 edificeGrid 中的建筑**（Register 跳过 + DeRegister 选择性清空），区域图自始至终不用变（门的 Portal region 保持原样），旧门也全程可用。
- 旧存档中已被破坏的区域图：区域图不落入存档，存档+重新载入（或读档）后 `FinalizeLoading` 会按当前 spawned 建筑重建 edificeGrid 和区域；若已按旧 bug 拆掉重建导致新旧两扇门同格，载入后仍需用 dev 工具删掉多余那一扇。

**原地替换步骤**（`FinishInPlaceReplace`，参考 Replace Stuff 的做法，基于 1.7 API 重写）：
1. `GenLeaving.CanBuildingLeaveResources(old, DestroyMode.Deconstruct)` 为真时按 `resourcesFractionWhenDeconstructed`（默认 0.75）计算旧材料返还量，`GenDrop.TryDropSpawn` 掉在旧建筑旁（沿用 `CostListAdjusted(old.Stuff)` 数量）。
2. `old.SetStuffDirect(newStuff)`；清理所有 `StatWorker` 的 `temporaryStatCache` / `immutableStatCache`（反射 `StatWorker` 私有字典，否则 `MaxHitPoints` 等仍用旧材料缓存）；`old.HitPoints = old.MaxHitPoints`；`old.Notify_ColorChanged()`。
3. `CompQuality` 存在且有工人时按施工重掷品质并发制作通知（同原版完工）。
4. `frame.resourceContainer.ClearAndDestroyContents()` 消耗已送达的新材料，`frame.Destroy(DestroyMode.Vanish)` 移除框架；记 `ThingsConstructed` / `ThingsDeconstructed` 记录，播放完工音效。
5. 旧建筑是同一个 `Building` 实例：蓝图/工作台清单、储存设置、派系、房间封闭（墙不破、冰库不断冷）全部保留。

**边界**：
- 建筑 def 不变，所以 `def` 派生的组件/运行状态不受影响；完成时 `old` 若已被毁（被拆/烧毁）则 `FindReplaceTarget` 返回 null，回退原版 `CompleteConstruction` 正常生成新建筑。
- 施工工作量/材料成本沿用原版 Frame（只算新建筑本身的 WorkToBuild 与新材料，不额外收旧建筑拆除工时；旧材料按 75% 返还）。
- 原版不同 def 共享 replaceTags 的替换流程不受影响（`IsSameDefStuffReplacement` 只匹配同 def 不同材料）。
- 只支持通过普通建造菜单把同 def 不同材料蓝图盖在已有建筑上，没有额外加「Replace」设计器按钮。

### 14. 记住资源栏分类展开/折叠状态

**原版机制**（`RimWorld/ResourceReadout.cs` + `Listing_ResourceReadout.cs` + `Verse/Listing_Tree.cs`）：
- 左侧分类资源栏 `ResourceReadout.DoReadoutCategorized` 用 `Listing_ResourceReadout.DoCategory(node, 0, 32)` 绘制；展开/折叠按钮走 `Listing_Tree.OpenCloseWidget(node, indentLevel, openMask)`，点击后 `node.SetOpen(openMask, !flag)`，状态存在 `TreeNode.openBits`（`TreeNode.cs` 私有 int 位掩码），资源栏用 `openMask = 32`。
- `TreeNode_ThingCategory` 挂在 `ThingCategoryDef.treeNode` 上，在 `ThingCategoryDef.PostLoad` 里新建；读档/重载 Defs 时（`PlayDataLoader` 重置流程）会重建或重置，所以状态不随存档保存、每次读档恢复默认（全折叠）。
- 其他树 UI（ThingFilter 等）使用不同的 openMask，不能碰其它位。

**实现**（`ResourceReadoutCollapseStatePatches` + `ResourceReadoutStateComponent : GameComponent`，设置项 `RememberResourceReadoutState` 默认开）：
| 目标 | 类型 | 作用 |
|---|---|---|
| `Verse.Listing_Tree.OpenCloseWidget(TreeNode, int, int)` | postfix | 点击后 `__result` 为真且 `openMask == 32` 时，读 `node.IsOpen(32)` 写入当前 Game 的 `ResourceReadoutStateComponent.SetExpanded(catDef.defName, expanded)` |
| `Verse.ThingCategoryNodeDatabase.FinalizeInit()` | postfix | Defs 热重载重建 TreeNode 后，把存档里的展开集合重新写回所有 `ThingCategoryDef.treeNode` 的 bit 32 |

- `ResourceReadoutStateComponent` 存 `List<string> expandedCategories`（展开的分类 defName），`Scribe_Collections.Look(..., LookMode.Value)` 随存档保存；`ExposeData` PostLoadInit、`FinalizeInit`、`LoadedGame` 都调用 `ApplyState`（对所有分类 `SetOpen(32, expanded.Contains(defName))`，用 `DefDatabase<ThingCategoryDef>.AllDefs`）。
- 旧存档没有该组件时，`Game.FillComponents` 会自动创建空组件 → 全部折叠，保持原版默认；存档里已不存在的分类 defName 在 Apply 时自然被忽略；新开档同样从空列表开始。是**按存档**保存的状态（不同存档各自独立）。

### 15. 管制区域列表顶部「全体」一键设置行

**原版机制**（`PawnTable` / `PawnColumnWorker_AllowedArea` / `AreaAllowedGUI`）：
- 管制 tab（`MainTabWindow_Schedule`，`PawnTableDefOf.Restrict`）、机械族 tab（`MainTabWindow_Mechs`，`PawnTableDefOf.Mechs`，列 `AllowedAreaMech`）、动物 tab（`MainTabWindow_Animals`，`PawnTableDefOf.Animals`，列 `AllowedAreaWide`）共用 `PawnColumnWorker_AllowedArea`（后两者的列 def 继承 `AllowedArea` 的 workerClass）。每个 pawn 行由 `AreaAllowedGUI.DoAllowedAreaSelectors(rect, pawn)` 画一排色块按钮（`null` = 无限制灰块 + 每个 `AssignableAsAllowed()` 的 `Area` 色块），点击/拖动写 `pawn.playerSettings.AreaRestrictionInPawnCurrentMap`。
- 原版只有 shift+点击列头把全表设为 Home / Unrestricted（`PawnColumnWorker_AllowedArea.HeaderClicked`），不能一键设为任意区域。
- 表格布局：`PawnTable.RecacheIfDirty` 缓存 `cachedHeaderHeight = CalculateHeaderHeight()`（各列 `GetMinHeaderHeight` 最大值）；`PawnTableOnGUI(Vector2 position)` 用该高度画各列 header（`new Rect(..., (int)cachedHeaderHeight)`），再从 `position.y + cachedHeaderHeight` 开始 `Widgets.BeginScrollView`。

**实现**（`BulkAllowedAreaPatches`，设置项 `BulkAllowedAreaRow` 默认开）：
| 目标 | 类型 | 作用 |
|---|---|---|
| `PawnTable.CalculateHeaderHeight()` | postfix | 表格含 `PawnColumnWorker_AllowedArea` 列时 `__result += 30`，在表头下方预留「全体」行高度；`CalculateTotalRequiredHeight` / `cachedSize` / scroll viewport 都基于它，自动跟着调整 |
| `PawnTable.PawnTableOnGUI(Vector2)` | transpiler | ① 把各列 header 的 `Rect` 高度参数 `ldarg.0; ldfld cachedHeaderHeight; conv.i4` 替换为 `ColumnHeaderHeight(table, cachedHeaderHeight)`（有区域列时减 30），保证所有 `DoHeader` 重写（`PawnColumnWorker_AllowedArea.DoHeader` 的 ManageAreas 按钮用 `rect.height - 65` 定位）绘制位置与不变量一致；② 在 `Widgets.BeginScrollView` 参数压栈前（viewRect 的 `Rect..ctor` 之后，此时栈为空）插入 `DrawBulkRow(table, position)` |
| `BulkAllowedAreaPatches.DrawBulkRow` | 新方法 | 在预留的 30px 带里画整行：第一列显示「全部」，区域列按与 `AreaAllowedGUI` 完全相同的布局画色块按钮（灰=无限制 + 每个可分配区域），悬停高亮、所有可编辑 pawn 当前区域一致时画 `Widgets.DrawBox(rect, 2)`；点击/拖动把列表中所有可编辑 pawn 的 `AreaRestrictionInPawnCurrentMap` 设为该区域并播放原版拖动音效 |

- 可编辑判定与 `PawnColumnWorker_AllowedArea.DoCell` 一致：`Faction == OfPlayer`、mutant 尊重管制区域（`mutant.Def.respectsAllowedArea`）、机械族须有 overseer、`playerSettings.SupportsAllowedAreas`。
- 按 worker 类型判断（`is PawnColumnWorker_AllowedArea`，覆盖 `AllowedAreaWide` / `AllowedAreaMech`），所以人员（Restrict）、机械族（Mechs）、动物（Animals）三个表以及其他 mod 加了区域列的 PawnTable 自动生效；没有区域列的表（Work/Assign 等）`CalculateHeaderHeight` 不加高、`ColumnHeaderHeight` 不减、`DrawBulkRow` 直接返回，行为与原版一致。
- IL 锚点基于 1.7.5041 实际 IL 校验：header 高度模式仅命中 header 循环里那一次（outRect 是 `add`、viewRect 是 `sub`，不匹配）；`BeginScrollView` 往回最近的 `Rect..ctor` 就是 viewRect 构造。找不到锚点时 `Log.Warning` 并跳过该处修改（不会抛异常）。
- 拖动状态用独立 static `dragging`，不与 `AreaAllowedGUI` 的私有 `dragging` 混用；鼠标按下即生效（与原版一致）。

## 新增功能的标准流程

1. **反编译定位**：在 `/tmp/rwsrc17` 里 grep 关键词找到原版类，读懂门禁/缓存/调用链。
2. **写 patch**：优先 postfix 改 `__result` / 参数；改 `ref` 参数（如 `PawnDrawParms`）用 `ref` 签名。私有成员一律 `AccessTools`。新功能放 `Source/Features/<功能名>Patches.cs`，在 `Source/Bootstrap.cs` 用 `SafePatch(...)` 注册 —— 目标方法/类型不存在（mod 没装或版本变了）时只打 warning 跳过该单个补丁，不会在静态构造里抛异常拖垮整个 mod。
3. **编译**：`cd Source && dotnet build -c Release`（csproj 已改为直接引用 1.7 游戏目录的 `Assembly-CSharp.dll`、`UnityStubs.dll`、Harmony 1.7 和游戏根目录 .NET 10 运行时程序集）。
4. **部署**：`cp -r ../About ../Assemblies "C:/Program Files (x86)/Steam/steamapps/common/RimWorld/Mods/IliyianCustomMod/"`
5. **验证**：游戏内看日志 `[IliyianCustomMod] loaded: ...`；Harmony 冲突会在这里报红。
6. **提交**：`git add -A && git commit && git push`（repo: `iliyian/IliyianCustomMod`，public）。

## 已知未决项

- 机械师编辑 gizmo 未征召时不显示（原版无此门，疑似与其他 mod 交互；备选方案：给 `MechanitorBandwidthGizmo.GizmoOnGUI` 加 postfix 让点击带宽条直接开编辑窗 —— 该 gizmo 不消费点击，安全）。
- mod 设置页打开时游戏暂停，暂停期间场景不重绘属于正常现象；缓存刷新逻辑已让恢复运行后立刻生效。
