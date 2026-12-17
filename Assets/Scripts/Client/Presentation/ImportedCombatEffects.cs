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
    [SerializeField] private GameObject _clawStrike;
    [SerializeField] private GameObject _groundPound;
    [SerializeField] private GameObject _lanceWake;
    [SerializeField] private GameObject _arrowRelease;
    [SerializeField] private GameObject _landingDust;
    [SerializeField] private GameObject _contactSparks;
    [SerializeField] private GameObject _dashWake;

    public GameObject Charge => _charge;
    public GameObject SwordWhirl => _swordWhirl;
    public GameObject SwordWard => _swordWard;
    public GameObject SpearWard => _spearWard;
    public GameObject AxeLeap => _axeLeap;
    public GameObject AxeBlessing => _axeBlessing;
    public GameObject Pulse => _pulse;
    public GameObject ClawStrike => _clawStrike;
    public GameObject GroundPound => _groundPound;
    public GameObject LanceWake => _lanceWake;
    public GameObject ArrowRelease => _arrowRelease;
    public GameObject LandingDust => _landingDust;
    public GameObject ContactSparks => _contactSparks;
    public GameObject DashWake => _dashWake;
}
#endif
