# CraftZero ACT 扩展

在 ACT 的 OverlayPlugin 中显示 [CraftZero](https://github.com/Loskh/CraftZero) 的制作建议。插件在 ACT 进程内通过 FFI 直接调用 CraftZero 核心库（`craftzero_inference.dll`），不需要也不使用 HTTP 服务。

```text
FFXIV 封包 / PlayerState ──> CraftEvents ──> 悬浮窗 (overlay/)
                                               │ callOverlayHandler
                                               ▼
                          NativeInference ──FFI──> craftzero_inference.dll
```

## 目录

| 路径 | 内容 |
| --- | --- |
| `src/` | ACT 插件（.NET Framework 4.8）：事件源、制作事件解析、`NativeInference` |
| `overlay/` | OverlayPlugin 悬浮窗页面 |
| `build.ps1` | 构建核心库与插件，打包到 `dist/CraftZeroExtension` |

## 构建

需要 Rust 1.85+、.NET SDK 与已安装 OverlayPlugin 的 ACT。默认 CraftZero 源码位于同级目录 `..\CraftZero-Public-release`。

```powershell
.\build.ps1 -Model <path>\v2r_xp04_nj025_750.safetensors
# 其他位置：-CraftZeroDir <CraftZero 源码> -ActDir <ACT 目录>
```

脚本先以 `catalog,long-crafts,v8-tablefree-default` 构建核心库，再编译插件。插件直接编入 CraftZero 的 C# 绑定 `inference/bindings/CraftZero.cs`，因此两边的 ABI 版本始终一致。

## 安装

1. 将 `dist/CraftZeroExtension` 整个目录放到 ACT 插件目录，在 ACT 中添加 `CraftZeroExtension.dll`。目录内须包含：
   - `CraftZeroExtension.dll`
   - `craftzero_inference.dll`
   - `v2r_xp04_nj025_750.safetensors`（SHA-256 `85d39c1248aabb06b3ed2070ac28c2e38992fde944228744ec11b7f2340b602d`）
   - `raphael_catalog.json`（配方查询）
2. 在 OverlayPlugin 中新建悬浮窗，地址填 `overlay/index.html` 的本地文件地址，例如 `file:///D:/ACT/Plugins/CraftZeroExtension/overlay/index.html`。
3. 悬浮窗状态栏显示 `DLL: 在线` 即可使用。

插件以无表模式（`table_free`）加载冠军模型，常驻内存约 25 MiB。模型只从插件目录加载，不联网更新。悬浮窗仅为查询收藏品档位访问 XIVAPI。

## 授权

代码采用 [AGPL-3.0](LICENSE)。模型权重采用 CC BY-NC-SA 4.0，见 CraftZero 的模型说明。
