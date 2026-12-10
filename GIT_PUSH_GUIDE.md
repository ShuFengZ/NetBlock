# 推送到 GitHub 操作指南

> 本文档供 AI 助手（或其他工具）在执行「提交并推送到 GitHub」任务时直接调用。
> 目标仓库：`https://github.com/ShuFengZ/NetBlock.git`
> 默认分支：`main`
> 项目路径：`D:\CSharpForWork\NetBlock`

---

## 0. 关键前置知识（必读，避免踩坑）

本项目历史上踩过以下坑，**必须**遵守：

1. **git 可用性**：本项目会话运行在 Git Bash（bash）中，`git` 直接可用。若在 PowerShell 中遇到 `git` 无法识别，先执行：
   ```powershell
   $env:Path += ";C:\Program Files\Git\bin;C:\Program Files\Git\cmd"
   ```
2. **中文提交信息**：优先直接 `git commit -m "中文信息"`（仓库历史提交均为正确中文）。若某次会话出现乱码（`鍙` 等），改用唯一可靠方案：用写文件工具把中文提交信息写入临时文件（保证 UTF-8），再 `git commit -F 临时文件`，用完立即删除。
3. **暂存方式**：优先 `git add -u`（只暂存已跟踪文件的改动）或 `git add 指定文件`。`bin/`、`obj/`、`.vs/`、`*.user`、`dist/` 下二进制（exe/config/zip）均已被 `.gitignore` 排除；`dist/NetBlock/README.txt`（使用说明源文件）例外，是跟踪的。
4. **新文件不会自动进提交**：`docs/images/` 截图、新源文件等未跟踪文件需 `git add <文件>` 显式加入。`git status --short` 里 `??` 条目提醒别遗漏。
5. **远程可能已同步**：先查 `git status`。如果工作树干净、本地与 `origin/main` 同步，说明改动已推送，**不要重复提交**，直接告知用户。
6. **运行中的实例会锁定 exe，且是提权进程杀不掉**：NetBlock 的 manifest 声明 `requireAdministrator`，用户开着它时是**提权进程**，普通权限会话 `Stop-Process` 会拒绝访问——**不要尝试杀用户的进程**。`dotnet build` 报 MSB3021 / MSB3027（`NetBlock.exe` 被占用）说明编译本身已通过、只是无法覆盖输出，验证编译可输出到临时目录：
   ```powershell
   $out = "D:\CSharpForWork\NetBlock\obj\_build_check"
   dotnet build NetBlock.csproj -c Release -v q --nologo -p:OutputPath=$out -p:AppendTargetFrameworkToOutputPath=false
   Remove-Item -Recurse -Force $out
   ```
   或请用户退出程序后再重试主构建。
7. **dist 重打包的坑**（分发改动时重打 `dist\NetBlock-1.0.0.zip`）：
   - `Compress-Archive` 对正在运行的 exe 是独占读，会失败；且 `-Force` 会**先删旧 zip**，失败后旧包就没了。可靠流程：先用 `Copy-Item`（读共享，可拷贝运行中的文件）拷到暂存目录再压缩：
     ```powershell
     $stage = "D:\CSharpForWork\NetBlock\obj\zipstage"
     Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
     New-Item -ItemType Directory -Path $stage | Out-Null
     Copy-Item "bin\Release\net48\NetBlock.exe","bin\Release\net48\NetBlock.exe.config","dist\NetBlock\README.txt" $stage
     Compress-Archive -Path "$stage\*" -DestinationPath "dist\NetBlock-1.0.0.zip" -Force
     Remove-Item $stage -Recurse -Force
     ```
   - zip 须由 **Release** 输出打包（`dotnet build NetBlock.csproj -c Release`）。本项目**零第三方依赖**，无任何 DLL，三件即可：`NetBlock.exe` + `NetBlock.exe.config` + `README.txt`。
8. **push 时凭据警告无害**：输出中可能出现 `git-credential-manager.exe: No such file or directory`（用户级 `credential.helper` 指向 WorkBuddy 便携 Git 的失效路径），凭据实际由系统级 `manager` 助手取得，**推送本身成功**，不用处理；除非用户要求修复（`git config --global --unset credential.helper` 只删失效的用户级配置，保留系统级 `manager`）。
9. **提交信息尾部**：按本仓库惯例，提交信息末尾加：
   ```
   Co-Authored-By: Claude <noreply@anthropic.com>
   ```

---

## 1. 标准推送流程

### 步骤 1：检查状态

```bash
cd "D:\CSharpForWork\NetBlock" && git status --short && git status -sb | head -2
```

处理分支情况：
- **无输出且 `## main...origin/main` 无 ahead/behind** → 已全部推送，告知用户"无需重复操作"并结束。
- **有 `M` / `??` 条目** → 继续步骤 2。
- **`## main...origin/main [ahead N]`** → 本地有未推送提交，直接跳到步骤 4（push）。

### 步骤 2：组织提交信息

中文提交信息，首行为一句话摘要（本项目惯例：中文、无前缀），空一行后列要点。写入方式见前置知识第 2 条。

### 步骤 3：暂存并提交

```bash
cd "D:\CSharpForWork\NetBlock" && git add -u && git add <新文件...> && git commit -m "提交标题

- 要点一
- 要点二

Co-Authored-By: Claude <noreply@anthropic.com>"
```

> 新增文件（新截图 `docs/images/*.png`、新源文件等）`git add -u` 不会包含，需显式 `git add <文件>`。

### 步骤 4：推送

```bash
cd "D:\CSharpForWork\NetBlock" && git push
```

如果 push 被拒（`! [rejected]` / non-fast-forward）：
```bash
git pull --rebase
git push
```
> 除非明确必要，不要用 `git push --force`。修正已推送的提交信息用 `git commit --amend` + `git push --force-with-lease`。

### 步骤 5：验证

```bash
cd "D:\CSharpForWork\NetBlock" && git --no-pager log -1 --pretty=format:'%h %s' && echo "" && git status -sb | head -2
```

确认：
- 提交信息显示为**正确中文**（不是乱码）。
- 工作树干净、与 `origin/main` 同步。
- 输出给用户：提交哈希、提交信息、涉及文件数、推送区间（如 `7918d8c..a1b2c3d main -> main`）。

### 步骤 6（按需）：UI / 分发改动时重打 dist 包

exe 内容有改动的提交，推送后按前置知识第 7 条流程重打 `dist\NetBlock-1.0.0.zip`，并向用户报告包内三件的大小。zip 不入 git，无需提交。

---

## 2. 常见问题排查

| 现象 | 原因 | 解决 |
|------|------|------|
| `git` 无法识别 | PowerShell 会话未加载 PATH | `$env:Path += ";C:\Program Files\Git\bin;C:\Program Files\Git\cmd"` |
| 提交信息乱码（`鍙` 等） | 命令行传中文被损坏 | 写 UTF-8 临时文件 + `git commit -F`，用完删除 |
| 编译报 MSB3021 / MSB3027 exe 被占用 | 用户正运行 NetBlock（提权进程）锁住 `bin` 输出 | **不要杀进程**（普通权限杀不动提权进程）；用 `-p:OutputPath=临时目录` 验证编译，或请用户退出后重试 |
| `Stop-Process` 拒绝访问 | 目标是提权运行的 NetBlock | 同上，绝不尝试；请用户自己退出 |
| `Compress-Archive` 失败且旧 zip 消失 | 独占读运行中的 exe + `-Force` 先删旧包 | 按"暂存目录 Copy-Item → 压缩"流程重打（前置知识第 7 条） |
| push 输出 git-credential-manager 报错 | 用户级 credential.helper 指向失效的便携 Git 路径 | 无害，推送已成功；除非用户要求修复 credential.helper |
| 工作树干净但用户要求推送 | 改动已提交并推送 | 查 `git log origin/main`，告知无需重复推送 |
| push 被拒 non-fast-forward | 远程有新提交 | `git pull --rebase` 后重试 push |
| 新加的文件没进提交 | 只用了 `git add -u` | 对新文件显式 `git add <文件>` 后 amend 或补提交 |

---

## 3. 一次性模板（复制即用）

```bash
# 1. 状态检查
cd "D:\CSharpForWork\NetBlock" && git status --short && git status -sb | head -2

# 2. 暂存（新文件需显式 add，如 docs/images/*.png）
git add -u

# 3. 提交 + 推送（若中文乱码改用 commit -F 临时文件）
git commit -m "提交标题

- 要点

Co-Authored-By: Claude <noreply@anthropic.com>" && git push

# 4. 验证
git --no-pager log -1 --pretty=format:'%h %s' && echo "" && git status -sb | head -2
```

---

## 4. 项目 git 配置备忘

- 全局用户名 / 邮箱：以 `git config user.name` / `git config user.email` 为准（不在文档中记录，避免公开仓库暴露个人信息）
- 远程：`origin` = `https://github.com/ShuFengZ/NetBlock.git`
- 本地分支 `main` 跟踪 `origin/main`
- `.gitignore` 已忽略：`bin/`、`obj/`、`.vs/`、`*.user`、`*.pdb`、`.codepilot-uploads/`，以及 `dist/` 下的 exe/config/zip 二进制（`dist/NetBlock/README.txt` 说明文件例外，跟踪）
- 仓库跟踪内容：全部源码（`Models/`、`Services/`）、`MainWindow.xaml(.cs)`、`App.xaml(.cs)`、`AssemblyInfo.cs`、`app.ico`、`app.manifest`、`NetBlock.csproj`、`NetBlock.sln`、`README.md`、`GIT_PUSH_GUIDE.md`、`docs/images/`（README 操作教程截图）、`dist/NetBlock/README.txt`
- `dist\NetBlock-1.0.0.zip` 是发布包，**不入 git**；exe 改动推送后用 Release 输出重打（见前置知识第 7 条）
- README 教程截图（`docs/images/`）由 UIA 自动化脚本重拍（脚本在 `D:\CSharpForWork\NetBlockTest\shoot-tutorial2.ps1`），安全要点：
  - 脚本会真实创建/删除防火墙规则，**流程结尾必须恢复**（脚本已内置一键恢复 + 关闭程序），事后核验 `netsh advfirewall firewall show rule name=all` 两个方向 NetBlock 计数均为 **0**
  - 重拍前确认无残留规则（残留会让截图状态栏数字错误，第一轮截图曾因此作废）
  - **含中文的 PowerShell 脚本必须保存为 UTF-8 带 BOM**（PS 5.1 无 BOM 按 GBK 读，中文注释乱码字节会吞掉换行、使下一行代码被当注释跳过）；或干脆用纯 ASCII 注释
  - 拍摄需提权运行（弹 UAC），须用户在场确认
