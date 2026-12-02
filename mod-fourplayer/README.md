# NyanLink experimental four-machine client

基于 [MuNET-OSS/NyanLink](https://github.com/MuNET-OSS/NyanLink) / WorldLink 的非官方四机联机修改版。目标是**四台电脑，每台仅一位玩家在 1P 登录**。

当前版本：`2.1.0-fourplayer.13`（预发布）。插件文件名仍为 `WorldLink.dll`，游戏内日志名称仍为 `NyanLink 4P`。

> 此版本含针对招募白屏和 Freedom 模式的防护改动，但这些问题尚未在报告问题的电脑上完成回归确认。它不是“所有闪退均已修复”的稳定版。退出阶段继续重连的问题仍存在，详见[已知问题](docs/KNOWN_ISSUES.md)。

## 功能

- 四台独立机器、每台 1P 的成员信息、同步开局、成绩传输和结算名次。
- 游玩时在中央偏下显示实时成绩和进度条：上排 1P/2P，下排 3P/4P，无黑色底板，文字与进度条透明度为 50%。这里的编号是显示槽位，不表示一台电脑登录两个玩家。
- 准备阶段显示昵称、难度、准备状态、当前歌曲/难度的历史最佳成绩，以及按 IconID 加载的本地头像。缺少历史数据与未游玩分别显示。
- 招募列表在游戏线程处理；修正空条目、过期删除索引和客户端释放后的迟到响应问题。
- `.13` 校验招募歌曲、谱面和难度；先构建联机列表再更新显示；Freedom/Course 模式忽略联机招募。

## 适用环境

| 项目 | 当前适配范围 |
| --- | --- |
| 系统 | Windows x64 |
| 游戏 | 开发时使用的 SDEZ 1.70 构建，Unity 2018.4.7f1 |
| 加载器 | MelonLoader 0.6.4 |
| 游戏程序集 MVID | `24f6a64f-2eeb-42d4-b6f9-ae17d637d569` |
| 联机方式 | 普通模式，四台机器，每台只登录 1P |

程序会检查适配的游戏程序集。仅版本名称相同不能保证程序集、曲包和其他插件兼容。所有玩家需要相同插件版本，并拥有联机歌曲及所选难度对应的资源。

本仓库不提供游戏本体、曲包、Unity/MelonLoader 等第三方 DLL、账号存档或卡号，也不包含联机服务端。连接房间需要可用且兼容的大厅与中继服务。

## 安装与更新

1. **完全退出 `Sinmai.exe`**。更新时不要覆盖仍在运行进程中映射的 DLL。
2. 把旧 `WorldLink.dll` 与现有 `WorldLink.toml` 备份到 `Mods` 以外的目录。
3. 此上游审查草稿尚未发布安装包，请进入 `mod-fourplayer/` 并按[构建说明](docs/BUILDING.md)自行构建；GitHub 的 “Source code” ZIP 是源码，不能直接安装。
4. 将文件放置为：

```text
Package/
├── Sinmai.exe
├── WorldLink.toml
└── Mods/
    └── WorldLink.dll
```

5. 升级时保留自己已配置的 `WorldLink.toml`。首次安装可从 `config/WorldLink.toml` 复制模板。
6. 启动游戏，在 `Package/MelonLoader/Latest.log` 中确认显示 `NyanLink 4P v2.1.0-fourplayer.13` 且初始化成功。

分发包只包含 DLL、配置模板和 MIT 许可证。无需安装开发测试工具；此插件不会代替你配置读卡器。保留现有实体刷卡设置即可。

## 配置

配置在 `Package/WorldLink.toml`，与 `Sinmai.exe` 同级。

```toml
LobbyUrl = "https://link.mumur.net:20100"
Debug = false
```

| 字段 | 说明 |
| --- | --- |
| `LobbyUrl` | 兼容的大厅服务地址。示例是继承的第三方地址；本项目不运营该服务，也不保证其可用性。 |
| `RelayUrl` | 可选，中继地址覆盖项；一般保持未设置，由大厅提供连接信息。 |
| `Debug` | 调试日志开关，日常使用建议 `false`。提交日志前应脱敏。 |

所有参与机器应连接同一大厅。不要直接复制其他机器的卡号、账号配置或机器身份；重复的联机身份可能导致加入失败。

## 四人联机步骤

1. 每台电脑只用 1P 登录，进入**普通模式**。
2. 房主选择所有参与者都有的普通歌曲，创建店内联机招募。
3. 其他三台电脑在联机分类中选择该房间加入。
4. 在准备页核对玩家、难度和准备状态；所有人完成准备后开始歌曲。
5. 游玩中查看实时达成率，结算时核对四人的成绩和名次。

Freedom/Course 为本版的独立游玩模式，不提供四机联机。不要使用轻量测试客户端的结果替代四台真实游戏的兼容性验证。

## 测试与限制

- `.12` 曾完成一台真实游戏 + 三个轻量协议客户端的开局、游玩、结算验证，并验证不同成绩对应 1st–4th；这不是四台真实游戏的完整验证。
- `.13` 的七组托管自动检查共 **288 项通过**，涵盖协议、传输、成绩模型、准备信息、招募处理及模式隔离。
- 本仓库整理后的构建与测试脚本会再次验证这些检查；它们不启动 Unity 原生渲染，也不代表已完成 `.13` 的真实四机回归。
- 已知退出重连错误和白屏/Freedom 回归状态见[已知问题](docs/KNOWN_ISSUES.md)。

## 故障排查

| 现象 | 检查方式 |
| --- | --- |
| 找不到房间/不能加入 | 核对大厅地址、网络、插件版本、各机 1P 登录状态和机器身份。 |
| 提示招募歌曲不可用 | 对照歌曲 ID、难度和本地资源。`.13` 的 `[NyanLink Recruit]` 会记录 `localSongs` 与 `localNotes`；缺一首歌不等于整个曲库为空。 |
| 收到招募后白屏 | 保留当次日志，注明是否在加入前发生、普通/Freedom 模式、其他插件版本。不要仅凭提示重新安装曲包或清空存档。 |
| 状态栏没有显示 | 查看 DLL 是否实际加载、初始化是否失败、是否误放多个版本。 |
| 头像或历史成绩缺失 | 本地可能没有对应 IconID 资源，或对方没有提供该歌曲/难度历史。历史值不是实时成绩。 |

日志位置：

- `Package/MelonLoader/Latest.log`
- `Package/Errorlog/` 中对应时刻的 `.log` 或 `AquaMaiErrorReport_*.zip`

出错后**先复制日志，再重启**，避免 `Latest.log` 被覆盖。白屏不一定生成崩溃报告。公开提交前删除卡号、账号标识、机器标识、私人地址、令牌及个人昵称等信息。

## 开发与贡献

见[构建与自动测试](docs/BUILDING.md)、[贡献说明](CONTRIBUTING.md)和[变更记录](CHANGELOG.md)。`src/` 保留现有 `.13` 插件逻辑；此次仓库整理不宣称新增了游戏修复。

默认关闭的本地测试控制代码见 `src/LocalTestControl.cs`。只有主动创建 `Package/UserData/WorldLinkControl/enabled.flag` 才启用；普通安装不需要此标记。不要公开卡文件或将测试控制目录共享给不信任的用户。

## 来源与许可证

采用 [MIT License](LICENSE)，保留 `Copyright (c) 2025 Azalea`。

这个实验客户端的源码快照基于用户提供的 WorldLink 插件恢复、修改和整理，再作为独立目录加入上游分支。它尚未逐项重构整合进原有 `mod/`。上游为 [NyanLink](https://github.com/MuNET-OSS/NyanLink)，其来源包括 [WorldLink](https://github.com/MewoLab/worldlinkd)。提交草稿不代表上游认可或正式发布，详见 [NOTICE](NOTICE.md)及[整合状态](docs/UPSTREAM_REVIEW.md)。游戏和第三方依赖的授权独立适用。
