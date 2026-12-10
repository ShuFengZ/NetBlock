using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace NetBlock.Services
{
    /// <summary>
    /// 路径安全判定：系统目录、本程序自身、网络路径、超长路径一律硬跳过，
    /// 保证不会因误阻止系统组件而影响系统稳定性。
    /// </summary>
    public static class PathGuard
    {
        private const int MaxPathLength = 250;

        private static readonly string WindowsDir = Normalize(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        private static readonly string SelfPath = TryGetSelfPath();

        private static string TryGetSelfPath()
        {
            try { return Normalize(Process.GetCurrentProcess().MainModule.FileName); }
            catch { return null; }
        }

        public static string Normalize(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            try
            {
                string full = Path.GetFullPath(path.Trim()).TrimEnd('\\');
                if (full.EndsWith(":")) full += "\\"; // 保留 C:\ 根目录形式
                return full;
            }
            catch { return null; }
        }

        /// <summary>返回 null 表示可勾选；否则为跳过原因（列表灰显）。</summary>
        public static string GetSkipReason(string path)
        {
            if (string.IsNullOrEmpty(path)) return "无效路径";
            if (path.Length > MaxPathLength) return "路径过长，已跳过";
            if (IsSelf(path)) return "本程序自身";
            if (IsUnderWindows(path)) return "系统目录，已跳过";
            if (IsNetworkPath(path)) return "网络路径，已跳过";
            return null;
        }

        public static bool IsUnderWindows(string path)
        {
            return WindowsDir != null
                && path.StartsWith(WindowsDir + "\\", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsSelf(string path)
        {
            return SelfPath != null && string.Equals(path, SelfPath, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsNetworkPath(string path)
        {
            if (path.StartsWith("\\\\", StringComparison.Ordinal)) return true;
            if (path.Length >= 2 && path[1] == ':')
            {
                try { return new DriveInfo(path.Substring(0, 2)).DriveType == DriveType.Network; }
                catch { return false; }
            }
            return false;
        }

        /// <summary>小写全路径 SHA1 前 8 位 hex，用于确定性规则命名（非安全用途）。</summary>
        public static string ShortHash8(string path)
        {
            using (var sha1 = SHA1.Create())
            {
                byte[] hash = sha1.ComputeHash(Encoding.UTF8.GetBytes(path.ToLowerInvariant()));
                var sb = new StringBuilder(8);
                for (int i = 0; i < 4; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
