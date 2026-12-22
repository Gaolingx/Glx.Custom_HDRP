# DLSS光线重建DLL文件下载指南

## 🧑‍💻 User

nvngx_dlssd.dll在哪下载

---
## 😀 默认助手 (7)

## 一句话结论

`nvngx_dlssd.dll` 是 **DLSS 光线重建（Ray Reconstruction）** 的模型库（文件名末尾的 `d` 表示 Denoise），不是系统 DLL。**优先从 NVIDIA 官方或 NVIDIA 数字签名的原版渠道获取**，不要去 dll-files 之类的 DLL 站。

## 推荐下载渠道（按安全程度排序）

| 渠道 | 链接 | 说明 |
|---|---|---|
| **NVIDIA 官方 GitHub 仓库**（最权威） | 文件页：`https://github.com/NVIDIA/DLSS/blob/main/lib/Windows_x86_64/rel/nvngx_dlssd.dll`<br>直接下载：`https://raw.githubusercontent.com/NVIDIA/DLSS/main/lib/Windows_x86_64/rel/nvngx_dlssd.dll` | 仓库中直接托管了 `nvngx_dlssd.dll`（约 48 MB），对应最新 SDK 版本（目前为 **310.9.16**），Releases 里也有 Windows Demo 压缩包：`https://github.com/NVIDIA/DLSS/releases/tag/v310.9.16` |
| **TechPowerUp · DLSS Ray Reconstruction DLL 专页** | `https://www.techpowerup.com/download/nvidia-dlss-3-ray-reconstruction-dll/` | 保存了从 3.5.0 到 310.9.16 的所有历史版本 zip（如 `nvngx_dlssd_310.9.16.zip`），每个文件都附带 MD5/SHA1/SHA256，且全部为 NVIDIA 数字签名的原版。**需要某个特定旧版本时选这里** |
| **TechSpot** | `https://www.techspot.com/downloads/7544-nvidia-dlss-files.html` | 同样提供 NVIDIA DLSS 系列 DLL 下载，可作备用 |
| **直接从游戏目录复制** | 游戏安装目录里的 `nvngx_dlssd.dll` | 任何支持 DLSS 光线重建的游戏（如《赛博朋克 2077》《心灵杀手 2》等）安装目录里都自带这个文件，直接复制即可 |

## 更省事的工具（可选）

<details>
<summary><b>DLSS Swapper</b>：开源图形化工具，自动下载并替换游戏里的 DLSS 文件</summary>

- 地址：`https://github.com/beeradmoore/dlss-swapper`（8k+ star，GPL-3.0，活跃维护）
- 能自动扫描本机游戏、列出当前 DLSS 版本，并一键下载或替换 `nvngx_dlss.dll`、`nvngx_dlssg.dll`、`nvngx_dlssd.dll`
- 想升级或降级游戏内 DLSS 版本时，比自己手动找文件方便得多

</details>

## 使用与安全提示

<details>
<summary>替换 DLL 前值得了解的事项</summary>

1. **先备份**游戏目录中的原 `nvngx_dlssd.dll`，然后才覆盖同名文件。
2. **验证数字签名**：右键文件 → 属性 → 数字签名，应能看到 NVIDIA 的签名；TechPowerUp 页面提供的校验值也可通过 PowerShell `Get-FileHash` 核对。
3. **它是 64 位文件**，只适用于 Windows x64，放进 `System32` 或 `SysWOW64` 是错误做法；这个文件只应放在游戏目录里。
4. **不要混淆三个文件**：`nvngx_dlss.dll` = 超分辨率，`nvngx_dlssg.dll` = 帧生成，`nvngx_dlssd.dll` = 光线重建。普通 DLSS 超分游戏里没有 `dlssd` 是正常的。
5. **反作弊游戏谨慎手动替换**（部分联网游戏可能把替换 DLL 视为修改游戏文件）；用 DLSS Swapper 或只在单机游戏里替换更稳妥。
6. DLL 替换成功后，光线重建需要**游戏本身支持**且有光追场景，游戏内才会真正启用该功能；如果下载的是原文件，也可以直接覆盖，无需其他操作。

</details>
