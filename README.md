# Route Optimizer

Finds out what your Dyson Sphere Program **interstellar logistics** run short on, why, and what would help. It
also finds **shorter routes** that would free ships and save warpers, even when nothing is short. Fixes take one
click and can be undone.

**Shortcut: Left Ctrl + Left Shift + I** opens and closes the Route Optimizer window. The right Ctrl and Shift
keys don't work for it. It can be changed in the config (`UI.WindowHotkey`).

**中文：** 支持游戏的全部语言（跟随游戏语言自动切换，缺省为英文），见下方 [中文说明](#中文说明)。中文由 AI 语言模型生成，作者不懂中文。快捷键：**左 Ctrl + 左 Shift + I** 打开航线优化器（右侧的 Ctrl 和 Shift 无效）。

Neither this mod nor [Dashboard Alarms](https://thunderstore.io/c/dyson-sphere-program/p/buffy5490/DashboardAlarms/)
depends on the other, but they are designed to work together.

## Features

- **Shortages:** which items' ILS ran dry in the last game minute, how often, and the main reason. For each
  starved planet: where the item comes from now and the nearest planets that have it in stock. Set up routes to
  them, or switch starved ILS to local receive, with one click.
- **Supply planets:** for every item shipped by ILS, what each supplier planet can export (rises with Vein
  Utilization), ships now, and how much its ILS can carry. It says whether more ILS would let it ship more, or
  whether its throughput is already maximized.
- **Route review:** planets getting an item from farther away than they need to. It suggests a nearer supplier,
  with an estimate of the ships freed and warp trips saved.
- **ILS shortage alarm:** a notice (and sound) when an item's ILS run dry.
- **Safe changes:** every change asks first, uses the game's own route and station functions, and can be undone.
  Routes it makes are marked "Added by Route Optimizer" in the game's route screen.
- **Saved** with each save file. **Styled** to match the game's UI.
- **Every language the game offers** (English, Simplified Chinese, French, German, Japanese, Korean, Spanish,
  Russian), following the game's language, with English as the fallback. Everything but English was written by an
  AI language model, best effort (a small note at the foot of the window says so); corrections are very welcome.

## Install

Install from [Thunderstore](https://thunderstore.io/c/dyson-sphere-program/p/buffy5490/RouteOptimizer/) with
**r2modman** (or the Thunderstore app). BepInEx and DSPModSave are installed with it automatically.

To install by hand, copy `RouteOptimizer.dll` to `BepInEx/plugins/RouteOptimizer/`. You also need BepInEx 5 and
[DSPModSave](https://thunderstore.io/c/dyson-sphere-program/p/CommonAPI/DSPModSave/).

## The window (Ctrl+Shift+I)

It has three tabs. Results cover the last game
minute. Give it 2-3 minutes after loading for every column, and about 10 minutes after a change, because new
routes take a while to replace orders already placed.

### Shortages

![The Shortages tab: coal is short because trips are too long; the details explain why and show the supply side and each starved planet](https://raw.githubusercontent.com/Buffylvr/DSPRouteOptimizer/main/docs/screenshots/shortages.png)

![Further down: a starved planet's current sources and the nearest planets with coal in stock, ticked and ready for "Set up routes"](https://raw.githubusercontent.com/Buffylvr/DSPRouteOptimizer/main/docs/screenshots/shortages-routes.png)

- **Short items** (left): every item whose ILS demand slots were dry (under 2% full) at least 1% of the last game
  minute, or with any single ILS dry 10%+ of it, worst first, with the main reason. Items you ignore are hidden
  unless **Show ignored items** is ticked.
- **Details** (right): produced and used per minute, supply stock, and what the main reason means. It also shows
  whether the supplier planets are short of ships, and every **starved planet** (an ILS dry 10%+ of the time):
  - where the item comes from now, and the average distance;
  - the **5 nearest planets with the item in stock**, closest first. Tick the ones you want and press **Set up
    routes**. Routes only take priority on ILS set to route priority "Prioritize" (the ILS default); the window
    tells you if any aren't;
  - if the planet has its own supply of the item, **Set these ILS to local receive** for the starved ILS that
    don't take it locally yet. Only the starved ILS change, never the supply ILS.
- **Remove routes added by Route Optimizer** and **Undo local receive changes** reverse those changes.

Why routes help: a supply ILS serves the stations that want its item in turn, ignoring distance. So a planet can
get its coal from 15 light years away while a full supply sits next door. A route makes the game try that pair
first.

### Supply planets

![The Supply planets tab: two coal planets near their ILS limit (+4 and +3 ILS), the others limited by demand, not their ILS](https://raw.githubusercontent.com/Buffylvr/DSPRouteOptimizer/main/docs/screenshots/supply-planets.png)

For each item shipped by ILS, every supplier planet with:
- its supply ILS, and how full they are;
- how often all its vessels are out, and how often idle vessels are waiting to charge;
- **Can export:** the game's max production at your current research (the Production stats figure, so it rises
  with Vein Utilization) minus what the planet uses itself;
- **Ships now:** what it actually sends to other planets;
- **ILS can carry:** an estimate of the most its supply ILS can move. It counts its vessels not busy with other
  items, full loads, your current vessel speed and the planet's average shipping distance, plus what other
  planets' vessels fetch from it now.

Each planet then gets one of these:

| Status | Meaning |
|---|---|
| **Throughput maximized. More ILS won't help.** | Its ILS can already carry everything it can export. |
| **OK now (x% of what its ILS can carry)... if demand grows past that, about N more ILS would let it ship all of it.** | It can make more than its ILS can carry, but demand, not its ILS, is the limit now. No +ILS yet. |
| **Near its ILS limit (x% used). +N ILS would let it ship all of it.** | Its ILS already move 75%+ of what they can carry, and it could make more. |

+ILS is the gap between what it can export and what its ILS can carry, divided by what one of its ILS can carry
(at most 20 per planet). It only shows for planets near their ILS limit, and only when more ILS would actually
help: the item is short somewhere, or all its suppliers together already ship 75%+ of what their ILS can carry.
If nothing is short and the others have room, a planet near its own limit is told more ILS won't help now. Revisit planets as Vein Utilization goes up: "Can export" rises, and a planet that was
"Throughput maximized" can become one that needs more ILS.

### Route review

![Route review with nearer-supplier suggestions and a route that no longer does anything (example data)](https://raw.githubusercontent.com/Buffylvr/DSPRouteOptimizer/main/docs/screenshots/route-review.png)

Planets that get an item from farther away than they need to, whether or not they are short. New supply
planets, new ILS or a mined-out supplier can leave routes pointing far away while a nearer supplier now exists.

- A suggestion needs a nearer planet with no route yet: at least 2 LY and 25% closer than the average distance
  shipped now, or in the same star system. It must have stock and spare ships (out or charging under half the
  time).
- It must hold for 15 game minutes in a row before it shows.
- Each one shows how many ships it would free and how many warp trips it would save.
- **Make suggestions based on my current vessel speed (Logistics Carrier Engine research)**, on by default:
  - **On:** estimates use your current vessel and warp speed.
  - **Off:** they use the round-trip times measured at **Logistics Carrier Engine level 84** (vessel speed
    25,500 m/s): about 27 s under 1 LY, 34 s at 6-10 LY and 48 s at 15+ LY.
  - With the option on, about 22 s of each round trip stays fixed (docking, take-off, landing, slowing down
    near planets). The rest gets shorter as speed goes up. This split was measured from level 84 to 97: +14%
    speed made trips 2% shorter under 1 LY, 5% at 10-15 LY and 6% at 15+ LY.
- **Add route** adds the nearer supplier.
- **Replace** also switches off (doesn't delete) the planet's routes for that item to farther suppliers, because
  the game takes turns between all routed suppliers.
- **Dismiss** hides a suggestion for good (saved with the game). A button brings dismissed ones back.
- **Never suggest...** stops all suggestions for a planet, its star system or a product (saved with the game). The
  never-suggest list at the bottom of the tab has **Allow again** for each.
- The list stays as it is while the window is open, so it doesn't change while you work through it (**Refresh list**
  takes a new one). After you add, replace or switch off routes and close the window, the tab waits 15 game minutes
  for the ships to settle into the new routes before suggesting again; **Make suggestions now** skips the wait.
- Routes whose suppliers stopped supplying the item, or stayed empty, are listed with **Switch off**.
- **Switch routes back on** at the bottom undoes every switch-off.

### ILS shortage alarm

![The ILS shortage notice: the item, how often its ILS are dry, why, and the worst planet](https://raw.githubusercontent.com/Buffylvr/DSPRouteOptimizer/main/docs/screenshots/notice.png)

Set at the top of the window. It shows a notice, with sound, after two game minutes in a row of either:
- an item's ILS dry more than 5% of the time across the cluster, or
- one planet's starved ILS of it dry 25% of the time or more.

The notice names the worst planet and has **Open Route Optimizer** and **Snooze** buttons. Snooze hides the
notice entirely; while snoozed, the top of the window shows the time left and an **Unsnooze** button. Both thresholds can be
changed. To ignore an item, tick "Don't alarm for this item".

**No room for more ILS:** in Supply planets, tick "No room for more ILS on this planet" under a planet that has no
space left. It stops suggesting more ILS there, for every item, and is saved with the game. Untick it to get
suggestions back.

**No more ILS for an item:** in Supply planets, tick "Don't suggest more ILS for <item> (any planet)" for an item you
won't need more of. No planet gets +ILS suggestions for it, and it is saved with the game.

**Station numbers:** each starved planet lists its starved ILS by the number the game's station window shows
(#planet-station, e.g. #5402-12).

**Orbital Collector off (Hydrogen, Deuterium):** an ILS with Orbital Collector switched off doesn't fetch from gas giant
collectors. When such an ILS runs dry with nothing on the way while collectors have stock, the cause reads "orbital
collectors off" and the details say whether one, some or all of the starved ILS have it off, with their numbers.
Some setups do this on purpose, to use locally made Hydrogen or Deuterium first while another ILS takes collector
supply. Tick "Orbital Collector off on purpose" for one ILS, or the box for all ILS on the planet with it off; marked
ILS are left out of shortages and the alarm. A mark only applies while that ILS's Orbital Collector stays off, so
switching it back on makes the ILS count again. Marks are saved with the game and listed under the item list
("Collectors off on purpose"), where they can be unmarked.

**Orbital collectors** on gas giants count as suppliers (hydrogen, deuterium, fire ice, ...). They have no vessels
of their own: the planets that ask for the item fetch it with their vessels, so they never run out of ships.

**After a fix:** when you set a route or local receive for an item from the window, it leaves the notice at once and
stays out of the alarm for 10 game minutes while its ILS catch up. If it is still short after that, it alarms again
straight away.

**Moving the notice:** drag it by its body to anywhere on screen. The spot is saved and kept from game to game.
Double-click the notice to put it back at the top centre.

**New ILS wait before they count:** an ILS demand slot that is newly built, or newly set to an item, is left out of
shortages and the alarm for its first 10 game minutes (`ILS.NewIlsGraceMinutes`). A planet just pasted from a
blueprint can fill up without setting off the alarm. ILS already there when a save loads count at once.

## Settings

In `BepInEx/config/buffylvr.dsp.routeoptimizer.cfg`:

| Setting | Default | Meaning |
|---|---|---|
| `UI.WindowHotkey` | Left Ctrl + Left Shift + I | Opens and closes the window. |
| `UI.Scale` | 1 | Size of the window and the notice. |
| `UI.NoticePosition` | (empty) | Where you dragged the notice. Empty: top centre. |
| `ILS.Enabled` | true | Watch interstellar logistics. Reads every ILS once a game second. |
| `ILS.NewIlsGraceMinutes` | 10 | Game minutes a new ILS demand slot is left out of shortages and the alarm. 0 = no wait. |
| `ILS.WindowSeconds` | 60 | Length of one measuring window in game seconds; results and the alarm update once per window. |
| `Sound.AlarmVolumePercent` | 50 | Volume of the shortage alarm sound. |
| `Sound.PlayWithSoundOff` | true | Play the alarm even when the game's master or effects volume is down or off. |
| `RouteReview.UseCurrentVesselSpeed` | true | The Route review checkbox: base estimates on your current Logistics Carrier Engine speeds. |
| `RouteReview.ReevaluateMinutes` | 15 | Game minutes the Route review tab waits after you change routes and close the window. 0: no wait. |

## Notes

- Tested on game version 0.10.35.29151.

Report bugs and ideas at <https://github.com/Buffylvr/DSPRouteOptimizer/issues>.

## 中文说明

> **注意：本节及游戏内的中文由 AI 语言模型生成，作者不懂中文。** 如有错误或不通顺之处，欢迎在
> <https://github.com/Buffylvr/DSPRouteOptimizer/issues> 提出更正。

游戏语言设为**简体中文**时，窗口、提示和配置文件说明都会显示中文；其他语言显示英文。如果游戏界面字体没有中文字形，模组会自动改用
Windows 中文字体（微软雅黑等）。

**航线优化器（Ctrl+Shift+I）**：
- **短缺**：哪些物品的星际物流站会断供、断供多久、主要原因，以及每个断供星球的货物来源和最近的 5 个有库存的星球。
  勾选后点击“设置航线”即可创建普通的星球间航线（在游戏航线界面中显示，备注 “Added by Route Optimizer”）。
  如果断供星球本身有该物品的供应，可一键将断供的站设为本地接收（只修改断供的站，不修改供应站）。所有更改都会先确认，并可撤销。
- **供应星球**：每个供应星球的站数、满度、运输船外出和充电时间占比、可运出（游戏最大产能减自用，随矿物利用提高）、实际运出，
  以及站点运力估算。状态说明它先受哪个限制：“运力已足够运出全部产能。增加站点无济于事。”，或产能超过站点运力时需要增加多少个供应站（无论目前是否短缺）。
- **航线检查**：列出从比必要更远的地方获取物品的星球（无论是否短缺）。更近的供应星球需有库存、有空闲运输船且尚无航线，
  并连续保持 15 个游戏分钟才会显示。“根据我当前的运输船速度给出建议（运输船引擎研究）”默认开启：开启时按你当前的运输船速度和曲速估算；
  关闭时使用在运输船引擎 84 级（运输船速度 25,500 米/秒）下按距离实测的往返时间。每次往返约 22 秒不随速度变化（停靠、起降、行星附近减速），其余部分随速度提高而缩短：从 84 级到 97 级（速度 +14%），1 光年以内的往返缩短 2%，10-15 光年缩短 5%，15 光年以上缩短 6%。
  “添加航线”添加更近的供应方；“替换”还会关闭（不删除）到更远供应方的航线；“忽略”永久隐藏该建议（随存档保存）。
  也会列出已失效的航线（供应方不再供应或一直为空），可一键关闭，并可在底部重新开启。
- **星际物流短缺警报**：当某物品在整个星区断供超过 5% 的时间，或单个星球的断供站超过 25% 的时间，连续两个游戏分钟时，
  显示提示并播放声音。两个阈值都可在窗口顶部修改。
  提示可用鼠标拖动到屏幕任意位置，位置会保存并在之后的游戏中保留；双击提示可恢复到屏幕顶部居中。
- **暂停**：点击“暂停”后提示完全隐藏；暂停期间窗口顶部显示剩余时间和“取消暂停”按钮。
- **修复后**：在窗口中为某物品设置航线或本地接收后，该物品会立即从提示中移除，并在 10 个游戏分钟内不再警报，让站点补货；之后若仍短缺，将立即再次警报。
- **物品不再需要更多站**：在“供应星球”中勾选“不再建议为某物品增加站点（所有星球）”，任何星球都不再为该物品建议增加站点，随存档保存。
- **没有空间放置更多站**：在“供应星球”中勾选“此星球没有空间再放置星际物流站”，即不再建议在该星球增加站点（适用于所有物品），随存档保存。
- **站点编号**：每个断供星球列出断供的站，编号与游戏站点窗口一致（#星球-站点，例如 #5402-12）。
- **关闭轨道采集器（氢、重氢）**：关闭了轨道采集器的站不会从气态巨星采集器取货。若此类站断供、无货在途而采集器有库存，原因显示为“轨道采集器已关闭”，详情会说明是一个、部分还是全部断供站关闭了该选项，并列出编号。有些布局是有意这样做的（优先使用本地生产的氢或重氢，由另一个站从采集器取货）。可为单个站勾选“有意关闭轨道采集器”，或勾选该星球所有关闭了此选项的站；已标记的站不计入短缺和警报。标记仅在该站的轨道采集器保持关闭时有效，重新打开后该站会再次计入。标记随存档保存，列在物品列表下方（“有意关闭轨道采集器”），可在那里取消标记。
- **轨道采集器**：气态巨星上的轨道采集器也算作供应方（氢、重氢、可燃冰等），由需求星球派运输船来取货。
- **新站等待**：新建造或新设置物品的星际物流站需求栏位，在最初 10 个游戏分钟内不计入短缺和警报（`ILS.NewIlsGraceMinutes`），
  让刚粘贴蓝图的星球先补货。读档时已存在的站会立即计入。

本模组与 Dashboard Alarms（仪表盘警报）互不依赖，但设计为配合使用。

快捷键使用键盘上的物理按键，与输入法无关；可在 `BepInEx/config/buffylvr.dsp.routeoptimizer.cfg` 中修改。

## Building from source

```
dotnet build -c Release
```

The build references DLLs from your game folder and your BepInEx profile, and none of those DLLs are in this repo.
The default paths are the Steam install location and the r2modman `Default` profile. To use other paths, create a
`Directory.Build.user.props` file (it's git-ignored):

```xml
<Project>
  <PropertyGroup>
    <DSPDir>D:\SteamLibrary\steamapps\common\Dyson Sphere Program</DSPDir>
    <BepInExDir>$(APPDATA)\r2modmanPlus-local\DysonSphereProgram\profiles\MyProfile\BepInEx</BepInExDir>
  </PropertyGroup>
</Project>
```

Offline logic tests (no game needed):

```
cd tests/LogicTests && dotnet run -c Release
```

`package.ps1` builds the Thunderstore zip into `dist/`.

## License

MIT
