# 构建与自动测试

构建目标为 Windows 上的 Unity Mono 插件。使用 PowerShell 和支持 C# 12 的 Roslyn；当前验证的编译器为 Microsoft.Net.Compilers.Toolset 4.12.0，运行其 net472 编译器需要 .NET Framework 4.7.2 或更新版本。

## 准备依赖

1. 克隆仓库，进入 `mod/` 目录（以下路径均相对于此目录）。
2. 运行 `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Prepare-Compiler.ps1`。脚本从 NuGet 官方地址下载固定版本，解压到 `.tools/roslyn/`，并输出下载文件的 SHA-256。若下载不可用，可自行准备 Microsoft.Net.Compilers.Toolset 4.12.0，并给构建脚本传入 `-CompilerPath`。本次构建验证使用本地准备好的该版本编译器。
3. 创建 `refs/`，从你自己的适配游戏与已安装加载器中复制编译所需 DLL：
   - `Sinmai_Data/Managed/` 中的 `Assembly-CSharp.dll`、`Assembly-CSharp-firstpass.dll`、`mscorlib.dll`、System/Unity 模块、`AMDaemon.NET.dll` 等；
   - 与该游戏运行时一致的 `MelonLoader.dll`、`0Harmony.dll`、`Tomlet.dll` 及其需要的托管依赖，通常可在 `MelonLoader/net35/`、加载器依赖目录或 `UserLibs/` 找到；
   - 自动测试还需要 `Mono.Cecil.dll` 及 Harmony 依赖。

不要混用不同游戏版本的 DLL。`refs/` 平铺保存这些文件；缺少引用时以编译器提示为准。游戏程序集 MVID 必须为 README 所列版本。仓库不下载、不分发这些第三方依赖。

## 编译

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Build.ps1
```

输出为 `bin/WorldLink.dll`。也可使用外部依赖目录和编译器：

```powershell
.\scripts\Build.ps1 -ReferencesDirectory 'D:\local-dependencies\refs' -CompilerPath 'D:\tools\roslyn\tasks\net472\csc.exe'
```

保留原有 `WorldLink.csproj` / `build.cake` 构建入口。`scripts/Build.ps1` 是无 SDK 时的本地验证入口，编译同一组生产源码，显式生成隐式 using 与版本元数据；测试源码放在仓库 `tests/mod/`，不会编入插件。原 Cake 构建使用 `Libs/` 引用和 Git 版本；本地验证构建使用 `refs/` 引用和 `.14` 版本。不同路径、编译器或依赖可能产生不同 DLL 哈希，不能把文件哈希不同直接当成功能差异。

## 托管回归测试

测试需要把依赖放在本仓库 `refs/` 中，即使编译时使用过外部目录。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Test.ps1
```

脚本只在 `testrefs/` 生成游戏程序集的测试副本（调整 ILOnly 标记并检查方法 IL 语义未改变），不会修改原游戏文件。临时测试文件、日志和编译产物均被 Git 忽略。

| 测试 | 检查数 |
| --- | ---: |
| RecruitSongChecks | 31 |
| LobbyRecruitChecks | 21 |
| LiveScoreChecks | 36 |
| ProtocolChecks | 33 |
| TransportChecks | 122 |
| HookInstallationChecks | 6 |
| ReadyInfoChecks | 40 |
| 合计 | 289 |

测试不运行真实 Unity 渲染。Freedom 闪退、收到房间后白屏、完整四机联机仍需真人游戏环境验证。仓库不配置一个缺少游戏依赖却显示“构建成功”的托管 CI；在拥有合法本地依赖的开发环境执行测试。

## 打包

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Package.ps1
```

`dist/` 输出 ZIP，仅含 `Mods/WorldLink.dll`、`WorldLink.toml` 和 `LICENSE`。脚本不覆盖已存在的包。发布时使用预发布标记，附带 SHA-256 和实际测试范围，勿把备份 DLL 或游戏依赖加入安装包。
