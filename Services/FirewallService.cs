using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using NetBlock.Models;

namespace NetBlock.Services
{
    /// <summary>
    /// Windows 防火墙 COM (HNetCfg.FwPolicy2) 封装。
    /// 所有方法均为同步，且必须在后台线程 (Task.Run) 内调用：
    /// COM 对象只在方法内部创建与使用，对外只返回纯数据 DTO，
    /// 避免与 UI 线程 (STA) 跨套间封送导致死锁。
    /// 只操作 Grouping="NetBlock" 的规则，绝不触碰其它规则与防火墙策略。
    /// </summary>
    public static class FirewallService
    {
        public const string Group = "NetBlock";

        private const int DirIn = 1;          // NET_FW_RULE_DIR_IN
        private const int DirOut = 2;         // NET_FW_RULE_DIR_OUT
        private const int ActionBlock = 0;    // NET_FW_ACTION_BLOCK
        private const int ProtocolAny = 256;  // NET_FW_IP_PROTOCOL_ANY
        private const int ProfilesAll = 7;    // Domain | Private | Public

        public static FirewallState GetState()
        {
            var state = new FirewallState();
            try
            {
                dynamic policy = CreatePolicy();
                state.ServiceReachable = true;
                state.CurrentProfileTypes = policy.CurrentProfileTypes;
                state.DomainEnabled = policy.FirewallEnabled[1];
                state.PrivateEnabled = policy.FirewallEnabled[2];
                state.PublicEnabled = policy.FirewallEnabled[4];

                int current = state.CurrentProfileTypes;
                bool disabled = ((current & 1) != 0 && !state.DomainEnabled)
                             || ((current & 2) != 0 && !state.PrivateEnabled)
                             || ((current & 4) != 0 && !state.PublicEnabled);
                if (disabled)
                    state.Warning = "当前网络配置文件的 Windows 防火墙已关闭（可能被第三方安全软件接管），阻止规则不会生效！";
            }
            catch (Exception ex)
            {
                state.ServiceReachable = false;
                state.Warning = "无法连接 Windows 防火墙：" + MapError(ex);
            }
            return state;
        }

        public static List<FirewallRuleInfo> GetGroupRules()
        {
            var list = new List<FirewallRuleInfo>();
            dynamic policy = CreatePolicy();
            foreach (dynamic rule in policy.Rules)
            {
                if (!string.Equals((string)rule.Grouping, Group, StringComparison.OrdinalIgnoreCase))
                    continue;
                list.Add(new FirewallRuleInfo
                {
                    Name = rule.Name,
                    ApplicationName = rule.ApplicationName,
                    Direction = rule.Direction,
                    Enabled = rule.Enabled
                });
            }
            return list;
        }

        public static BlockResult BlockPaths(IReadOnlyList<string> exePaths, IProgress<OpProgress> progress, CancellationToken ct)
        {
            var result = new BlockResult();
            dynamic policy = CreatePolicy();

            // 快照组内规则名，用于幂等去重
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (dynamic rule in policy.Rules)
                if (string.Equals((string)rule.Grouping, Group, StringComparison.OrdinalIgnoreCase))
                    existing.Add((string)rule.Name);

            int total = exePaths.Count;
            for (int i = 0; i < total; i++)
            {
                ct.ThrowIfCancellationRequested();
                string path = exePaths[i];
                int added = 0, failed = 0;

                foreach (int dir in new[] { DirIn, DirOut })
                {
                    string name = BuildRuleName(path, dir);
                    if (existing.Contains(name)) continue;
                    try
                    {
                        dynamic rule = CreateRule();
                        rule.Name = name;
                        rule.Description = BuildDescription(path, dir);
                        rule.ApplicationName = path;
                        rule.Direction = dir;
                        rule.Action = ActionBlock;
                        rule.Protocol = ProtocolAny;
                        rule.Profiles = ProfilesAll;
                        rule.InterfaceTypes = "All";
                        rule.Enabled = true;   // 默认 false，必须显式启用
                        rule.Grouping = Group;
                        policy.Rules.Add(rule);
                        existing.Add(name);
                        added++;
                        result.AddedRules++;
                    }
                    catch (COMException ex) when ((uint)ex.HResult == 0x800700B7) // 规则已存在
                    {
                        existing.Add(name);
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        result.Failed.Add(new Failure
                        {
                            Target = path + " (" + (dir == DirIn ? "入站" : "出站") + ")",
                            Message = MapError(ex)
                        });
                    }
                }

                if (added == 0 && failed == 0) result.SkippedExes++;
                progress?.Report(new OpProgress { Done = i + 1, Total = total, Current = Path.GetFileName(path) });
            }
            return result;
        }

        public static RestoreResult RestoreGroup(IProgress<OpProgress> progress)
        {
            var result = new RestoreResult();
            dynamic policy = CreatePolicy();

            // 必须先快照规则名再删除，枚举过程中删除会使枚举器失效
            var names = new List<string>();
            foreach (dynamic rule in policy.Rules)
                if (string.Equals((string)rule.Grouping, Group, StringComparison.OrdinalIgnoreCase))
                    names.Add((string)rule.Name);

            for (int i = 0; i < names.Count; i++)
            {
                try
                {
                    policy.Rules.Remove(names[i]);
                    result.Removed++;
                }
                catch (COMException ex) when ((uint)ex.HResult == 0x80070490) // 已不存在，视为成功
                {
                    result.Removed++;
                }
                catch (Exception ex)
                {
                    result.Failed.Add(new Failure { Target = names[i], Message = MapError(ex) });
                }
                progress?.Report(new OpProgress { Done = i + 1, Total = names.Count, Current = names[i] });
            }
            return result;
        }

        internal static string BuildRuleName(string exePath, int direction)
        {
            string file = Path.GetFileName(exePath);
            if (file.Length > 60) file = file.Substring(0, 60);
            return string.Format("{0}_{1}_{2}_{3}", Group, direction == DirIn ? "In" : "Out", file, PathGuard.ShortHash8(exePath));
        }

        private static string BuildDescription(string exePath, int direction)
        {
            // Description 不得含半角 '|'，用分号分隔；超长截断（完整路径存于 ApplicationName）
            string desc = string.Format("NetBlock 创建; {0}阻止; {1:yyyy-MM-dd HH:mm:ss}; 程序 {2}",
                direction == DirIn ? "入站" : "出站", DateTime.Now, exePath);
            if (desc.Length > 200) desc = desc.Substring(0, 200);
            return desc;
        }

        private static dynamic CreatePolicy()
        {
            Type type = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            if (type == null) throw new InvalidOperationException("防火墙 COM 组件未注册 (HNetCfg.FwPolicy2)。");
            return Activator.CreateInstance(type);
        }

        private static dynamic CreateRule()
        {
            Type type = Type.GetTypeFromProgID("HNetCfg.FwRule");
            if (type == null) throw new InvalidOperationException("防火墙 COM 组件未注册 (HNetCfg.FwRule)。");
            return Activator.CreateInstance(type);
        }

        private static string MapError(Exception ex)
        {
            while (ex is TargetInvocationException && ex.InnerException != null)
                ex = ex.InnerException;
            var com = ex as COMException;
            if (com != null)
            {
                uint hr = (uint)com.HResult;
                switch (hr)
                {
                    case 0x800706BA:
                    case 0x800706D9:
                        return "Windows 防火墙服务 (mpssvc) 未运行或不可访问。";
                    case 0x80070005:
                        return "拒绝访问：请以管理员身份运行本程序。";
                    case 0x80040154:
                        return "防火墙 COM 组件未注册。";
                    default:
                        return string.Format("COM 错误 0x{0:X8}: {1}", hr, com.Message);
                }
            }
            return ex.Message;
        }
    }
}
