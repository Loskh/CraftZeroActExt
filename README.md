# CraftZero ACT 扩展

在 ACT 的置顶窗口中显示 [CraftZero](https://github.com/Loskh/CraftZero) 的制作建议。插件在 ACT 进程内通过 FFI 直接调用 CraftZero 核心库（`craftzero_inference.dll`），不需要也不使用 HTTP 服务。

```text
FFXIV_ACT_Plugin 封包 / 日志 / 玩家状态 ──> CraftEvents ──> CraftAdvisor ──> HelperForm (WinForms)
                                                                  │
                                                                  ▼
                                    NativeInference ──FFI──> craftzero_inference.dll
```

## 目录

| 路径 | 内容 |
| --- | --- |
| `src/` | ACT 插件（.NET Framework 4.8）：制作事件解析、`NativeInference` |
| `src/Helper/` | 制作助手窗口（WinForms）、状态跟踪与设置 |
| `build.ps1` | 构建核心库与插件，打包到 `dist/CraftZeroExtension` |

## 构建

需要 Rust 1.85+、.NET SDK 与 ACT。默认 CraftZero 源码位于同级目录 `..\CraftZero-Public-release`。

```powershell
.\build.ps1 -Model <path>\<model>.safetensors
# 其他位置：-CraftZeroDir <CraftZero 源码> -ActDir <ACT 目录>
```

脚本先以 `catalog,long-crafts,v8-tablefree-default` 构建核心库，再编译插件。插件直接编入 CraftZero 的 C# 绑定 `inference/bindings/CraftZero.cs`，因此两边的 ABI 版本始终一致。

## 安装

1. 将 `dist/CraftZeroExtension` 整个目录放到 ACT 插件目录，在 ACT 中添加 `CraftZeroExtension.dll`。目录内须包含：
   - `CraftZeroExtension.dll`
   - `craftzero_inference.dll`
   - 一个 `.safetensors` 模型文件（取自 CraftZero 发布包，文件名和校验值见其 `models/manifest.json`）
   - `raphael_catalog.json`（配方查询）
2. 需要 FFXIV_ACT_Plugin，不需要 OverlayPlugin。开始制作时自动弹出置顶窗口，可拖动；ACT 的 `CraftZero` 标签页可设置是否显示、是否仅在制作时显示，并可重置窗口位置。
3. 窗口标题栏显示 `DLL: 在线` 即可使用。标题栏的 ⚙ 打开设置与调试信息，设置保存在 ACT 的 `Config/CraftZeroExtension.config.json`。

插件以无表模式（`table_free`）加载插件目录里唯一的 `.safetensors` 文件，常驻内存约 25 MiB。模型不联网更新。插件仅为查询收藏品档位和下载技能图标访问 XIVAPI，图标缓存在 ACT 的 `Config/CraftZeroExtension/icons`。

## 授权

代码采用 [AGPL-3.0](LICENSE)。模型权重采用 CC BY-NC-SA 4.0，见 CraftZero 的模型说明。
