# 奶蛙桌面舞 · Naiwa Desktop Dance

将 Windows 桌面上的所有 App 图标有序汇聚成「奶蛙」形象，跳完标志性的**前俯后仰大笑 → 回正 → 功夫起手式定格**动作，最后平滑回归原本的桌面顺序。

## 效果演示

![奶蛙桌面舞演示](./demo.gif)

- 🎬 高清 720p 30fps 演示视频：[demo.mp4](./demo.mp4)

## 核心特性

- **1:1 模拟真实桌面（推荐）**：[奶蛙模拟桌面舞.exe](./奶蛙模拟桌面舞.exe) 自动读取本机真实桌面壁纸、所有真实 App 图标与原始位置，60fps 丝滑渲染，完全不打乱真实桌面排列，兼容 Wallpaper Engine 等动态壁纸软件。
- **不乱飞的开始 / 结束动画**：使用**匈牙利算法**计算全局最短无交叉路径，配合径向波纹延迟、三次缓动曲线与文字标签平滑淡入淡出，汇聚与归位井然有序。
- **高辨识度奶蛙形象**：16 控制点 Catmull-Rom 圆润头部轮廓 + 独立双眼与嘴巴表情（大笑 U 形嘴 ↔ 功夫微笑），动作连贯自然。
- **完整还原动作并定格**：站立亮相 → 两轮「弯腰捂肚大笑 ↔ 后仰望天大笑」→ 回正 → **功夫起手式定格** → 收拢蓄力并平滑归位。
- **真实桌面直接控制版**：同时附带 [DesktopDance.exe](./DesktopDance.exe)（基于 `IFolderView2` COM 接口直接操作 Windows 桌面图标）及一键恢复脚本 [恢复桌面图标.bat](./恢复桌面图标.bat)。

## 使用方法

1. 直接双击运行 **`奶蛙模拟桌面舞.exe`**（无需安装 Python 或任何运行库，Windows 自带 .NET Framework 即可运行）。
2. 播放结束后：**左键单击 / 按空格** 可重播，**右键 / 按 `Esc`** 随时退出。

## 从源码编译

Windows 自带 `.NET Framework 4.x` 编译器即可一行编译：

```powershell
# 编译模拟桌面版（推荐）
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /out:奶蛙模拟桌面舞.exe SimulatedDesktopDance.cs

# 编译真实桌面版
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /out:DesktopDance.exe DesktopDance.cs
```

### 录制自定义演示视频

```powershell
.\奶蛙模拟桌面舞.exe /record .\frames 30 1280 720
```
