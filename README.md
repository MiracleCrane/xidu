# 隙读 Xidu

隙读是一个 Windows 桌面悬浮阅读器。把鼠标放在想阅读的位置，连按三下滚轮即可唤出正文。阅读区透明，只在文字笔画周围加衬底。整页使用同一种字色，随阅读区的主要背景色调整：深底上略亮，浅底上略暗。

## 开始阅读

从 [Releases](https://github.com/MiracleCrane/xidu/releases/latest) 下载并双击 **Xidu.exe**。程序启动后在托盘待命，默认打开内置短篇《末班渡船》。使用 Windows 桌面和 .NET Framework 4.8 或更高版本。

| 操作 | 效果 |
| --- | --- |
| 快速连按三下鼠标中键 | 在指针附近唤出阅读窗 |
| 滚动滚轮，或使用左右方向键 | 翻页 |
| 左键按住并拖动 | 移动阅读窗，松手后继续阅读 |
| 左键轻点、移出阅读区，或按 Esc | 隐藏阅读窗 |
| 右键正文 | 打开章节目录、导入、窗口尺寸和字体设置 |
| 右键托盘图标 | 继续阅读、导入书籍或退出 |

## 书籍与设置

右键打开「文字清晰度」可调整整页字色与主背景的明暗差。默认 22%，向右更清晰，向左更接近底色，旁边的「示例」会即时预览。设置会随阅读进度保存。

支持 TXT、Markdown、EPUB、DOCX 和 FB2。带目录的 EPUB 可以按章名搜索和跳转。识别出的章节以 ◆ 标记，每章从新页开始。TXT 支持常见的 UTF-8、带 BOM 的 UTF-16 和 GBK 中文文本。

阅读进度、书籍路径和显示设置保存在当前 Windows 用户的 `%LOCALAPPDATA%\XiduPageReader\reading.xml`。自动取色在阅读窗可见时工作，临时画面保存在内存中。遇到底层窗口无法提供画面时，沿用上一次采集的颜色。

## 从源码构建

在 Windows PowerShell 中运行以下命令。脚本使用 Windows .NET Framework 自带的 C# 编译器和 WPF 程序集。

```powershell
git clone https://github.com/MiracleCrane/xidu.git
cd xidu
.\build.ps1
.\bin\Xidu.exe
```

## 许可证

[MIT License](LICENSE)
