# iap2loc macOS test

基于 D1ngtalk/iap2loc（GPL-3.0）：https://github.com/D1ngtalk/iap2loc

本仓库只维护 macOS。iOS、Android、Windows 构建及客户端已移除。保留 TCP 调试传输、本地 Web 控制台、地图、路径和收藏。

## Apple Silicon 临时测试版

1. 私有仓库 Releases 中下载最新 **macOS connection test** 的 DMG，或在 Actions 中下载相同构建产物。
2. 退出旧版 iap2loc，再将 `iap2loc-mac-test.app` 拖到应用程序。它使用独立的包名和配置目录（不会覆盖旧版）。
3. 运行并允许 macOS 蓝牙权限；需要时在系统设置 > 隐私与安全性批准打开。控制台地址 http://127.0.0.1:8737/ 。
4. 保持当前 iPhone 解锁、亮屏并停留在「设置 > 蓝牙」页面（不是控制中心）。刷新设备后核对「设置 > 通用 > 关于本机 > 蓝牙」地址。列表是系统配对记录，不等于实时附近设备；手机类别、自定义名称及 iAP2 缓存记录用于优先排列，其他已配对设备仍可选。
5. 点击连接，等待蓝牙配对（如系统要求）、RFCOMM、iAP2 识别和 MFi 认证。首次配对时仅在双方确实出现相同数字码并由用户核对后确认。如果手机没有出现提示，不要盲目确认 Mac 端。错误在设备区和日志中显示，不保留失败连接的历史卡片。只有收到认证成功和定位订阅后才显示相应状态；最终在 iPhone 地图中实测。

如果旧版正在运行，请先退出，否则本地 8737 端口会冲突。可在活动监视器结束 iap2loc 进程。

## 首次配对与实机验证（2026-12-27）

Mac 的底层已配对记录可能包含历史设备，但不代表双方当前拥有有效的经典蓝牙配对关系。若首次连接出现 RFCOMM 超时（约 30 秒），且系统日志记录数字比较请求后配对失败（实测 result 734），优先处理系统配对；无需更换 MFi 身份或盲目修改连接超时。

- 先保持 iPhone 解锁、亮屏、蓝牙设置前台，确认选择的是自己的设备。首次配对要求用户在两端核对相同数字码。
- 如果双端提示未出现，可在用户同意下用 USB 正常连接并信任 Mac，以便观察 iPhone 系统配对日志。第五、六轮在此条件下由独立 RFCOMM 对照程序成功触发双端配对；尚未确定 USB 是否为首次配对的必要条件，也未验证 App 能否独立完成所有首次配对场景。
- 正常配对成功后，两端系统蓝牙「我的设备」可出现彼此。保持该配对关系，无需清除全部蓝牙记录、重置网络或变更安全设置。SE3 已验证拔除 USB 后仍可通过本 App 无线重连。

已验证的测试构建：[test-macos-51961344549-1](https://github.com/instaer/iap2loc-mac/releases/tag/test-macos-51961344549-1)，Apple Silicon Mac mini / macOS 26.6.2 (25G83)。

| 实机阶段 | SE3 / iOS 26.3 | 主 iPhone / iOS 27.3 |
| --- | --- | --- |
| 系统正常双端配对 | 通过 | 通过 |
| RFCOMM channel 1 实际打开 | 通过 | 通过 |
| iAP2 link ready | 通过 | 通过 |
| IdentificationAccepted | 通过 | 通过 |
| 收到 MFi 证书请求 | 通过 | 通过 |
| 拔 USB 后无线重连 | 通过 | 本轮未验证 |
| MFi 身份认证及实际定位 | 未验证 | 未验证 |

详见 [Issue #1 第六轮脱敏报告](https://github.com/instaer/iap2loc-mac/issues/1#issuecomment-8097944722)。上述结果不代表 MFi 认证通过或定位已经生效；本轮没有提供任何身份材料，也未发送定位数据。

## 身份材料与测试范围

本仓库的完整 DMG 不包含 MFi 身份，认证仍走原始协议；未配置身份可以测试至 iAP2 链路/识别阶段，不能保证定位功能。拥有合法认证身份时，在网页的身份目录字段选择本地 `identity.pk8` 与 `certificate.p7b` 所在目录即可，绝不需要上传到 GitHub。

临时 Release 另提供 ABI 兼容的 `libiap2macbt.dylib`，用于独立验证蓝牙连接修正。它不含身份，也不改变已有程序中的认证提供器；换模块只能验证原程序的连接流程，不会更新原程序内嵌的网页界面。请仅用于有权使用的软件和认证身份，保留原安装备份。

## 核查步骤

优先读取已配对设备的系统 iAP2 SDP 缓存；如有有效 RFCOMM channel ID，直接通过 IOBluetooth 打开通道（系统负责必要的底层连接）。没有缓存时，限时尝试 ACL，记录启动返回值、回调结果、isConnected 和耗时，再查 SDP；即使 ACL 状态未确认也可尝试系统 SDP。只有实际 RFCOMM 通道打开才判定传输成功，MFi 及定位验证保持原流程。

```sh
./iap2loc devices
./iap2loc run --transport bt --mac AA:BB:CC:DD:EE:FF --probe --connect-timeout 35
```

## 独立 RFCOMM 诊断（第三轮）

`iap2loc-bt-probe` 是独立编译的原生诊断程序，同时位于测试 App 的 Contents/MacOS 和 Release 附件。只用于本机已配对的、用户明确选择的目标设备，不发送 iAP2 负载或使用 MFi 身份。独立进程/主线程 Foundation runloop 可帮助区分 App 桥接问题与系统通道问题。它不是新的定位模块。

关闭正在运行的 iap2loc 后分别使用下列模式；每次单独启动进程，外部设置 85 秒超时，不要并发连接。

- `cached-sync`：使用已缓存的 iAP2 SDP 记录，尝试同步打开，和第二版异步路径对照。
- `fresh-sdp-only`：主动请求 ACL 与目标 UUID 的 SDP 查询；记录回调、前后 service record handle/channel/cache age。
- `fresh-sync` / `fresh-async`：仅在 SDP 查询回调成功且记录存在时继续连接，因此不把超时后的旧缓存误认为新结果。
- `cached-async`：独立进程复现第二版的缓存异步路径。

使用方法（在 App 的 Contents/MacOS 目录运行，地址仅本地输入，不提交到 GitHub）：

```sh
./iap2loc-bt-probe cached-sync AA:BB:CC:DD:EE:FF
```

优先记录 RFCOMM 是否真实打开；命令同步调用可能由系统长时间阻塞，因此应在独立进程中进行并由外部限制时长。不能凭服务记录或 ACL 确认可用性。CI 仅检查编译、签名、CPU 架构与帮助命令，实机探测必须在 Mac 上执行。

## 构建

GitHub Actions 的 macos-15 ARM64 运行器安装 .NET 10，编译原生动态库、运行协议测试、打包 self-contained app 并 ad-hoc 签名。随后校验 DMG、签名、架构、CLI、Web 页面与 API，上传 Artifacts，并在成功后创建临时 Pre-release。本包未经过 Apple 公证；不要全局关闭 Gatekeeper。无真实 iPhone 蓝牙环境的 CI 无法验证真实 ACL、SDP、RFCOMM、MFi 与定位结果，必须本机验收。

本仓库保留 GPL-3.0 许可证，DMG 附带构建对应源码。
