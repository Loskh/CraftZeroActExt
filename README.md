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

## 日志

- 运行信息和错误写入 ACT 自己的日志（`WriteInfoLog`），前缀 `[CraftZeroExtension]`。
- 求解日志默认开启，可在 ACT 的 `CraftZero` 标签页关闭、设置最多保留的文件数（默认 50，1 到 1000）或打开目录。每次制作在 ACT 数据目录的 `CraftZeroTraces` 下写一个 `yyyyMMdd-HHmmss-fff-<配方ID>.jsonl`，超出数量时在下次制作开始前删除最旧的文件。
- 第一行描述引擎：`v`（格式版本 1）、`client`（`CraftZeroActExt`）、`time`、`model`、`sha256`、`abi` 和 `options`（不含本机路径）。之后每行是一次 `cz_advise_json` 调用，按调用顺序排列：`t` 是距 `time` 的毫秒数，`req` 和 `res` 只写与上一次请求或回答相比变化的部分，失败时以 `err` 代替 `res`。对象逐键递归比较，数组和其他值整体替换，第一次调用写完整内容。两边都不会删去键，把每行依次合并进上一次的值即可还原原样的请求和回答。
- 每行写完立即交给系统，ACT 崩溃时也能保留之前的调用。第一次调用约 3 KB，之后每次约 1 KB，写入在推理后台线程进行。
- 每次制作的第一个请求前，插件调用 `cz_reset` 清空搜索树、配方场景和随机数，模型不重新加载。用相同的 `options` 新建或重置引擎，再按顺序重发还原后的全部请求，即可复现该次制作。无表模式的证书探测在后台线程运行，个别回合可能因时序不同而出现差异。
- 求解日志需要 CraftZero ABI v3（含 `cz_reset`）的核心库和绑定。

## 授权

代码采用 [AGPL-3.0](LICENSE)。模型权重采用 CC BY-NC-SA 4.0，见 CraftZero 的模型说明。
