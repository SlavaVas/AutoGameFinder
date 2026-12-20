using System;

namespace AutoGameFinder.Models
{
    public class ExecutableCandidate
    {
        public string FullPath { get; set; }
        public string RelativePath { get; set; }
        public string FileName { get; set; }
        public int Score { get; set; }
        public long FileSizeBytes { get; set; }
        public DateTime CreationTime { get; set; }
        public string ProductName { get; set; }
        public string FileDescription { get; set; }
        public string CompanyName { get; set; }
        public bool HasIcon { get; set; }
        public string ScoreSummary { get; set; }

        public string DisplayLabel => string.IsNullOrEmpty(RelativePath) ? FileName : RelativePath;

        public override string ToString() => DisplayLabel;
    }
}
