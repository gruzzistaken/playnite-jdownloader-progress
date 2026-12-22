using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace JDProgress
{
    /// <summary>
    /// Remembers which files of a paused package the user doesn't want. JDownloader pauses a package by disabling all of
    /// its files, so by then it no longer knows which ones were unticked before. Kept in a file, because Playnite may be
    /// closed while a package is paused.
    /// </summary>
    public class FileChoices
    {
        private readonly string path;
        private readonly Dictionary<string, List<long>> unwanted;

        public FileChoices(string path)
        {
            this.path = path;
            try
            {
                if (File.Exists(path))
                {
                    unwanted = Serialization.FromJson<Dictionary<string, List<long>>>(File.ReadAllText(path));
                }
            }
            catch (Exception)
            {
                // An unreadable file only means that the choices for paused packages are forgotten.
            }
            if (unwanted == null) { unwanted = new Dictionary<string, List<long>>(); }
        }

        /// <summary>The unwanted files of a paused package.</summary>
        public HashSet<long> Get(long packageId)
        {
            List<long> ids;
            return unwanted.TryGetValue(packageId.ToString(), out ids) && ids != null ? new HashSet<long>(ids) : new HashSet<long>();
        }

        public void Set(long packageId, IEnumerable<long> fileIds)
        {
            var ids = fileIds.ToList();
            if (ids.Count > 0) { unwanted[packageId.ToString()] = ids; }
            else if (!unwanted.Remove(packageId.ToString())) { return; }
            Save();
        }

        /// <summary>Forgets a package that was removed from JDownloader's list.</summary>
        public void Forget(long packageId)
        {
            Set(packageId, new long[0]);
        }

        private void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, Serialization.ToJson(unwanted));
        }
    }
}
