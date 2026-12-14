# SnapPaste · 随手拍

[English](README.en.md) · Windows 10/11 x64 · MIT · 预览版

手机拍一页手稿，电脑按 **Ctrl + V** 粘进 AI 对话框。也可以只传一段文字或一张已复制的图片。

## 电脑发到手机

先在电脑复制文字或图片，再点「发送电脑剪贴板到手机」。扫描新二维码后，手机点一次「接收」即可尝试写入。默认选择局域网。支持 PNG 剪贴板写入的 HTTPS 页面会显示「复制图片」。普通局域网页面直接显示原图，请长按图片复制或保存，也可点「下载原图」。电脑提示已送达仅代表图片到达手机。文字复制也取决于浏览器。不会自动切换到外网。请勿把二维码交给他人。扫码后手机会预取并解密本次内容，点击接收才写入剪贴板。返回或刷新可取消尚未被领取的内容。每次仅发送按按钮时的快照，不会持续读取剪贴板。若失败，请重新生成二维码。此功能使用模拟剪贴板测试，尚未完成 iPhone 真机验证。

## 手机发到电脑

1. 在 GitHub 选 **Code → Download ZIP** 并解压，或用 Git 克隆仓库。
2. 双击根目录里的 **SnapPaste.exe**。无需编译、登录或安装手机 App。程序未签名，运行前请确认来源。
3. 手机和电脑接入允许互访的可信局域网。用系统相机扫码，在 Safari 或 Chrome 打开。
4. 点 **拍照** 并确认，或长按下方小字选择 **粘贴**。发送后回到电脑按 **Ctrl + V**。

一次传一项，成功后退出。每个二维码有效 60 秒，刷新会废弃旧码。程序不常驻，不主动将照片保存到磁盘。Windows 剪贴板会保留最后一项，直至被替换或清除。可选运行 EnableHotkey.cmd，在桌面创建 **Ctrl + Alt + P** 启动快捷方式。移动程序后需删除旧快捷方式再创建。

## 手机和网络

- iPhone 推荐 Safari，安卓推荐 Chrome。浏览器可能弹出权限提示、相机选择器或保留成功页。图片粘贴取决于系统和输入法。若扫码应用内打不开，改用系统浏览器。
- 同一 Wi-Fi 也可能禁止设备互访。请检查二维码是否过期、电脑选中的网卡和专用网络防火墙规则。不要为此关闭防火墙。
- 局域网无需互联网。通过顶部的滑动选项卡切换网络。跨网返回 429 时请稍后再试，连续刷新无法解除限流。程序会先验证临时网址再显示二维码，连接复用至退出或切回局域网。跨网为可选实验功能，使用临时 Cloudflare Quick Tunnel。下载 [cloudflared 2026.12.0 Windows x64](https://github.com/cloudflare/cloudflared/releases/download/2026.12.0/cloudflared-windows-amd64.exe)，改名为 cloudflared.exe 放在主程序旁，再选跨网传输。程序会校验指定版本的 SHA-256，其他版本不会启动。此组件不随仓库分发。
- 剪贴板文字按纯文本发送，上限 1 MiB。照片及粘贴图片会转为 JPEG，长边最多 2560 像素，不适合无损归档。

## 隐私边界

二维码含本次密钥，请勿分享或发布真实截图。手机用 AES-256-CBC 加密，HMAC-SHA256 校验。回执代表浏览器报告完成，不保证目标应用支持粘贴。没有明文上传选项。

**局域网页面通过 HTTP 加载。** 加密可防止被动监听者直接读到上传内容，但能篡改页面的人可能在加密前获取原文。只在可信网络使用。跨网模式由 Cloudflare 提供 HTTPS 页面转发，需要信任该服务。连接时间、流量大小等元数据仍可能可见。避免传输密码等高敏感信息。

## 开发与验证

在 Windows x64 安装 Node.js 22 或 24、npm 和 .NET Framework 4.8 后，在仓库根目录使用 PowerShell。首次构建需要访问 NuGet 和 npm。

~~~powershell
.\build.ps1
node tests/check.cjs
node tests/receive.cjs
python -m pip install -r tests/requirements.txt
python tests/check.py
~~~

构建输出在 dist 目录，测试需 Python 3.12。测试使用合成数据和回环网络，不改系统剪贴板。根目录的便携版独立于构建输出，校验值见 SHA256SUMS。推送后 GitHub Actions 会重新构建并上传测试通过的构建产物。

已在 Windows 上进行本机回环测试，并在 Chromium 手机模拟环境中测试图片和文字上传。真实手机的摄像头、系统粘贴菜单和公网隧道仍需实机验证。

项目采用 [MIT](LICENSE)。第三方声明见 [QRCoder](licenses/QRCoder.txt) 和 [Noble](licenses/Noble.txt)。
