using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace NetBlock.Models
{
    public enum ExeStatus
    {
        NotBlocked,
        PartialBlocked,
        Blocked
    }

    /// <summary>列表行模型。SkipReason 非 null 表示硬跳过（灰显、不可勾选）。</summary>
    public class ExeItem : INotifyPropertyChanged
    {
        private bool _isSelected;
        private ExeStatus _status;

        public string FullPath { get; set; }
        public string FileName { get; set; }
        public string SkipReason { get; set; }
        public bool IsSelectable => SkipReason == null;
        public int BlockedRuleCount { get; set; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (!IsSelectable || _isSelected == value) return;
                _isSelected = value;
                OnPropertyChanged();
            }
        }

        public ExeStatus Status
        {
            get => _status;
            set
            {
                if (_status == value) return;
                _status = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StatusText));
            }
        }

        public string StatusText
        {
            get
            {
                if (SkipReason != null) return SkipReason;
                switch (Status)
                {
                    case ExeStatus.Blocked: return "已阻止";
                    case ExeStatus.PartialBlocked: return "部分阻止";
                    default: return "未阻止";
                }
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
