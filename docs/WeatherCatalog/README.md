# NEX Engine Beta 天气调试数据

调试板首次加载时读 [weather-catalog.json](weather-catalog.json)，按 `weather[].id` 建天气选择器，按 `settings[].id` 建参数索引。要恢复这次导出的数值，载入 [weather-values.json](weather-values.json)。两个文件都使用 UTF-8。所有 ID 区分大小写。

## 文件与用途

|文件|用法|
|---|---|
|[weather-catalog.json](weather-catalog.json)|完整目录。包含中文名称、适用天气、分组、类型、单位、默认值、当前值、范围、前置项和配置地址。|
|[weather-values.json](weather-values.json)|可写参数的完整预设。每个键是参数 ID，每个值保留原类型。|
|[weather-values.schema.json](weather-values.schema.json)|JSON Schema 2020-12。校验预设或部分改动，拒绝未知 ID。`x-group`、`x-unit`、`x-editor`、`x-step`、`x-requires` 供界面取用。|
|[changes.example.json](changes.example.json)|三项独立示例。调高尘卷风复飞率、调低镜头附着物强度、调整中雨接触熔岩时的蒸汽。没有应用到游戏。|
|[weather-parameters.csv](weather-parameters.csv)|带 UTF-8 BOM 的平表，方便搜索和比对。预设导入请用 JSON，保留数值、布尔、列表和空值的区别。|

本次核对覆盖 22 种天气（含晴朗）。1,268 条配置记录中 1,261 条可写、7 条保留。六分量行拆开后，一条记录对应一个控件，合计 1,163 个独立配置地址。993 条记录有明文配置，275 条使用回退值。以后重新导出以 `counts` 为准。

|数据范围|记录数|使用方式|
|---|---:|---|
|传统天气、晴朗与公共排程|299|含 5 组混合机会与成员勾选、雪地时段、冷却、票数、预警和地形限制。详见[天气排程](../天气排程.md)。|
|四种风柱|528|每种 132 条，按各自的 `Weather.枚举名` 读取。其他风柱不会继承龙卷风的修改。|
|电磁风暴|35|排程、声音、狂风、电弧、闪电和雷声。|
|全局气象、云层、界面和水面|89|含逐天气雷达模式、前哨基础喷灰和风向与镜头。|
|型号抗风重量|158|步兵表 79 个，含野生动物。载具表 79 个，含飞行器、舰船和两个保留的飞弹型号。|
|火山、灰云和局部环境|155|包括 21 种非晴朗天气各 6 个火山响应分量。|
|坠机受风|4|坠机质量、参考质量、机体和碎片对全局风的响应。|

## 在 C# 调试板直接读取

把 [WeatherPanelData.cs](../../tools/WeatherCatalog/WeatherPanelData.cs) 单独加入面板工程即可。它只使用 .NET 标准库，读取本地文件，不改游戏状态。下面的示例从项目根目录运行。

```csharp
using Nex.Tools.Weather;

var folder = Path.Combine("docs", "WeatherCatalog");
var data = WeatherPanelData.Load(folder);
var dust = data.ForWeather("DustDevil");
var chance = data["Weather.DustDevil/HelicopterRecoveryChance"];
Console.WriteLine($"{chance.Field.Label} {chance.Value.GetSingle()}%");

var patch = File.ReadAllText(Path.Combine(folder, "changes.example.json"));
var edited = data.WithChanges(patch);
string presetJson = edited.ToPreset();
```

- `data.Weather` 按菜单排序。`ForWeather` 返回该天气相关的所有可写项，保留项仅能通过索引查阅。
- `control.Value` 是当前值，`control.Field.Value` 是加载目录时的原值。根据 `Available` 置灰，`Lower` 和 `Upper` 已合并关联上下限。`Field.Id` 可直接用于保存预设。
- `WithChanges` 校验一批改动并返回新快照，失败时原快照不变。`ToPreset` 仅导出可写值。页面列表可缓存，每次提交一批调整后更新，无需逐帧解析。
- `Root` 提供完整目录，允许另建运行时操作和只读参考页。使用读取器不会自动写入任何游戏配置。

## 接入顺序

1. 读取 `version`，当前为 `1`。天气以 `id` 绑定，显示用 `label`，排序用 `menuIndex`。`Heat` 和 `Smog` 的菜单位置与枚举编号顺序相反。
2. 筛选 `writable`，再按 `appliesTo` 和 `group` 建页面。共用项只保存一份。`requires` 引用其他 ID，可用于提示前置开关或非零强度。父项关闭时保留子项原值。
3. 初始数据用 `value`。覆盖时先检查键是否存在。`0`、`false`、`[]` 和重量字段的 `null` 都有意义。`default` 是引擎默认或继承基准，恢复本次导出的值应使用预设。
4. 按 `kind` 和 `codec` 绑定控件。数字优先使用可手输的滑杆或数值框。`suggestedStep` 只供拖动使用，不能把刚读入的数值强制取整。单位为 `%` 的直升机复飞率填 `60` 表示 60%，单位为比例的镜头内落雷概率填 `0.6` 表示 60%。
5. 把局部改动叠加到完整快照，再检查 `min`、`max` 和跨字段限制。`exclusiveMin` 为真时不含下界。`minId` 指定关联下限，`maxId` 指定关联上限。例如 `MaxSeconds ≥ MinSeconds`、`CoreRadius ≤ ForceRadius`、`ArcMax ≥ ArcMin`。JSON Schema 的扩展字段由接入方或预览器检查。
6. 按 `file + section + key` 合并变更，保留原文件注释、顺序和未修改的值。`origin` 与 `raw` 是当前值的来源及赋值右侧原文，`file` 是建议覆盖目标。`raw = null` 表明该项未显式声明。
7. `applyMode` 分别指向规则重载、场景重载或死亡类型重载。当前工具只做离线预览。正式保存后应重新装载对应规则或重启 Beta。使用输出目录运行游戏时还要更新运行目录的资源副本。

如果面板使用 JavaScript，下面的示例接收已解析且通过校验的目录和局部预设。返回结果保留每个控件的配置地址、当前值和约束。

```js
function controlsFor(catalog, weatherId, preset = {}) {
  if (catalog.version !== 1) throw new Error("无法识别的天气目录版本")
  const rows = catalog.settings.filter(s => s.writable)
  const values = new Map(rows.map(s => [
    s.id, Object.hasOwn(preset, s.id) ? preset[s.id] : s.value
  ]))
  const byId = new Map(rows.map(s => [s.id, s]))
  const active = s => s.requires.every(id => Boolean(values.get(id)) && active(byId.get(id)))
  return rows.filter(s => s.appliesTo.includes(weatherId)).map(s => ({
    ...s,
    value: values.get(s.id),
    available: active(s),
    lower: s.minId ? Math.max(s.min, values.get(s.minId)) : s.min,
    upper: s.maxId ? Math.min(s.max, values.get(s.maxId)) : s.max
  }))
}
```

## 写回格式

|编码|JSON 值|配置文件|
|---|---|---|
|`yesNo`|布尔|`yes` 或 `no`。|
|`bit`|整数|`1` 或 `0`。云层和火山开关使用此格式。|
|`decimal`|整数或小数|英文小数点，不附带百分号或单位。|
|`enum`|字符串|使用 `options` 里的枚举原文，中文显示名见 `optionLabels`。|
|`csv`|字符串数组|英文逗号分隔。空列表写 `Key=`，与删除该行的含义不同。|
|`weight`|小数或 `null`|有效区间 0.01 至 128。`null` 写 `default`，取消该型号的抗风重量覆盖。|
|`csv6`|每个 ID 对应一个数字|按从 0 开始的 `component` 合并，同一配置行依次是蒸汽、结壳提前秒数、保温、风力、沙尘、闪光。|

例如 `climate/Weather/Rain/Steam` 的地址是 `Nex.Game/Assets/Volcanic/eruption-climate.ini` 的 `[Weather] Rain` 第 0 项。把它改为 0.65 时，本次原文 `0.56,1.05,1,0,0,0` 变为 `0.65,1.05,1,0,0,0`。雾霾、极光和电磁风暴当前没有显式行，第一次改动从晴朗基准 `0,0,1,0,0,0` 建立完整行。晴朗本身没有独立的六项覆盖。

`reset=required` 表示该配置存在时必须写入该键。`inherit` 表示恢复上层基础值。`weightFallback` 表示移除抗风重量覆盖。`clearComponent` 只恢复火山响应中的这一列。`engine` 对应引擎内建默认值。若配置分层，删除覆盖行会显露上层值，可能与内建值不同。

## 天气、局内操作与代码参考

- `weather` 给出按钮和启动命令强度、自动强度与时长、预警、视野、雨雪档位、雷达、风浪和声光。`rainLevel`、`snowLevel` 从 0 到 3，−1 为不适用。`flightWindFactor` 乘天气强度并限至 1，另有局部风柱物理。电磁风暴的狂风是表现效果。
- `pools` 记录常温、城市、雪地、沙漠、火山、月面与水陆条件的 24 种组合。`weather[].tickets` 为有陆地和开阔水域时的全天基础票。实时概率按出现时段、地表与风柱占用重新计算。晴朗中签会延长晴天，空池保持晴朗。
- 每个主天气在适用地形有一项 `Mix.地形` 和一项 `MixMembers.地形`。预设中的成员值是枚举名数组，例如 `["Heat","FireWhirl","DustDevil"]`。旧版逐项 `Pair` 概率不能逐项相加，旧预设须先迁移对应键。时长与 `CooldownSeconds` 均按游戏秒计算。
- `runtime` 包含 8 个局内入口，供选择天气、改强度、切风向、立即过渡、启停航电手动控制、风柱选点、云影和穿云光使用。风向 0 向上，顺时针每档 45°。海龙卷选水面，另外三种选陆地。手动控制和启动项 `--weather` 会暂停自动排程。
- `quality` 是五个实际画质档的雨雪、风纹、极光、风柱和镜头水滴预算。`surfaceSamples` 取满强度，分别测干地增湿、干地积雪、满雪融化及饱和地面干燥 1 秒的变化。`pool10`、`pool30`、`pool60` 为白天从干地开始的归一化水位。声音按白天及两路脉冲均为 1 采样，环境光按白色入射光采样。
- `codeReferences` 记录 42 个过渡、伤害、飞行受风和画面预算等代码参数。全部天气的自动排程由 `Weather.Schedule` 和各 `Weather.枚举名` 节控制。NEX Studio 使用 [WeatherSelection.cs](../../Nex.Core/WeatherSelection.cs) 与游戏共用筛选、票数和条件概率计算。
- `weightTemplates` 列出可扩充的型号表及旧图集入口。当前动物用步兵型号表。旧图集名覆盖优先于动物型号，之后才回退到风柱的 `AnimalWeight`。步兵和载具共用型号字典，避免在两表重复登记。新增型号后重新生成目录即可。
- 7 条 `writable=false` 项保留了原始值和原因。四种风柱的 `AnimalHealth` 已不参与当前野生动物扣血。晴朗时雷达跳过天气映射。`v3rocket` 和 `dmisl` 属于飞弹，跳过飞行器捕获。
- 本目录只覆盖自然天气与直接联动。天气控制器超级武器、火山喷发周期和独立昼夜系统各自使用自己的规则。

## 重新生成与验证

在 NEX Engine 项目根目录用 .NET 10 运行。下面的命令依次执行离线自检、生成快照、核对文件、预览局部改动。

```powershell
dotnet run -c Beta --project tools/WeatherCatalog -- --self-test
dotnet run -c Beta --project tools/WeatherCatalog -- --out
dotnet run -c Beta --project tools/WeatherCatalog -- --check
dotnet run -c Beta --project tools/WeatherCatalog -- --preview docs/WeatherCatalog/changes.example.json
```

`--out` 只更新上面五个数据文件。`--out` 和 `--check` 可在后面追加相对项目根目录的输出目录或绝对路径。无参数时只核对。`--check` 一致返回 0，过期返回 2。读取或校验失败返回 1。

`--preview` 接收完整预设或只包含改动 ID 的 JSON 对象。它模拟分节合并、调用游戏读取器，再输出含 `previous` 和 `next` 的逐行差异。没有改动时 `edits` 为空。预览不会写入游戏 INI。`--self-test` 会在独立进程内试写各项边界、验证重量回退及跨字段约束。

工具使用工程中的共用规则、原版单位与建筑导入表和 Beta 覆盖表，并核对相关火山及坠机配置。不会读取玩家存档、运行中手动覆盖或外部安装目录的私人规则。修改字段时先更新 [字段说明源表](../../tools/WeatherCatalog/fields.md)，运行自检后再刷新快照。项目的版本控制只保存源码和开发文档，生成文件可在本机重新生成。
