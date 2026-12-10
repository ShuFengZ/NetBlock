# NetBlock

通过 Windows 防火墙阻止指定应用联网（入站 + 出站）的桌面工具，支持一键恢复、完全可撤回。
WPF / .NET Framework 4.8，零第三方依赖，绿色免安装。

## 功能

- 选择文件夹 → 扫描其中 exe（可选含子文件夹）→ 列表勾选确认 → 创建防火墙阻止规则
- 每个 exe 两条规则：入站阻止 + 出站阻止，覆盖域/专用/公用全部网络配置文件
- **一键恢复全部**：只删除本程序创建的规则，不触碰任何现有规则与防火墙设置
- 列表实时显示每个 exe 的状态：未阻止 / 部分阻止 / 已阻止 / 跳过原因
- 重复阻止自动跳过（幂等）；操作可取消；失败逐项聚合不中断整批
- 防火墙服务不可用、当前配置文件防火墙被关闭（含杀软接管）时醒目警告
- 退出时若仍有阻止规则，询问是否恢复，防止规则残留

## 运行要求

- Windows 10 / 11（Win10 1903+ 自带 .NET Framework 4.8；更老系统需另装 4.8 运行时）
- 管理员权限（`app.manifest` 声明 `requireAdministrator`，启动即弹 UAC）
- Windows 防火墙服务 (mpssvc) 正常运行

## 构建与运行

```bash
dotnet build -c Release
# 产物：bin\Release\net48\NetBlock.exe（+ NetBlock.exe.config）
```

也可用 Visual Studio 2022 直接打开 `NetBlock.sln` 构建（调试需以管理员身份运行 VS）。
项目为 SDK 风格 csproj：`net48` + `UseWPF` + `UseWindowsForms`（文件夹选择对话框），
显式引用 `Microsoft.CSharp`（dynamic COM 互操作必需），`AnyCPU / Prefer32Bit=false`
（避免 WOW64 文件系统重定向）。

## 操作教程

> 以下截图为真实操作过程（示例文件夹含 3 个测试 exe）。

### 第 1 步：启动程序

双击 `NetBlock.exe`，系统弹出 UAC 提权确认时点【是】（程序需要管理员权限才能读写防火墙规则）。
启动后主界面如下：上方选择文件夹，中间是 exe 列表区，底部红色/绿色按钮分别为阻止与恢复，最下方是操作日志。

![主界面](docs/images/01-main.png)

### 第 2 步：选择文件夹并扫描

在输入框中**输入文件夹路径**、点【浏览…】选择，或直接把文件夹**拖入窗口**；
需要连同子文件夹一起扫描时保持勾选【包含子文件夹】，然后点【扫描】。

扫描完成后列表中列出找到的全部 exe，**自动全选可阻止项**：

- **选择** 列：勾选框决定该 exe 是否执行阻止；灰显的不可勾选（系统目录、本程序自身、网络路径等会误伤/无效的项），原因见【状态】列
- **状态** 列：未阻止 / 部分阻止 / 已阻止 / 跳过原因（已阻止的重复执行会自动跳过）

![扫描结果](docs/images/02-scan.png)

### 第 3 步：确认并阻止

保持（或调整）勾选后，点右下角红色【阻止选中联网】，弹出确认框：

![确认阻止](docs/images/03-block-confirm.png)

点【确定】执行。每个 exe 会创建 **入站 + 出站** 两条阻止规则，覆盖域/专用/公用全部网络环境。

### 第 4 步：确认阻止生效

执行完成后：顶部状态栏显示"当前已阻止 N 个程序"，列表【状态】列变为**已阻止**，底部日志记录新增规则数。

![阻止完成](docs/images/04-blocked.png)

验证方法：运行被阻止的程序尝试联网，应连接失败。
**注意**：阻止只对**新连接**生效——如果程序当时正在联网，旧连接不会立刻断开，重启该程序即可。

### 第 5 步：一键恢复联网

要撤回时，点绿色【一键恢复全部】→ 确认框点【确定】：

![确认恢复](docs/images/05-restore-confirm.png)

恢复只删除 NetBlock 自己创建的规则，**不会触碰你防火墙里的任何其它规则和设置**。完成后状态归零，日志提示"所有被阻止程序已恢复联网"：

![恢复完成](docs/images/06-restored.png)

### 退出时的提醒

关闭窗口时如果还有未恢复的阻止规则，程序会询问：**[是]** 恢复后退出；**[否]** 保持阻止并退出（下次打开可继续恢复）；**[取消]** 返回程序。选【否】后规则依然保留在防火墙里，随时可再打开本程序一键恢复。

## 工作原理与安全设计

### 规则模型

通过 COM `HNetCfg.FwPolicy2` / `HNetCfg.FwRule` 操作防火墙（不用 netsh：
中文系统输出本地化难解析、每 exe 起两个进程慢、路径引号转义麻烦）。

| 属性 | 取值 |
|---|---|
| Grouping | `NetBlock`（统一分组，恢复时的唯一删除依据） |
| Name | `NetBlock_In/Out_{文件名≤60}_{SHA1(小写全路径)前8位hex}`（确定性、幂等） |
| Direction | 1 = 入站，2 = 出站 |
| Action | 0 = Block |
| Protocol | 256 = Any（端口字段留空） |
| Profiles | 7 = 域 + 专用 + 公用 |
| InterfaceTypes | `All` |
| Enabled | `true`（COM 默认 false，必须显式设置） |
| ApplicationName | exe 完整路径 |
| Description | 方向 + 创建时间 + 路径（便于 wf.msc 审计；不得含半角 `\|`） |

### 可撤回性保证

- 防火墙本身即状态存储：无本地状态文件，程序重启 / 重装后一键恢复照样生效
- 恢复 = 枚举 `Grouping == "NetBlock"` 的规则 → **先快照 Name 再逐条 Remove**
  （枚举中删除会使枚举器失效）；组外规则零接触，不改默认策略与防火墙开关
- 幂等：Add 遇 `0x800700B7`(重名) 视为已存在；Remove 遇 `0x80070490`(不存在) 视为成功
- Windows 防火墙 block 规则优先于 allow，第三方放行规则也会被压过（预期行为）

### 扫描与跳过策略

- 手写迭代递归：逐目录捕获 `UnauthorizedAccess / PathTooLong / IO / DirectoryNotFound`，
  单目录失败不中断整体；跳过目录记入日志
- 防 junction 死循环：跳过 ReparsePoint 目录 + visited 集合 + 深度上限 64
- 硬跳过（灰显不可勾选）：`%WINDIR%` 下 exe（保护系统组件）、本程序自身、
  UNC / 网络驱动器路径（防火墙按本地映像路径匹配，网络路径可能不生效）、路径 > 250 字符

### COM 线程铁律

WPF UI 线程是 STA。`FwPolicy2 / FwRule` 的创建与全部使用都在 `Task.Run` 后台线程内
完成（`FirewallService` 各方法内部自建 COM 对象），对外只回传纯数据 DTO；
绝不跨线程持有 RCW，否则跨套间封送 + 阻塞等待会死锁。

## 项目结构

```
NetBlock.csproj / NetBlock.sln
app.manifest                  requireAdministrator + Win10 supportedOS + dpiAware
app.ico                       应用图标（7 尺寸；ApplicationIcon 嵌入 exe + Resource 供窗口）
App.xaml(.cs)                 入口 + DispatcherUnhandledException 兜底
MainWindow.xaml(.cs)          全部 UI 与编排（代码后置，中文界面）
Models/
  ExeItem.cs                  列表行模型（INotifyPropertyChanged）+ ExeStatus
  Results.cs                  纯数据 DTO：规则信息/防火墙状态/操作结果/进度/扫描结果
Services/
  FirewallService.cs          防火墙 COM 封装（GetState/GetGroupRules/BlockPaths/RestoreGroup）
  FolderScanner.cs            安全递归扫描（进度 + 取消）
  PathGuard.cs                路径安全判定 + 规范化 + 规则名哈希
  NativeMethods.cs            ChangeWindowMessageFilterEx（提权后拖拽放行，尽力而为）
dist/                         分发打包产物（NetBlock-1.0.0.zip：exe + config + README.txt）
docs/images/                  README 操作教程截图
```

## 已知限制

- 阻止规则只对**新连接**生效：不杀进程、不断已建立连接，必要时重启目标程序
- 仅覆盖所选文件夹内 exe 自身的联网；其拉起的文件夹外子进程、svchost 承载的服务流量不覆盖
- 防火墙服务停止时规则不生效（规则持久化，服务恢复后仍有效、仍可一键清）
- 提权后资源管理器 → 窗口的 OLE 拖拽受 UIPI 限制，可能失效；主路径为浏览对话框 / 手动输入
- 程序未签名：首次运行可能触发 SmartScreen，需"更多信息 → 仍要运行"

## 维护者验证

只读核验（需管理员 PowerShell）：

```powershell
Get-NetFirewallRule -Group NetBlock | Get-NetFirewallApplicationFilter   # 查看本程序规则
Get-NetFirewallRule | Measure-Object                                    # 总规则数基线对照
netsh advfirewall show allprofiles state                                # 防火墙开关基线对照
```

实测要点：阻止后目标程序新连接应失败；重复阻止应全跳过、规则数不增；
一键恢复后 `-Group NetBlock` 应为空、组外规则数与基线一致。

## 技术备注（踩过的坑）

- `FwRule.Enabled` 默认 false，漏设则规则建了但不生效（最隐蔽的静默失效点）
- `Protocol` 必须显式 256(Any)；设 Any 时端口字段必须留空
- 规则 Name / Description 不得含半角 `|`，Name 不得为 "all"
- 在 `Closing` 事件内重入调用 `Close()` 会抛 WPF 异常；退出确认流程用
  `Dispatcher.BeginInvoke` 推迟真正关闭
- PowerShell 5.1 按 GBK 读无 BOM 的 UTF-8 脚本：中文注释乱码字节可能吞掉换行、
  使下一行代码被当注释跳过；维护脚本请用 ASCII 注释或带 BOM 保存
