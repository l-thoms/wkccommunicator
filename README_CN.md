# WKC Communicator
[English](./README.md)

<p align="center">
    <img src="./Resources/Images/banner.png" width="600">
</p>

WKC Communicator 是 [WKC 协议](https://github.com/l-thoms/wkc-develop-guide) BLE 控制端的参考实现，并未针对某一特定硬件。只要头壳能支持 WKC 协议，均可正常通信。本项目是使用 .NET MAUI 开发的 Android 应用。

## 功能

- **设备发现与连接**：扫描广播中的 WKC 兼容设备，保存已连接的设备，并区分已保存、仅对话与附近设备。
- **卡片式设备列表**：将设备显示为扩列卡片，可配置标题、显示的卡片信息与封面图样式。
- **按键控制**：方向键、OK、菜单与返回，用于操作头壳界面。
- **设备属性表**：读取快捷操作表与设置表，写入设备接受的值，并反馈每一次写入的结果。
- **快捷对话**：与佩戴 WKC 协议兼容的头壳 kiger 通讯；是否可用由设备决定。
- **配对与验证**：连接后的协议验证；设备要求时弹出验证码输入框；支持对已保存设备重新验证。
- **设备操作**：断开连接、请求提权、删除已保存设备（带确认）。
- **头壳固件调试**：验证采用 WKC 协议的头壳固件是否符合协议要求。

## 快速上手

1. 打开应用并授予蓝牙/定位权限，应用会自动开始扫描。
2. 在"附近设备"中选择目标设备并连接。
3. 设备要求配对时输入 PASSKEY，随后自动进行协议验证。
4. 在设备页使用按键，在聊天页与使用者交流，在设备设置页查看与修改属性表。
5. 工具栏按钮进入偏好设置，可调整设备视图（经典/卡片、卡片信息、封面图样式）。

## 常见问题

**扫描不到设备？**
确认头壳处于广播且可连接状态、蓝牙已开启；在需要定位权限的 Android 版本上，确认已授予定位权限并打开系统定位开关。

**设备面板提示协议版本问题？**
设备广播的版本超出控制端已知范围，或设备报告的最低版本高于其当前版本。应用仍会尝试连接，但可能被拒绝或不稳定；需要通过升级固件或应用解决。

**聊天不可用？**
是否可用由设备决定，设备面板会显示其状态。

## 从源码构建

前置条件：

- 项目所针对的 .NET SDK 与 `maui-android` 工作负载（见 `WkcCommunicator.csproj` 的 `TargetFrameworks`）：
  `dotnet workload install maui-android`
- 与项目和 CI 匹配的 JDK 与 Android SDK（见 `.github/workflows/release.yml`）

构建与发布：

```bash
# 调试构建
dotnet build WkcCommunicator.csproj -f <target-framework> -c Debug

# 发布构建，签名后的 APK 输出到 bin/Release/<target-framework>/publish/
dotnet publish WkcCommunicator.csproj -f <target-framework> -c Release
```

`<target-framework>` 为项目文件中声明的 Android 目标框架（例如 `net10.0-android`）。

### 签名

发布包必须始终使用同一密钥签名，否则新版本无法覆盖安装。项目从以下环境变量读取签名信息，未设置时回退到调试密钥：

| 变量 | 含义 |
| --- | --- |
| `KEYSTORE_PATH` | keystore 文件路径 |
| `KEYSTORE_ALIAS` | 密钥别名 |
| `KEYSTORE_KEYPASS` | 密钥口令 |
| `KEYSTORE_STOREPASS` | keystore 口令 |

发布工作流会从仓库 Secrets 还原 keystore、执行发布、用 `apksigner` 校验 APK 是否带有该证书，然后创建发布。

### 图标

图标不在运行时绘制。`tools/IconPack` 在构建期扫描源码中的图标引用（`utils:IconImage` 附加属性、`{utils:Icon ...}` 标记扩展、`IconsHelper.GetIcon(...)`），从内置图标字体渲染出位图。使用图标时必须通过上述写法之一显式引用；引用了字体中不存在的图标名会导致构建失败。

## 许可证与第三方组件

本项目采用 **GNU GPL v3.0** 许可，详见 `LICENSE`。第三方组件保留其原始许可：

| 组件 | 许可 |
| --- | --- |
| [Plugin.BLE](https://github.com/dotnet-bluetooth-le/dotnet-bluetooth-le) | Apache License 2.0 |
| [Material Symbols](https://github.com/google/material-design-icons) | Apache License 2.0 |
| [CommunityToolkit.Maui](https://github.com/CommunityToolkit/Maui)、[CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | MIT |
| [SkiaSharp](https://github.com/mono/SkiaSharp)（仅构建期图标工具使用） | MIT |
| [PeachImage](https://github.com/jhaygood86/PeachImage) | MIT |

## 致谢

感谢各位探索头壳改造的前辈们，无论是视野、风扇还是锁扣等方面的增强与改造，都为本项目及协议的持续更新注入了源源不断的动力。欢迎各位智能头壳开发者选择以本协议作为模板，探索如何让 Kigurumi 头壳变得更为智能，共同推进 Kigurumi 技术的不断演进。