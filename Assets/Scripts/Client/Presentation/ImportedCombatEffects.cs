#if !UNITY_SERVER || UNITY_EDITOR
using UnityEngine;

public sealed class ImportedCombatEffects : ScriptableObject
{
    public GameObject SwordSweep;
    public GameObject SpearTrail;
    public GameObject SpearFinish;
    public GameObject AxeShockwave;
    public GameObject AxeImpact;
    public GameObject Defense;
    public GameObject BloodSpatter;
}
#endif
