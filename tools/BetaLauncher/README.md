# NEX Engine Beta 测试版

2026-12-24 · Windows x64 · 仅供获授权的测试者使用

## 运行性能测试

在本仓库的 Releases 中下载同一版本的三个文件，放进同一个可写的空文件夹。建议至少留出 10 GB 空间。

- `NEX-Beta-20261224-win-x64.zip.001`
- `NEX-Beta-20261224-win-x64.zip.002`
- `Join-NEX.cmd`

双击 `Join-NEX.cmd` 合并文件并校验 SHA-256。出现 Verified 后完整解压生成的 ZIP，运行 `NEX-Beta\启动测试.exe`。也可用 7-Zip 直接解压第一个分卷。需要 Windows 10 或 11，显卡驱动需支持 Direct3D 12 和功能级别 11_0。

先用自动画质进入综合试验场，观察 10 秒，再移动和缩放镜头 50 秒。若卡顿，可用极低画质复测。坦克压测为双方各 2,000 辆坦克同时交火。按 F9 切换性能面板，按 Alt + F4 结束本次测试。启动器会在本地生成报告，请自行决定是否把报告分享给邀请你测试的人。

## 阅读与编译源码

仓库按工程的 Git 规则仅跟踪源代码、工程定义、工具和开发文档。需要编译时请从本次发布下载 `NEX-Engine-Source-20261224.zip`，其中附有规则、编译所需的数据及源码导读。该文件与 GitHub 自动生成的 Source code 压缩包内容不同。运行完整游戏还需要相应素材。

本目录另附本次测试启动器源码和分卷合并脚本。在 Windows 的 PowerShell 中，切换到本目录后可执行以下命令编译启动器。将生成的 exe 放在测试包的 Game 文件夹旁。

    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /target:winexe /optimize+ /codepage:65001 /out:启动测试.exe Launcher.cs
