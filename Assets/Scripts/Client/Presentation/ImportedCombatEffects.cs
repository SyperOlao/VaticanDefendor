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

    [SerializeField] private GameObject _charge;
    [SerializeField] private GameObject _swordWhirl;
    [SerializeField] private GameObject _swordWard;
    [SerializeField] private GameObject _spearWard;
    [SerializeField] private GameObject _axeLeap;
    [SerializeField] private GameObject _axeBlessing;
    [SerializeField] private GameObject _pulse;

    public GameObject Charge => _charge;
    public GameObject SwordWhirl => _swordWhirl;
    public GameObject SwordWard => _swordWard;
    public GameObject SpearWard => _spearWard;
    public GameObject AxeLeap => _axeLeap;
    public GameObject AxeBlessing => _axeBlessing;
    public GameObject Pulse => _pulse;
}
#endif
