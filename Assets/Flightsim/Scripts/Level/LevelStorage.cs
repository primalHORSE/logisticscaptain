using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace LogisticCaptain
{
    /// <summary>
    /// Reads and writes level JSON files in <c>persistentDataPath/Levels</c>.
    /// Drop a .json file in that folder (or edit one) and it appears in the level list
    /// the next time the game starts. If the folder is empty the built-in levels are
    /// written out first, so there is always something to edit.
    /// </summary>
    public static class LevelStorage
    {
        public static string LevelsFolder => Path.Combine(Application.persistentDataPath, "Levels");

        public static List<LevelDefinition> LoadAll()
        {
            var result = new List<LevelDefinition>();
            try
            {
                string dir = LevelsFolder;
                Directory.CreateDirectory(dir);

                string[] files = Directory.GetFiles(dir, "*.json");
                if (files.Length == 0)
                {
                    foreach (LevelDefinition builtIn in BuiltInLevels.Create()) Save(builtIn);
                    files = Directory.GetFiles(dir, "*.json");
                }

                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                var seenIds = new HashSet<string>();
                foreach (string file in files)
                {
                    try
                    {
                        LevelDefinition def = JsonUtility.FromJson<LevelDefinition>(File.ReadAllText(file));
                        if (def == null) continue;
                        def.sourcePath = file;
                        if (!def.Validate(out string problem))
                        {
                            Debug.LogWarning($"[Levels] Skipping {Path.GetFileName(file)}: {problem}");
                            continue;
                        }
                        if (!seenIds.Add(def.id))
                        {
                            Debug.LogWarning($"[Levels] Skipping {Path.GetFileName(file)}: duplicate id '{def.id}'");
                            continue;
                        }
                        result.Add(def);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"[Levels] Could not read {Path.GetFileName(file)}: {e.Message}");
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Levels] Level folder unavailable, using built-in levels: {e.Message}");
            }

            if (result.Count == 0) result.AddRange(BuiltInLevels.Create());

            foreach (LevelDefinition def in result)
                Debug.Log($"[Levels] Parsed '{def.name}' ({def.id}): {def.gates.Count} gates, {def.obstacles.Count} obstacles, terrain {def.terrain.size} m @ {def.terrain.heightResolution}, from {def.sourcePath ?? "(built-in)"}");
            return result;
        }

        public static void Save(LevelDefinition def)
        {
            Directory.CreateDirectory(LevelsFolder);
            string path = Path.Combine(LevelsFolder, def.id + ".json");
            File.WriteAllText(path, JsonUtility.ToJson(def, true));
            def.sourcePath = path;
        }

        /// <summary>Overwrites the built-in level files with the shipped versions.</summary>
        public static void RewriteBuiltIns()
        {
            foreach (LevelDefinition builtIn in BuiltInLevels.Create()) Save(builtIn);
        }

        /// <summary>
        /// Replaces stored files of shipped levels that differ from this build, medal
        /// times included. Levels with other ids are never touched: copy a built-in
        /// level under a new id to edit it.
        /// </summary>
        public static void RefreshChangedBuiltIns(List<LevelDefinition> loadedLevels)
        {
            foreach (LevelDefinition builtIn in BuiltInLevels.Create())
            {
                LevelDefinition stored = loadedLevels.Find(l => l.id == builtIn.id);
                if (stored != null && JsonUtility.ToJson(stored) != JsonUtility.ToJson(builtIn))
                {
                    Save(builtIn);
                    // Play the new version right away: a ghost recorded on the outdated copy
                    // would carry its hash and never be raced again.
                    loadedLevels[loadedLevels.IndexOf(stored)] = builtIn;
                    Debug.Log($"[Levels] Built-in '{builtIn.id}' updated to the shipped version.");
                }
            }
        }
    }
}
