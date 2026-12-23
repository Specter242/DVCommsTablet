using System;
using System.Collections.Generic;

namespace CommsTablet.Core
{
    /// <summary>The last few things chosen, by their ids, the newest first and each once (#502).</summary>
    public sealed class RecentList
    {
        private const char Between = '\n';

        private readonly int most;
        private readonly List<string> ids = new List<string>();

        public RecentList(int most) => this.most = most;

        public IReadOnlyList<string> Ids => ids;

        public void Add(string id)
        {
            if (string.IsNullOrEmpty(id) || id.IndexOf(Between) >= 0)
                return;
            ids.Remove(id);
            ids.Insert(0, id);
            if (ids.Count > most)
                ids.RemoveRange(most, ids.Count - most);
        }

        /// <summary>As one string, for the save.</summary>
        public string Written() => string.Join(Between.ToString(), ids);

        public void Read(string written)
        {
            ids.Clear();
            foreach (var id in (written ?? "").Split(new[] { Between }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (ids.Count < most && !ids.Contains(id))
                    ids.Add(id);
            }
        }
    }
}
