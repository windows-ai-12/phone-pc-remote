# Phone PC Remote · 远程助手

**用手机浏览器远程控制你的 Windows 电脑** —— 纯局域网直连，不走任何第三方服务器，代码开源。

- 电脑端：单文件 C# 程序（托盘常驻 + 深色小窗口 + 内置网页控制台），一个 exe 拷走就能跑
- 手机端：**浏览器直接打开电脑地址即可**，不需要装 App（附带可选的无密码版 APK）
- 当前版本：**v1.2**

---

## ✨ 功能一览

| 功能 | 说明 |
|---|---|
| 实时画面 | 后台持续抓屏，静止画面自动跳帧省流量；流畅 / 高清两档 |
| 画质双开自检 | 两档都开时自动测网络，带宽不够只弹提醒，不限制使用 |
| 触控即鼠标 | 手指按在哪鼠标就到哪，松手即点击，双指缩放 / 滚动 |
| 虚拟键盘 | 屏内可开合，打开时自动让出画面区域，不遮挡内容 |
| 侧栏菜单 | 圆形按钮，竖屏贴右中、全屏时移左下，只放键盘 / 画质 / 适配 |
| 断线友好提示 | 电脑断网或休眠时，手机端给出明确提示并断开，不残留连接 |
| 免密码直连 | 同一局域网直接进，不再有 PIN 输入框和密码文件 |
| 开机自启 | 电脑端窗口内一键开关 |
| 零外设依赖 | 无摄像头、无声音回传、无虚拟声卡驱动需求 |

> 相比 v1.1：删除摄像头、删除声音回传（含 8898 端口与声卡混音依赖）、删除访问密码（电脑端与 App 端全部清空）、页面凭证从 URL 改为 `X-App-Key` 请求头、窗口缩到 300×122。

---

## 📦 电脑端（RemoteBridge）

### 直接使用

1. 双击 `RemoteBridge.exe`，程序常驻托盘（关闭窗口 = 最小化到托盘，服务不中断）
2. 主窗口显示内网地址，例如 `192.168.10.105`，点「复制」得到 `IP:8899`
3. 手机连同一个路由器，浏览器打开该地址即可控制

### 编译（Windows 自带 .NET Framework 4.0，无需安装任何工具）

```bat
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /codepage:65001 /target:winexe ^
  /out:RemoteBridge.exe /win32manifest:app.manifest /win32icon:remote_bridge.ico ^
  /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
  Program.cs
```

产物是单个 exe（约 120 KB），无运行时依赖。

### 接口

| 路径 | 说明 |
|---|---|
| `/` `/remote` | 网页控制台（浏览器直接进） |
| `/api/check` | 连通性检查，返回 `{"ok":true}` |
| `/api/screen` | 当前画面（JPEG），响应头带 `X-SW / X-SH / X-Seq` |
| `/api/input` | 鼠标 / 键盘事件 |

---

## 📱 手机端

**方式一（推荐）**：手机浏览器打开 `http://<电脑IP>:8899`，加到桌面即可，不装任何东西。

**方式二**：安装 `远程助手.apk`（WebView 套壳，免密码版），填电脑内网地址后直连控制台。

> App 只申请联网权限（`android.permission.INTERNET`）。部分国产系统会把「读取应用列表」显示为默认开启，那是系统设置项，不是本 App 申请的，可以关掉，不影响使用。

### App 编译（需要 JDK 8+ 与 Android build-tools）

```bash
aapt2 link -o base.apk -I android.jar --manifest AndroidManifest.xml --java gen
javac -source 8 -target 8 -bootclasspath android.jar -encoding UTF-8 -d classes src/com/winremote/app/MainActivity.java
d8 --lib android.jar --release --min-api 24 --output dexout classes
# 将 classes.dex 打入 base.apk，zipalign 对齐后 apksigner 签名
```

---

## 🔒 安全提示（重要）

- 本工具能完整操作你的电脑，**只在可信局域网（家里 / 办公 WiFi）里用**
- 不要再把 8899 端口映射到公网；确需外网访问请自行加 VPN
- 一旦电脑断网或休眠，控制端会立刻提示断开，不会把连接挂在半路
- 不要用它控制未经授权的电脑

---

## 📄 许可

允许学习、研究、个人使用；**禁止商用**；**禁止用于未经授权的远程控制**。

---

## 🙏 说明

个人项目，AI 辅助开发。欢迎提 issue、报 bug。
