# NEX Engine Beta · 单位与建筑技能面板

运行 `启动技能面板测试.cmd` 会打开常规 Beta 的 `--mode skills` 场景，预选己方兵营。面板在右侧建造栏左边。按数字 1 左侧的 `~` 键可在工厂生产页与精简指令页之间切换。改选其他单位后回到默认页。普通对局中先选中己方单位或建筑，观察模式不显示面板。

选中己方单位或建筑，战场右下角会显示名称、生命条和可用指令。金色字母是快捷键，鼠标悬停显示用途、费用或禁用原因。需要目标的指令会显示准星，左键确认，右键取消。再次按同一目标指令也可取消。

| 选中对象 | 操作 |
| --- | --- |
| 可移动单位 | M 选择目的地。地面和海上单位可按空格停止 |
| 武装单位 | T 选择攻击目标，按住 Ctrl 可指定地面或友方 |
| 可部署步兵、基地车、直升机 | D 展开或收起、展开基地、降落或起飞 |
| 运输单位 | F 卸载。直升机需先降落 |
| 潜艇、幻影坦克、航母 | X 切换潜深、打开伪装轮盘或甲板轮盘 |
| 有弹药的战机 | X 在机位选挂载，C 切换对空或对地武器 |
| 矿车、工程师、间谍 | H 自动采矿。V 指定占领或渗透的敌方建筑 |
| 己方建筑 | K 维修、L 出售。进入工具模式后，左键点击建筑执行，右键退出。出售会拆除建筑 |
| 建造场 | D 选择打包后的目的地，Q 和 W 切换建筑和防御侧栏 |
| 生产建筑 | P 设置集结点。点击产品或按角标键下单，Shift 最多下五单，右键产品撤销本厂最后一张同类订单 |
| 超级武器建筑 | V 在充能完成后选择目标。进度条与侧栏共用充能状态 |

混编队伍会合并相同指令，只让具备能力且当前可以执行的成员响应。多个按钮使用同一个键时，角标只显示在当前响应按键的按钮上，其余按钮仍可点击。X 优先选择可用的潜艇、伪装、挂载、甲板指令。轮盘打开时，可按 X 或右键关闭。

## 修改面板

编辑桌面 `NEX Engine\rules\Skills.ini`，保存后运行 `run-beta.cmd` 重新编译。使用引擎内部类型名，如美国大兵是 `gi`，盟军兵营是 `barracks`。未指定的类型分别继承 `DefaultUnit` 和 `DefaultStructure`。类型段可以单独覆盖技能授权和面板列表。以下例子给重装大兵换一个将部署排在首位的面板。

```ini
[ggi]
Skills=SkillMove,SkillStop,SkillAttack,SkillDeploy
UI.CommandSets=GuardianOrders

[GuardianOrders]
UI.Buttons=BtnDeploy,BtnMove,BtnStop,BtnAttack
```

- `Skills` 和 `UI.CommandSets` 分别引用技能段与面板段。多个面板按书写顺序合并，`UI.Buttons` 指定按钮排列。工厂可以用 `UI.Products=No` 隐藏自动生成的产品区。
- 按钮段的 `UI.Skill` 绑定技能，`UI.Hotkey` 接受字母或 Space，`UI.Text` 是悬停说明。A、S、G 留给镜头和调试，Q、W、E、R、K、L 是侧栏共用键。生产图标依照阵营产品顺序使用 Z、X、C、V、B、N、M、H、D、F、T、Y。
- `Skill.Name` 是显示名，`Skill.Command` 和 `UI.Icon` 是本项目的指令和矢量图标名。可用名称见 `Nex.Game/SkillCatalog.cs` 的 `SkillCommand`。产品图标与侧栏使用相同的单位资源。
- 面板不会给没有能力的单位增加武器或载员槽。新增指令需要在代码中补充实例条件、执行逻辑和图标。仅更改顺序、快捷键和说明时可直接改 INI。

## 从 Kratos 移植的本地面板逻辑

NEX 的 `Nex.Game/CommandUI.cs` 和 `SkillCatalog.cs` 使用了用户提供的 Kratos `CommandUI.cpp` 和 `SkillUI.cpp` 的本地面板配置与排布逻辑。战场坐标以建造栏左边的可用区域为准。

- `UI.Group` 分组，`UI.Priority` 越大越优先。同组以优先级最高的面板为主，同级优先取 `UI.StackMode=Add`。主面板设置 `UI.Combine=Yes` 或 `UI.StackMode=Add` 时合并同组按钮。NEX 使用统一网格布局。
- `UI.Slot1` 到 `UI.Slot32` 支持用逗号分隔候选。选取首个可用按钮，全部禁用时保留第一个可见按钮。`UI.Buttons` 补入空槽，同一按钮只出现一次。
- `UI.ScreenAnchor` 支持 TopLeft、TopCenter、TopRight、MiddleLeft、BottomLeft、BottomCenter、BottomRight。`UI.X` 和 `UI.Y` 定义偏移，越界时会限制在战场内。使用 `UI.Layout`、`UI.Columns` 和 `UI.Spacing` 控制排布。按钮固定为 72×64 个界面单位，按窗口尺寸缩放。
- `[SkillUI]` 下的 `UI.FocusKey=192` 控制本地面板循环。按钮的 `UI.Action` 可用 CastSkill、OpenSet、Back、Cancel 和 Nothing。OpenSet 通过 `UI.CommandSet` 进入子页，Back 回退一层，Cancel 回到顶层。`UI.Description` 可单独设置悬停说明。

只移植了本地指令面板相关逻辑。全局面板、多阶段法术、通用技能冷却与充能、自动施法、AE 效果器和 CommandLink 尚未移植。现有超级武器充能、武器切换和工厂队列直接使用 NEX 游戏内的状态。
