# iap2loc-mac

基于 [D1ngtalk/iap2loc](https://github.com/D1ngtalk/iap2loc) 的 macOS 专用版本，通过蓝牙 iAP2 协议为自有 iPhone 提供定位模拟功能，支持本地 Web 控制台、单点定位、路线模拟和收藏。

## 下载与使用

目前提供 Apple Silicon 版本：[下载最新 DMG](https://github.com/instaer/iap2loc-mac/releases/latest)。

1. 退出其他 iap2loc 实例，将 DMG 中的 App 拖入「应用程序」，启动并允许蓝牙访问。
2. 打开 [Web 控制台](http://127.0.0.1:8737/)，或在同一局域网的其他设备访问 `http://Mac的局域网IP:8737/`。
3. 保持 iPhone 解锁、亮屏，并打开「设置 → 蓝牙」。刷新设备列表，选择目标 iPhone。
4. 如果系统要求配对，在 Mac 和 iPhone 两端核对相同数字码后确认。
5. 配置本地 MFi 身份后连接设备；认证成功并收到定位订阅后，即可尝试定位模拟。

> 首次配对若手机没有弹窗，可尝试通过 USB 连接并信任 Mac 后再次配对。配对完成后可无线重连。USB 是否为首次配对的必要条件尚未确定。设备列表包含系统历史配对记录，不代表设备一定在附近。

## MFi 认证

安装包不内置 MFi 身份。需要将获授权使用的以下文件保存在 Mac 本地同一目录，并在 Web 控制台填写该目录：

- `certificate.p7b`：MFi 证书链
- `identity.pk8`：MFi 私钥

首次输入目录后点击「保存」（或直接连接时自动保存），以后启动自动恢复。更换目录后再次保存即可；清空目录并保存可移除配置。只保存路径，不复制证书或私钥。MFi 身份直接从配置目录读取，程序不做 Mac 硬件绑定。文件存在不代表证书有效或认证成功。控制台支持局域网访问且无登录验证，请在可信网络使用。

无需重新编译，请勿将私钥上传至 GitHub。未配置身份时只能测试蓝牙连接及 iAP2 识别，无法完成 MFi 认证。

## 测试状态

已在 Apple Silicon Mac mini（macOS 26.6.2）及 iOS 26.3、27.3 上完成以下测试：

- ✅ 双端蓝牙配对、RFCOMM 连接、iAP2 握手及设备识别
- ✅ 收到 MFi 证书请求；iOS 26.3 无线重连
- ✅ 手机设备识别优化、重复连接防护及失败会话清理
- ⏳ MFi 身份认证及实际定位效果尚未验证

定位未生效或停止后未恢复时，可尝试关闭 iPhone 定位服务约 10 秒再开启。该方法在原版实测有效，本修改版尚待验证。

详细记录：[蓝牙连接测试 #1](https://github.com/instaer/iap2loc-mac/issues/1) · [认证兼容性 #2](https://github.com/instaer/iap2loc-mac/issues/2)。

## 构建与许可

使用 [GitHub Actions](https://github.com/instaer/iap2loc-mac/actions) 在 macOS ARM64 环境构建（.NET 10），自动打包 DMG、校验签名并执行本地配置持久化测试；正式 Release 仅在明确触发发布时创建。安装包采用 ad-hoc 签名，未经 Apple 公证。

遵循原项目 GPL-3.0 许可证，仅用于自有设备的合规测试。
