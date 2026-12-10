using System.Collections.Generic;

namespace NetBlock.Models
{
    /// <summary>NetBlock 分组内规则的基本信息（纯数据 DTO，跨线程安全）。</summary>
    public class FirewallRuleInfo
    {
        public string Name { get; set; }
        public string ApplicationName { get; set; }
        public int Direction { get; set; }
        public bool Enabled { get; set; }
    }

    public class FirewallState
    {
        public bool ServiceReachable { get; set; }
        public int CurrentProfileTypes { get; set; }
        public bool DomainEnabled { get; set; }
        public bool PrivateEnabled { get; set; }
        public bool PublicEnabled { get; set; }
        public string Warning { get; set; }
    }

    public class Failure
    {
        public string Target { get; set; }
        public string Message { get; set; }
    }

    public class BlockResult
    {
        public int AddedRules { get; set; }
        public int SkippedExes { get; set; }
        public List<Failure> Failed { get; } = new List<Failure>();
    }

    public class RestoreResult
    {
        public int Removed { get; set; }
        public List<Failure> Failed { get; } = new List<Failure>();
    }

    public class OpProgress
    {
        public int Done { get; set; }
        public int Total { get; set; }
        public string Current { get; set; }
    }

    public class ScanProgress
    {
        public int Found { get; set; }
        public string CurrentDir { get; set; }
    }

    public class ScanResult
    {
        public List<string> ExePaths { get; } = new List<string>();
        public List<string> SkippedDirs { get; } = new List<string>();
    }
}
