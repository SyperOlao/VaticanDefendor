#if !UNITY_SERVER || UNITY_EDITOR
using UnityEngine;

namespace VaticanDefendor.Client.Accounts
{
    public sealed class WeaponArtwork
    {
        private readonly Texture2D[,] _icons = new Texture2D[3, 4];

        public Texture2D Get(int model, WeaponRarity rarity)
        {
            ref Texture2D icon = ref _icons[model, (int)rarity];
            if (icon == null)
            {
                string name = model switch { 1 => "spear", 2 => "axe", _ => "sword" };
                string path = $"SiegeUI/Weapons/{name}.{rarity.ToString().ToLowerInvariant()}";
                icon = Resources.Load<Texture2D>(path);
                if (icon == null)
                {
                    Debug.LogError($"Missing weapon artwork: {path}");
                }
            }
            return icon;
        }
    }
}
#endif
