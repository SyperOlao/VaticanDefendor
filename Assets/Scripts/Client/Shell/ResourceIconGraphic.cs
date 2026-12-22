#if !UNITY_SERVER || UNITY_EDITOR
using UnityEngine;
using UnityEngine.UI;
using VaticanDefendor;
using VaticanDefendor.Client.Accounts;

public sealed class ResourceIconGraphic : RawImage
{
    private ResourceKind _kind;

    public void SetKind(ResourceKind kind)
    {
        raycastTarget = false;
        if (_kind == kind)
        {
            return;
        }
        _kind = kind;
        texture = CombatHudRelief.Texture(kind switch
        {
            ResourceKind.Wood => "wood-pile",
            ResourceKind.Stone => "stone-pile",
            _ => "metal-bar"
        });
    }
}
#endif
