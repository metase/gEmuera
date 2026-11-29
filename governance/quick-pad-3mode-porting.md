# 快捷面板三态 + 画幅缩放记忆 · 移植说明

> 上游基线：`dev @ 9131667`（1.11-dev，2026-11-29）
> 补丁：`patches/quick-pad-three-modes.patch`（10 个提交合并；也可用 `0001`–`0010` 逐个 `git am`）
> 进化记录：`governance/evolution-log/2026-11-29-quick-pad-three-modes.md`

## 一、改了 6 个文件

| 文件 | 性质 | 规模 |
|---|---|---|
| `scripts/EmueraContent.QuickPad.cs` | **新增**（可整体覆盖） | ~248 行 |
| `scripts/EmueraContent.ContentScaleMemory.cs` | **新增**（可整体覆盖） | ~112 行 |
| `scripts/EmueraContent.cs` | 接线（4 处标记 + 3 处调用） | +59 行 |
| `scripts/Panels/QuickButtons.cs` | 追加（枚举 + 属性 + 一行加载） | +40 行 |
| `scripts/Panels/OptionWindow.cs` | 追加（三态下拉 + 事件） | +38 行 |
| `assets/lang/{zh_cn,en_us,jp,default}.txt` | 各 +5 行文案 | — |

另有 7 个**既有文件**的 `.uid` 补齐（Godot 4.7 首轮 import 生成），与本功能无逻辑关系，
若目标仓库已存在同批 `.uid` 可整段跳过。

## 二、四个接线点（`grep -rn "QUICKPAD-3MODE"` 全部可定位）

| # | 位置 | 插入内容 |
|---|---|---|
| 1/3 | `SetLastButtonGeneration(int)` 开头 | 非 Auto 模式分流：写 `lastButtonGeneration` → `RefreshQuickInputGate()` → `RebuildFixedQuickPad()` → `return` |
| 2/3 | `OnQuickTogglePressed()` 整体 | 改为 `CycleMode()` 驱动；切模式时清两套缓存 |
| 3/3 | `SubmitQuickButtonInput(string,long)` 开头 | 固定模式分支：旧代际 return、同代同帧去重、`OnButtonPressed` 后 return（不隐藏面板） |
| 4/4 | `OptionWindow` Quick 分组末尾 | 三态 `OptionButton` + `OnQuickPadModeSelected` |
| 附带 | `_Ready` 末尾 | **无**（恢复逻辑走 `_Process`，见下） |
| 附带 | `_Process` 开头 | `TickContentScaleRestore();` |
| 附带 | `SetContentScale` / `ApplyContentScaleValue` | 各加一行 `PersistContentScale(...)` |

## 三、新版本迁移步骤

```powershell
git switch -c ai/quick-pad-three-modes-<新版本>
git am D:\ProgramDev\patches\000*.patch     # 或 git apply --3way quick-pad-three-modes.patch
```

若 `EmueraContent.cs` 冲突（该文件「只减不增」，上游改动频繁，冲突概率最高）：

1. 放弃该文件的自动合并，保留新版本原文；
2. 按上面表格的 4 个标记点，把 `[QUICKPAD-3MODE]` 段落手工插回；
3. 两个新增文件直接覆盖，无需改动。

若 `QuickButtons.cs` 冲突：只需保留「枚举 + `QuickPadModeKey` 常量 + `ConfiguredMode`/`CycleMode`
属性 + `EnsureSettingsLoaded` 里那 5 行读取」，其余结构按新版本。

## 四、验收（迁移后必跑）

```powershell
$env:PATH = "D:\ProgramDev\dotnet;" + $env:PATH
$env:DOTNET_ROOT = "D:\ProgramDev\dotnet"
dotnet build gemuera-c#.csproj -nodeReuse:false -m:1     # 必须 0 错误
```

功能验收：

1. 游戏内点「快捷」图标：关闭 → 固定 → 自动 → 关闭；
2. 固定模式：4 个纵排键（`移动[400]` 等），点击后面板不消失、不重复提交；
3. 自动模式与改前完全一致（面板暂时收起、下一批再出现）；
4. 调整「缩放」，退出重进：比例自动恢复；
5. `settings.cfg` 出现 `[Display] QuickPadMode` 与 `[GameContentScale] <游戏目录名>=<比例>`。

## 五、已知限制（迁移后仍存在，不是回归）

- `差分[1]`/`差分[2]` 这类以 `[数字]` 结尾的普通按钮会被当作 0/1/2 号固定键；
- 不同游戏**目录同名**时缩放记忆互相覆盖；
- 设置页三态下拉**不跟随**快捷钮切换（曾尝试同步，因 `OptionButton.Select()` 触发信号回环导致面板异常，
  已回滚；要做需加重入保护）。
