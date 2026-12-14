# SnapPaste

[简体中文](README.md) · Windows 10/11 x64 · MIT · Preview

Photograph a handwritten page on your phone and press **Ctrl + V** on Windows. You can also send plain text or an image from your phone clipboard.

## Quick start

1. Clone the repo or choose **Code → Download ZIP** and extract it.
2. Run **SnapPaste.exe** at the repository root. No build, account or phone app is required. This preview is unsigned. Check the source before running it.
3. On a trusted network that allows devices to reach each other, scan the QR code. Use Safari on iPhone or Chrome on Android.
4. Tap **拍照** to take a photo or long-press the smaller control to paste. Press **Ctrl + V** on Windows.

The interface is in Chinese. Each QR code expires in 60 seconds. A successful transfer ends the session. SnapPaste exits without a background service and does not save incoming photos as files. The clipboard retains the last item until cleared or replaced. EnableHotkey.cmd optionally creates a desktop shortcut for **Ctrl + Alt + P**.

Camera controls, clipboard image support and automatic tab closing depend on the device and browser. Text is limited to 1 MiB. Images are converted to JPEG with a maximum long edge of 2560 pixels.

## Network and privacy

Local mode works offline. School and guest networks may isolate devices. Check the selected adapter and firewall permissions on trusted private networks. Never share a live QR code. It contains the session key.

Uploads use AES-256-CBC with HMAC-SHA256. **Local mode serves the page over HTTP.** A passive observer cannot directly read the payload, but an active attacker could change the page before encryption. Use trusted networks only. Traffic metadata may remain visible.

Optional experimental remote mode uses a Cloudflare Quick Tunnel. Download [cloudflared 2026.12.0 for Windows x64](https://github.com/cloudflare/cloudflared/releases/download/2026.12.0/cloudflared-windows-amd64.exe), rename it to cloudflared.exe and place it next to SnapPaste.exe. Select the Cloudflare option. The app checks the pinned SHA-256 before launch. HTTPS delivery of the web page requires trust in Cloudflare.

## Build and test

Use Windows x64 with .NET Framework 4.8, Node.js 22 or 24, npm and Python 3.12. The build fetches pinned dependencies from NuGet and npm. Run in PowerShell from the project root.

~~~powershell
.\build.ps1
node tests/check.cjs
python -m pip install -r tests/requirements.txt
python tests/check.py
~~~

Build output goes to dist. The bundled executable has a separate checksum in SHA256SUMS. Tests use synthetic data and a loopback receiver without changing the system clipboard. Mobile Chromium emulation covered image and text uploads. Physical device controls and the public tunnel still need real-world testing.

[MIT](LICENSE) · [QRCoder](licenses/QRCoder.txt) · [Noble](licenses/Noble.txt)
