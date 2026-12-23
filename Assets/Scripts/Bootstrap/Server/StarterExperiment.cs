#if UNITY_SERVER || UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;
using VaticanDefendor.Backend;
using VaticanDefendor.RunEconomy;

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

        // A reservation pins the test kit in the server-only combat snapshot.
        [Serializable]
        private sealed class MatchKit
        {
            public string StarterTestId;
            public string StarterGroup;
            public int StarterWood;
            public int StarterStone;
            public int StarterIron;
        }

        internal static void Apply(ServerAssignment assignment, WeaponInventory inventory,
            ref RunEconomyState state, int pilotBaseline, ServerApprovalSystem approval)
        {
            if (!assignment.weaponsJson.Contains("\"StarterTestId\""))
            {
                if (PilotWood(assignment, inventory, pilotBaseline, approval) is int wood)
                {
                    state.Resources = new ResourceAmounts(wood, 0, 0);
                }
                return;
            }

            MatchKit kit = JsonUtility.FromJson<MatchKit>(assignment.weaponsJson);
            if (!Guid.TryParse(kit.StarterTestId, out Guid experiment) ||
                string.IsNullOrEmpty(kit.StarterGroup) ||
                (uint)kit.StarterWood > 1000000 || (uint)kit.StarterStone > 1000000 ||
                (uint)kit.StarterIron > 1000000)
            {
                throw new InvalidOperationException("Invalid starter kit in server assignment.");
            }

            state.Wood = kit.StarterWood;
            state.Stone = kit.StarterStone;
            state.Iron = kit.StarterIron;
            string weapon = inventory.Weapons[0].ConfigurationId;
            approval.OnFirstApproval = () => Debug.Log(
                $"[StarterTest] test={experiment} group={kit.StarterGroup} run={assignment.runId} " +
                $"wood={kit.StarterWood} stone={kit.StarterStone} iron={kit.StarterIron} weapon={weapon}");
        }

        private static int? PilotWood(ServerAssignment assignment, WeaponInventory inventory,
            int standard, ServerApprovalSystem approval)
        {
            string path = Environment.GetEnvironmentVariable("VD_STARTER_TEST_FILE");
            if (string.IsNullOrEmpty(path) || assignment.campaignStage != 1)
            {
                return null;
            }
            try
            {
                var roster = JsonUtility.FromJson<StarterExperiment>(File.ReadAllText(path));
                if (roster.release != assignment.contentReleaseId)
                {
                    return null;
                }
                var entry = Array.Find(roster.participants, p => p.accountId == assignment.accountId);
                if (entry == null || (entry.wood != standard && entry.wood != standard * 2))
                {
                    return null;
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
                return null;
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
