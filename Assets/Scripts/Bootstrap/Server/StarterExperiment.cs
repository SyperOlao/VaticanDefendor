#if UNITY_SERVER || UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;
using VaticanDefendor.Backend;

namespace VaticanDefendor.Server
{
    // One immutable roster per experiment. Only the dedicated host can mount it.
    [Serializable]
    internal sealed class StarterExperiment
    {
        [Serializable]
        private sealed class Participant
        {
            public string accountId;
            public int wood;
        }

        [Serializable]
        private sealed class Exposure
        {
            public string accountId;
            public string runId;
            public int wood;
            public string weapon;
            public long joinedMs;
        }

        [SerializeField] private string release;
        [SerializeField] private Participant[] participants;

        internal static int InitialWood(ServerAssignment assignment, WeaponInventory inventory,
            int standard, ServerApprovalSystem approval)
        {
            string path = Environment.GetEnvironmentVariable("VD_STARTER_TEST_FILE");
            if (string.IsNullOrEmpty(path) || assignment.campaignStage != 1)
            {
                return standard;
            }
            try
            {
                var roster = JsonUtility.FromJson<StarterExperiment>(File.ReadAllText(path));
                if (roster.release != assignment.contentReleaseId)
                {
                    return standard;
                }
                var entry = Array.Find(roster.participants, p => p.accountId == assignment.accountId);
                if (entry == null || (entry.wood != standard && entry.wood != standard * 2))
                {
                    return standard;
                }
                var first = Array.Find(inventory.Weapons, w => w.InstanceId == inventory.Loadout[0]);
                var exposure = new Exposure
                {
                    runId = Guid.Parse(assignment.runId).ToString("D"),
                    accountId = entry.accountId,
                    wood = entry.wood,
                    weapon = first.ConfigurationId
                };
                approval.OnFirstApproval = () => Record(exposure);
                return entry.wood;
            }
            catch (Exception error)
            {
                Debug.LogError($"[StarterTest] Invalid roster or loadout: {error.Message}");
                return standard;
            }
        }

        private static void Record(Exposure exposure)
        {
            try
            {
                exposure.joinedMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                string path = Path.Combine(Environment.GetEnvironmentVariable("VD_STARTER_TEST_EVENTS"),
                    exposure.runId + ".json");
                File.WriteAllText(path + ".tmp", JsonUtility.ToJson(exposure));
                File.Move(path + ".tmp", path);
                Debug.Log($"[StarterTest] Joined run={exposure.runId} wood={exposure.wood} weapon={exposure.weapon}");
            }
            catch (Exception error)
            {
                Debug.LogError($"[StarterTest] Cannot save exposure: {error.Message}");
            }
        }
    }
}
#endif
