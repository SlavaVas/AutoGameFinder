using System.IO;
using Playnite.SDK.Data;

namespace AutoGameFinder.Models
{
    public class ScanFolderConfig : ObservableBase
    {
        private string path = string.Empty;
        private bool isEnabled = true;

        public string Path
        {
            get => path;
            set
            {
                if (SetValue(ref path, value ?? string.Empty))
                {
                    OnPropertyChanged(nameof(DisplayName));
                }
            }
        }

        public bool IsEnabled
        {
            get => isEnabled;
            set => SetValue(ref isEnabled, value);
        }

        [DontSerialize]
        public string DisplayName
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Path))
                {
                    return string.Empty;
                }

                var trimmed = Path.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
                var name = System.IO.Path.GetFileName(trimmed);
                return string.IsNullOrWhiteSpace(name) ? Path : name;
            }
        }
    }
}
