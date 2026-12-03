# MyFinder 科技感电量皮肤包

给 Windows 桌面无线设备电量小组件做的一套科技感皮肤，8 套内置、随时切换。

基于开源项目 [wushuai0802/myfinder-device-battery](https://github.com/wushuai0802/myfinder-device-battery) 的透明皮肤插件二次开发。

二次开发：**李银川**

## 它是什么

主程序负责读取无线鼠标、键盘、耳机、手柄的电量，本项目负责“长什么样”。

- 皮肤是声明式 JSON，改配色、布局、元素不用改代码
- 内置 8 套皮肤，分 HUD 与仪表两条骨架，每套结构不同，不只是换颜色
- 图标底板统一走鸿蒙式渐变（上浅下深 + 顶部光感勾边），按设备类型固定分色，不随皮肤变化
- 附带单皮肤离屏渲染入口，改完皮肤直接出图看效果，不用反复上桌面

## 皮肤清单

| id | 名称 | 骨架 | 主色 | 说明 |
|---|---|---|---|---|
| `h01-link` | 链路 | HUD · 纵向 | 青 `#22D3EE` | **默认**。L 形角标 + 12 段链路条，信息密度最高 |
| `h02-telemetry` | 遥测 | HUD · 纵向 | 琥珀 `#F59E0B` | 去掉卡片框只留分隔线，数值放大到 23px 主打可读性 |
| `h03-matrix` | 矩阵 | HUD · 2×2 网格 | 品红 `#F472B6` | 两台并排，尺寸压到 320×226，最省桌面 |
| `h04-scan` | 扫描 | HUD · 纵向 | 翠绿 `#34D399` | 每项顶部一道高光线 + 逐段刻度，扫描感 |
| `i01-dual` | 双通道 | 仪表 · 主环 | 冰蓝 `#38BDF8` | 金属底 + 270° 主环，右上角常驻最低电量 |
| `i02-primary` | 主表 | 仪表 · 刻度环 | 橙 `#FB923C` | 大环带 10 格外圈刻度，主次最分明 |
| `i03-triad` | 三弧 | 仪表 · 三列 | 紫 `#A78BFA` | 三列弧阵，多设备自动换行成六宫格 |
| `i04-analog` | 模拟 | 仪表 · 半环 | 钛 `#CBD5E1` | 钛银半环瓦表 + 超大数字，冷硬金属质感 |

图标分类固定色（顺序：鼠标 / 键盘 / 音频 / 手柄 / 耳机 / 其他）：

```
底（浅）  #67ABFF #A57CFF #FFB176 #4BE3A8 #4DD6F0 #64748B
底（深）  #2C68DC #6D3FE0 #EA6E1B #0E9E6E #0891B2 #475569
```

低于 15% 时数值统一转红 `#EF4444` 作为低电警示。

## 使用

1. 安装上游主程序 MyFinder 设备电量
2. 把 `plugin/skins/*.json` 复制到主程序插件目录的 `skins\` 下：
   `<MyFinder 安装目录>\plugins\transparent-skin-widget\skins\`
3. 从主程序打开桌面小组件，右键切换皮肤，插件会自动重载

小组件由主程序拉起才能连上本机只读接口；单独双击 exe 会停在“等待 MyFinder 本机开放接口”，属正常现象。

## 更新

插件自带检查更新与一键升级，不需要用户去仓库手动下载。

- 右键小组件 →「检查皮肤包更新…」打开更新窗口，显示当前版本与最新版本
- 启动后第 9 秒静默检查一次，有新版本弹一条托盘气泡提醒
- 点「立即更新」会从更新源逐文件下载、校验 SHA256、写入用户皮肤目录，完成后自动重新加载皮肤，不用重启插件

更新只替换皮肤 JSON。程序本体（exe）不参与在线更新，升级程序需要整包替换并重启小组件。

### 更新源

`settings.json` 的 `UpdateManifestUrl` 决定更新源，留空则用内置默认值。可以直接写仓库名：

```json
{ "UpdateManifestUrl": "用户名/仓库名" }
```

解析为 `https://raw.githubusercontent.com/用户名/仓库名/main/update.json`；也可以写完整地址（自建源、镜像都行）。

### 清单格式

```json
{
  "schema": 1,
  "version": "0.1.1",
  "publishedAt": "2026-12-03",
  "notes": "本次更新说明",
  "files": [
    { "path": "h01-link.json", "url": "https://…/skins/h01-link.json", "sha256": "…" }
  ],
  "removed": []
}
```

客户端只接受 `*.json`、拒绝路径穿越、限制单文件 8MB，SHA256 不匹配直接中止。

### 发布流程

```powershell
# 1. 改皮肤后出清单与归档
.\tools\Package-Plugin.ps1 -Version 0.1.2 -Repo 用户名/仓库名 -Notes "调整 H02 数值字号"

# 2. 把 update.json 和 skins\*.json 推到仓库 main 分支
# 3. 把 dist\skins-v0.1.2.zip 传到 Releases（供手动下载）
# 4. 客户端下次检查即可看到 0.1.2
```

本地验证更新链路（不需要真仓库）：

```powershell
.\tools\LocalUpdateServer.ps1 -Port 8917     # 另开一个窗口
.\dist\MyFinderSkinWidget.exe --update-selftest http://127.0.0.1:8917/update.json --update-selftest-out D:\tmp\upd
```

## 字体

- 中文：微软雅黑 UI / MiSans
- 英文与数字：Bahnschrift SemiBold（Windows 10 1803 起自带）、Consolas
- 缺失时自动回退系统默认字体，不影响使用，只是字重会变轻

## 构建

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\plugin\build.ps1 -OutputDirectory .\dist
```

需要系统自带的 `csc.exe`（.NET Framework 4.x），不需要 Visual Studio，也不需要联网。
构建会跑自检，覆盖皮肤 schema、模板引擎、路径安全、IPC 等。

## 单皮肤出图

```powershell
.\dist\MyFinderSkinWidget.exe --skin-preview .\plugin\skins\h01-link.json --skin-preview-out .\docs\render
```

会输出 `<id>-dark.png` 与 `<id>-light.png` 两张，用模拟的 4 台设备数据渲染。

## 许可证

AGPL-3.0-only。详见 [LICENSE](LICENSE) 与 [NOTICE](NOTICE)。

本项目基于 wushuai0802/myfinder-device-battery 二次开发，二次开发：李银川。
