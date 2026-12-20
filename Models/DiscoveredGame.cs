using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoGameFinder.Models
{
    public class DiscoveredGame
    {
        public string GameFolderPath { get; set; }
        public string RootFolderPath { get; set; }
        public string RelativeFolderPath { get; set; }
        public string FolderName { get; set; }
        public string CleanedName { get; set; }
        public DateTime DiscoveredDate { get; set; }
        public List<ExecutableCandidate> Candidates { get; set; } = new List<ExecutableCandidate>();
        public bool IsAlreadyInLibrary { get; set; }
        public Guid? ExistingGameId { get; set; }

        public ExecutableCandidate BestCandidate => Candidates?.FirstOrDefault();
    }
}
